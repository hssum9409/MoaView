"""Exercise publication boundaries without network, app builds, or a real Git tag."""
import hashlib
import io
import sys
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch
from zipfile import ZipFile

import prepare_release as release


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
                patch.object(release.subprocess, "check_output", return_value=tree.getvalue()), \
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


if __name__ == "__main__":
    unittest.main()
