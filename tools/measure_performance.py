"""Compare two Release builds on the same NTFS directory, SQLite seed and GIF."""
import argparse
import csv
import hashlib
import json
import math
import os
import platform
from pathlib import Path
import shutil
import sqlite3
import statistics
import subprocess
import tempfile
import zipfile

from PIL import Image, ImageDraw, __version__ as pillow_version

ROOT = Path(__file__).resolve().parents[1]
CHECKS = ROOT / "artifacts/checks"
BASE = "bc69962a44929bafa9f24a4487d274c20b7247ee"
LEGACY_DRIVER = "92af8eda070680df12b1a25a1936da5e50e7f283"
RELEASE = "574798a653a103c82cd4b3950843dfdc58631855"


def fixtures(work):
    # Existing files exercise the real OS enumerator. Their contents are never decoded.
    photos = work / "photos"
    photos.mkdir()
    names = []
    for i in range(1, 30001):
        name = f"여행 2025-03-{(i - 1) // 1000 + 1:02} IMG_{(i - 1) % 1000 + 1}.{('jpg', 'JPG', 'cr3', 'MP4')[i % 4]}"
        (photos / name).touch()
        names.append(name)
        if i % 5 == 0:
            (photos / f"{name}.xmp").touch()
    (work / "order.txt").write_text("\n".join(names), encoding="utf-8")

    photo = work / "single" / "표시.jpg"
    photo.parent.mkdir()
    Image.new("RGB", (320, 180), "#338bc2").save(photo)
    db = sqlite3.connect(work / "seed.sqlite")
    try:
        with db:
            db.execute("CREATE TABLE marks(path TEXT PRIMARY KEY COLLATE NOCASE, stars INTEGER, favorite INTEGER, held INTEGER)")
            db.executemany("INSERT INTO marks VALUES (?, ?, ?, ?)",
                           ((rf"C:\ALBUM\2025\SHOOT-{i // 500:03}\IMG_{i:06}.JPG", i % 5 + 1, i % 2, i % 3 == 0)
                            for i in range(99999)))
            db.execute("INSERT INTO marks VALUES (?, 4, 0, 1)", (str(photo).upper(),))
    finally:
        db.close()

    # A moving object on an opaque background. GIF stores only changed rectangles.
    frames = []
    for i in range(480):
        image = Image.new("P", (640, 360))
        image.putpalette(bytes(c for n in range(256) for c in (n, 255 - n, n ^ 85)))
        shape = ImageDraw.Draw(image)
        x, y = abs(560 - (i * 7) % 1120), abs(280 - (i * 5) % 560)
        shape.ellipse((x, y, x + 79, y + 79), fill=i % 254 + 1, outline=255, width=3)
        frames.append(image)
    save_gif(work, frames)
    frames.clear()

    # Also cover full-canvas frames that would quickly exhaust rectangle history.
    pattern = Image.frombytes("P", (640, 360), bytes((x // 4 + y // 3) % 256 for y in range(360) for x in range(640)))
    pattern.putpalette(bytes(c for i in range(256) for c in (i, 255 - i, (i * 7) % 256)))
    for i in range(120):
        image = pattern.point([(j + i * 5) % 256 for j in range(256)])
        x = 70 + abs(200 - (i * 9) % 400)
        ImageDraw.Draw(image).ellipse((x, 60, x + 140, 200), fill=(i * 13) % 254 + 1)
        frames.append(image)
    save_gif(work / "dense", frames)


def save_gif(work, frames):
    gif = work / "motion" / "loop.gif"
    gif.parent.mkdir(parents=True)
    frames[0].save(gif, save_all=True, append_images=frames[1:], duration=50, loop=0, optimize=False, disposal=1)
    hashes = []
    with Image.open(gif) as image:
        for i in range(len(frames)):
            image.seek(i)
            pixels = image.convert("RGBA").tobytes("raw", "BGRA")
            hashes.append(hashlib.sha256(pixels).hexdigest().upper())
    (work / "frames.txt").write_text("\n".join(hashes), encoding="ascii")


def baseline(work, revision, drivers=None):
    # Export tracked inputs without switching branches or touching the working tree.
    source = work / "source"
    archive = work / "base.zip"
    def export(commit, *paths):
        subprocess.run(["git", "archive", "--format=zip", "-o", archive, commit, "--", *paths], cwd=ROOT, check=True)
        with zipfile.ZipFile(archive) as bundle:
            bundle.extractall(source)
    export(revision, "src", "tests", "Directory.Build.props", "Directory.Build.targets", "NuGet.Config", "global.json")
    if revision == BASE:
        # The original benchmark predates ebooks. The current smoke suite
        # references app APIs that do not exist in the old baseline.
        export(LEGACY_DRIVER, "tests/Viewer.Smoke")
    if drivers is None:
        # Both 0.10.0 comparisons use the same harness, including the GIF setup.
        drivers = ("PerformanceChecks.cs", "InteractionPerformance.cs") if revision == RELEASE else ()
    for name in drivers:
        harness = Path("tests/Viewer.Smoke") / name
        shutil.copyfile(ROOT / harness, source / harness)
    for pattern in (".tools/native/*.dll", ".tools/imaging/bin/*.dll", ".tools/ffreader/bin/*.dll",
                    ".tools/ffreader/bin/MoaView.FrameReader.exe"):
        for file in ROOT.glob(pattern):
            dest = source / file.relative_to(ROOT)
            dest.parent.mkdir(exist_ok=True, parents=True)
            shutil.copyfile(file, dest)
    return source


def build(source, target):
    project = "tests/Viewer.Smoke"
    subprocess.run(["dotnet", "restore", project, "--configfile", "NuGet.Config", "--locked-mode", "-v:q"],
                   cwd=source, check=True)
    subprocess.run(["dotnet", "build", project, "--no-restore", "-c", "Release", "-v:q"], cwd=source, check=True)
    output = source / project / "bin/Release/net10.0-windows/win-x64"
    shutil.copytree(output, target, ignore=shutil.ignore_patterns("Data", "MoaView.install"))
    return target / "Viewer.Smoke.exe"


def measure(exe, work, task, samples):
    result = subprocess.run([exe, "--performance", work, task, str(samples)], cwd=ROOT,
                            stdout=subprocess.PIPE, encoding="utf-8", timeout=240,
                            env=dict(os.environ, MOAVIEW_SKIP_ASSOCIATION_UPDATE="1"))
    if result.returncode:
        print(result.stdout, flush=True)
        result.check_returncode()
    rows = [line.split(",")[1:] for line in result.stdout.splitlines() if line.startswith("PERF,")]
    expected = {"all": ("folder", "favorite", "wrap", "reverse"), "dense": ("dense-wrap", "dense")}.get(task, (task,))
    for name in expected:
        count = 1 if name in ("burst", "wrap", "dense-wrap") else samples
        if [int(i) for metric, i, *_ in rows if metric == name and int(i) >= 0] != list(range(count)):
            raise ValueError(f"Incomplete measurements for {name}")
    return rows


def report(rows, byte_field="threadBytes"):
    summary = {}
    print("milliseconds   original p50/p95    candidate p50/p95    p50 speedup")
    for name in dict.fromkeys(row[2] for row in rows):
        metric = summary[name] = {}
        for label in ("original", "candidate"):
            rounds, first, allocations = {}, {}, []
            for r, build_name, case, i, ms, size in rows:
                if case != name or label != build_name:
                    continue
                if int(i) < 0:
                    first.setdefault(r, float(ms))
                    continue
                rounds.setdefault(r, []).append(float(ms))
                if size:
                    allocations.append(int(size))
            data = sorted(t for group in rounds.values() for t in group)
            metric[label] = dict(n=len(data), median=statistics.median(data), p95=data[math.ceil(0.95 * len(data)) - 1],
                                 byRound=[statistics.median(group) for group in rounds.values()],
                                 first=statistics.median(first.values()) if first else None)
            metric[label][byte_field] = statistics.median(allocations) if allocations else None
        a, b = metric["original"], metric["candidate"]
        metric["speedup"] = a["median"] / b["median"]
        metric["p95speedup"] = a["p95"] / b["p95"]
        print(f"{name:12} {a['median']:9.3f}/{a['p95']:8.3f}    {b['median']:9.3f}/{b['p95']:8.3f}    "
              f"{metric['speedup']:8.2f}x")
    return summary


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", default=BASE, help="Full commit SHA with a compatible folder/GIF driver")
    parser.add_argument("--rounds", type=int, default=4, choices=(2, 4, 6, 8))
    parser.add_argument("--samples", type=int, default=30)
    args = parser.parse_args()
    if len(args.baseline) != 40 or any(c not in "0123456789abcdef" for c in args.baseline):
        parser.error("use a full lowercase Git commit SHA")
    if not 1 <= args.samples <= 100:
        parser.error("choose 1-100 samples")
    CHECKS.mkdir(exist_ok=True, parents=True)
    output = Path(tempfile.mkdtemp(prefix="perf-", dir=CHECKS))
    print(f"Baseline {args.baseline}\nResults {output}", flush=True)
    rows = []
    with tempfile.TemporaryDirectory(prefix="run-", dir=output) as tmp:
        work = Path(tmp).resolve()
        if work.parent != output.resolve():
            raise ValueError("Unexpected temporary directory")
        programs = {"original": build(baseline(work, args.baseline), work / "A"), "candidate": build(ROOT, work / "B")}
        # A release bump changes assembly metadata even for identical test sources.
        # Use the runner built against the older API in both temporary copies.
        # Keep each build's own app, decoder, dependencies and runtime manifest.
        shutil.copyfile(programs["original"].with_suffix(".dll"), programs["candidate"].with_suffix(".dll"))
        fixtures(work)
        manifest = {
            "baseline": args.baseline, "rounds": args.rounds, "samples": args.samples,
            "os": platform.platform(), "python": platform.python_version(), "pillow": pillow_version,
            "sdk": subprocess.check_output(["dotnet", "--version"], cwd=ROOT, text=True).strip(),
            "input_sha256": {name: hashlib.sha256((work / name).read_bytes()).hexdigest()
                             for name in ("order.txt", "seed.sqlite", "motion/loop.gif", "dense/motion/loop.gif")},
            "sha256": {label: {name: hashlib.sha256((exe.parent / name).read_bytes()).hexdigest()
                                for name in ("Viewer.Smoke.dll", "MoaView.dll", "Viewer.Core.dll",
                                             "decoder/MoaView.DecodeHost.dll", "decoder/Viewer.Imaging.dll")}
                       for label, exe in programs.items()},
        }
        if manifest["sha256"]["original"]["Viewer.Smoke.dll"] != manifest["sha256"]["candidate"]["Viewer.Smoke.dll"]:
            raise ValueError("The benchmark builds must use the same test harness")
        (output / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
        with (output / "samples.csv").open("w", newline="", encoding="utf-8") as stream:
            writer = csv.writer(stream)
            writer.writerow(["round", "build", "case", "sample", "ms", "thread_allocated_bytes"])
            for r in range(1, args.rounds + 1):
                for label in (programs if r % 2 else reversed(programs)):
                    print(f"Round {r} {label}", flush=True)
                    for task in ("all", "forward", "burst", "paced", "dense", "filtered"):
                        for row in measure(programs[label], work, task, args.samples):
                            rows.append([r, label, *row])
                            writer.writerow(rows[-1])
                    stream.flush()
    (output / "summary.json").write_text(json.dumps(report(rows), indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
