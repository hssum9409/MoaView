"""Exercise publication boundaries without network, app builds, or a real Git tag."""
import hashlib
import io
import json
import sys
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch
from zipfile import ZipFile

import prepare_release as release
import verify_public_binary as binary


def archive(target, files, prefix=""):
    with ZipFile(target, "w") as output:
        for name, contents in files.items():
            output.writestr(prefix + name, contents)


class PublicReleaseTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        self.staged = self.root / "public-releases/v1.2.3"
        self.sources = {
            "Directory.Build.props": b"<Project><PropertyGroup><Version>1.2.3</Version></PropertyGroup></Project>",
            "docs/기능확인.txt": b"guide",
        }
        self.samples = {"시작하기.txt": b"guide", "example.jpg": b"original fixture"}
        self.source = self.root / "MoaView-1.2.3-source.zip"
        self.sample = self.root / "MoaView-1.2.3-samples.zip"
        archive(self.source, self.sources, self.source.stem + "/")
        archive(self.sample, self.samples, self.sample.stem + "/")

    def stage(self, *options):
        tree = io.BytesIO()
        archive(tree, self.sources)
        with patch.object(release, "ARTIFACTS", self.root), \
                patch.object(release.subprocess, "check_output", side_effect=lambda cmd, **_:
                             b"1" * 40 if "rev-parse" in cmd else tree.getvalue()), \
                patch("sample_archive.sample_contents", return_value=self.samples), \
                patch.object(sys, "argv", ["prepare_release.py", "v1.2.3", "--public", *options]), \
                redirect_stdout(io.StringIO()):
            release.main()

    def test_public_release_never_stages_local_executable_archive(self):
        (self.root / "MoaView-1.2.3-win-x64.zip").write_bytes(b"private test package")
        self.stage()
        self.stage()
        expected = "".join(f"{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}\n"
                           for p in (self.sample, self.source))
        self.assertEqual({p.name for p in self.staged.iterdir()},
                         {self.sample.name, self.source.name, release.SUMS})
        self.assertEqual((self.staged / release.SUMS).read_bytes(), expected.encode("ascii"))
        self.stage("--verify", str(self.staged))

    def test_extra_asset_blocks_staging_and_verification_without_overwriting_it(self):
        self.stage()
        unexpected = self.staged / "MoaView-1.2.3-win-x64.zip"
        unexpected.write_bytes(b"local")
        with self.assertRaisesRegex(ValueError, "Left untouched"):
            self.stage()
        with self.assertRaisesRegex(ValueError, "Expected exactly"):
            self.stage("--verify", str(self.staged))
        self.assertEqual(unexpected.read_bytes(), b"local")

    def test_unlisted_or_substituted_media_fails(self):
        for changes in ({"extra.exe": b"MZ"}, {"example.jpg": b"unapproved"}):
            with self.subTest(changes=changes):
                archive(self.sample, self.samples | changes, self.sample.stem + "/")
                with self.assertRaisesRegex(ValueError, "Sample .*differs"):
                    self.stage()
                self.assertFalse(self.staged.exists())

    def test_binary_rejected_even_if_committed_to_tag(self):
        self.sources["runtime.dll"] = b"binary"
        archive(self.source, self.sources, self.source.stem + "/")
        with self.assertRaisesRegex(ValueError, "Unexpected binary"):
            self.stage()

    def test_download_requires_matching_manifest(self):
        self.stage()
        (self.staged / release.SUMS).write_bytes(b"obsolete")
        with self.assertRaisesRegex(ValueError, "Downloaded files differ"):
            self.stage("--verify", str(self.staged))

    def test_executable_option_cannot_fall_back_to_a_private_build(self):
        name = "MoaView-1.2.3-win-x64.zip"
        (self.root / name).write_bytes(b"private output")
        with self.assertRaisesRegex(ValueError, "Missing or redirected release input"):
            self.stage("--include-executable")
        self.assertFalse(self.staged.exists())
        public = self.root / "public-builds"
        public.mkdir()
        archive(public / name, {"MoaView.exe": b"MZ", "libvlc/win-x64/libvlc.dll": b"MZ"}, name[:-4] + "/")
        with self.assertRaisesRegex(ValueError, "Missing public runtime"):
            self.stage("--include-executable")
        self.assertFalse(self.staged.exists())

    def test_installer_is_a_separate_opt_in_and_cannot_be_uploaded_alone(self):
        with self.assertRaises(SystemExit):
            self.stage("--include-installer")
        self.assertFalse(self.staged.exists())

    def test_installer_receipt_covers_exact_setup_portable_and_recipe(self):
        public = self.root / "public-builds"
        public.mkdir()
        exe = public / "MoaView-1.2.3-Setup-x64.exe"
        executable = b"MZinstaller"
        exe.write_bytes(executable)
        portable = public / "MoaView-1.2.3-win-x64.zip"
        portable.write_bytes(b"audited ZIP")
        receipt = public / (exe.name + ".verified.json")
        sources = {"tools/" + name: name.encode() for name in release.INSTALLER_INPUTS}
        expected = {"version": "1.2.3", "installer": hashlib.sha256(executable).hexdigest(), "media": True,
                    "portable": hashlib.sha256(portable.read_bytes()).hexdigest(),
                    "inputs": {name: hashlib.sha256(name.encode()).hexdigest() for name in release.INSTALLER_INPUTS}}

        def check():
            with patch.object(release, "ARTIFACTS", self.root), redirect_stdout(io.StringIO()):
                return release.check_installer(public, "1.2.3", sources, True)

        with self.assertRaisesRegex(ValueError, "VerifyInstaller"):
            check()
        receipt.write_text(json.dumps({**expected, "media": False}))
        with self.assertRaisesRegex(ValueError, "differ from the verified"):
            check()
        receipt.write_text(json.dumps(expected))
        self.assertEqual(check(), f"{expected['installer']}  {exe.name}\n")
        for path in (exe, portable):
            original = path.read_bytes()
            path.write_bytes(original + b"changed")
            with self.assertRaisesRegex(ValueError, "differ from the verified"):
                check()
            path.write_bytes(original)
        sources["tools/MoaView.iss"] += b"changed"
        with self.assertRaisesRegex(ValueError, "differ from the verified"):
            check()

    def test_unlisted_files_and_incorrect_sources_are_rejected_even_with_a_new_manifest(self):
        for path, expected in [("libvlc/win-x64/libvlc.dll", "Unexpected public file"),
                               ("extensions/avcodec-62.dll", "Unexpected public file"),
                               ("licenses/LibVLCSharp-source.zip", "Incorrect corresponding source"),
                               ("licenses/raw-source/tools/BuildRaw.ps1", "differs from source")]:
            with self.subTest(path=path):
                with patch.object(binary, "REQUIRED", {path}):
                    contents = io.BytesIO()
                    archive(contents, {path: b"changed"})
                    with ZipFile(contents) as z, self.assertRaisesRegex(ValueError, expected):
                        binary.audit(z, release.entries(z, ""), "1.2.3", {"tools/BuildRaw.ps1": b"original"})

    def test_pdb_and_narrow_or_wide_build_paths_are_rejected(self):
        for data in (b"MPDB", b"c:" + b"\\UsErs\\test\\file.cs", ("D:" + "/Users/test/app").encode("utf-16le"),
                     b".t3" + b"/scratch/project/src"):
            with self.subTest(data=data), self.assertRaises(ValueError):
                binary.no_machine_paths("Viewer.Core.dll", data)

    def test_no_aliases_user_data_or_path_traversal(self):
        for path in ("Data/settings.json", "../test", "VLC./input", "a:stream", "a/./b", "app\\file"):
            contents = io.BytesIO()
            archive(contents, {path: b"data"})
            # ZipInfo normalizes Windows separators while creating an entry.
            # Put the malformed name in both headers of the actual test ZIP.
            if "\\" in path:
                contents = io.BytesIO(contents.getvalue().replace(b"app/file", b"app\\file"))
            with self.subTest(path=path), ZipFile(contents) as z, self.assertRaisesRegex(ValueError, "archive path"):
                release.entries(z, "")

    def test_tagged_binary_cannot_claim_a_different_commit(self):
        name = "MoaView.exe"
        contents = io.BytesIO()
        archive(contents, {name: b"MZ" + ("1.2.3+" + "b" * 40).encode("utf-16le")})
        with patch.object(binary, "REQUIRED", {name}), ZipFile(contents) as z, \
                self.assertRaisesRegex(ValueError, "revision mismatch"):
            binary.audit(z, release.entries(z, ""), "1.2.3", revision="a" * 40)

    def test_changed_application_source_invalidates_prebuilt_archive(self):
        contents = io.BytesIO()
        inputs = binary.build_inputs()
        archive(contents, {binary.INPUTS: inputs})
        paths = (line.split("  ", 1)[1] for line in inputs.decode().splitlines())
        sources = {name: (binary.ROOT / name).read_bytes() for name in paths}
        sources["src/Viewer.Core/PlaybackComponents.cs"] += b"// later edit"
        with patch.object(binary, "REQUIRED", {binary.INPUTS}), ZipFile(contents) as z, \
                self.assertRaisesRegex(ValueError, "build inputs differ"):
            binary.audit(z, release.entries(z, ""), "1.2.3", sources)


if __name__ == "__main__":
    unittest.main()
