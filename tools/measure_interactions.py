"""Compare a specific MoaView revision with the working tree using a single WPF test driver."""
import argparse
import csv
import ctypes
import hashlib
from io import BytesIO
import json
import os
from pathlib import Path
import platform
import shutil
import sqlite3
import subprocess
import tempfile
import time
import zipfile

from PIL import Image, ImageDraw, __version__ as pillow_version

from measure_performance import ROOT, CHECKS, RELEASE, baseline, build, report


def shelf_fixtures(work):
    album = work / "album"
    album.mkdir()
    for i in range(200):
        Image.new("RGB", (320, 180), (i, 80, 110)).save(album / f"{i:03}.jpg")
    for name in ("shelf", "small", "nested"):
        db = sqlite3.connect(work / f"{name}.sqlite")
        try:
            with db:
                db.execute("CREATE TABLE marks(path TEXT PRIMARY KEY COLLATE NOCASE, stars INTEGER, favorite INTEGER, held INTEGER)")
                parent = str(album / "old").upper() if name == "nested" else r"C:\LIBRARY\2025"
                if name != "small":
                    db.executemany("INSERT INTO marks VALUES (?, ?, ?, ?)",
                                   ((rf"{parent}\TRIP-{i // 500:03}\IMG_{i:06}.JPG", i % 5 + 1, i % 2, i % 3 == 0)
                                    for i in range(99800)))
                db.executemany("INSERT INTO marks VALUES (?, ?, 0, 1)",
                               ((str(album / f"{i:03}.jpg").upper(), 5 - i % 5) for i in range(200)))
        finally:
            db.close()


def archive_fixtures(work):
    # Index and selection only. No video decoding or external media files.
    with zipfile.ZipFile(work / "tracks.zip", "w") as archive:
        for i in range(4000):
            index = (i * 197) % 4000
            stem = f"기록/여행 {index // 200 + 1}/산책 {index % 200 + 1}"
            archive.writestr(zipfile.ZipInfo(stem + ".mp4"), b"catalog stub")
            archive.writestr(zipfile.ZipInfo(stem + ".srt"), b"1\n00:00:00,000 --> 00:00:03,000\nWalk\n")


def comic_fixtures(work):
    with zipfile.ZipFile(work / "pages.cbz", "w") as archive:
        page = Image.new("RGB", (768, 1080), "#f4efe3")
        draw = ImageDraw.Draw(page)
        for y in (50, 374, 698):
            draw.rectangle((44, y, 724, y + 288), fill="#adb8aa", outline="#334455", width=4)
            draw.polygon([(48, y + 282), (391, y + 48), (720, y + 282)], fill="#487376")
        for i in range(8000):
            draw.rectangle((48, 1000, 720, 1070), fill="#f4efe3")
            draw.text((60, 1015), f"Walk   /   {i + 1:04d}", fill="#28343d", font_size=24)
            buffer = BytesIO()
            # A known panorama splits the otherwise portrait-only sequence.
            current = page.transpose(Image.Transpose.ROTATE_90) if i == 6000 else page
            current.save(buffer, "JPEG", quality=85)
            if i == 0:
                (work / "pages.jpg").write_bytes(buffer.getvalue())
            archive.writestr(zipfile.ZipInfo(f"{i // 200 + 1}/{i + 1:04}.jpg"), buffer.getvalue())


def reading_fixtures(work):
    with zipfile.ZipFile(work / "novel.epub", "w") as archive:
        def write(path, text):
            archive.writestr(zipfile.ZipInfo(path), text.encode("utf-8"),
                             zipfile.ZIP_STORED if path == "mimetype" else zipfile.ZIP_DEFLATED)

        write("mimetype", "application/epub+zip")
        write("META-INF/container.xml", '<container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">'
              '<rootfiles><rootfile full-path="book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>')
        manifest, spine = [], []
        for i in range(10):
            key = f"part{i}"
            manifest.append(f'<item id="{key}" href="{key}.xhtml" media-type="application/xhtml+xml"/>')
            spine.append(f'<itemref idref="{key}"/>')
            parts = []
            for j in range(120):
                landmark = ("도서관", "분수대", "돌담", "가로수", "시계탑", "연못", "가게")[(i + j) % 7]
                sentence = ("처마 끝에 잠시 앉았던 새가 날아갔다.", "책 사이에 낀 작은 메모 한 장을 발견했다.",
                            "물결을 따라 흩어지던 빛은 금세 사라졌다.")[j % 3]
                parts.append(f'<p id="p{j}"><strong>{i + 1}월 {j % 28 + 1}일</strong> 오늘은 {landmark} 옆을 지났다. '
                             f'{sentence} 걸음을 멈추고 수첩을 펼쳤다. 그때 본 풍경을 그려 두었다가 나중에 '
                             f'<em>그림 {i * 120 + j + 1}</em>과 나란히 놓고 보기로 했다. '
                             f'<a href="#p{(j + 1) % 120}">다음 기록</a></p>')
            write(f"{key}.xhtml", '<html xmlns="http://www.w3.org/1999/xhtml" lang="ko"><head><title>기록</title>'
                  f'</head><body><h1>제{i + 1}장</h1>{"".join(parts)}</body></html>')
        write("book.opf", '<package version="3.0" xmlns="http://www.idpf.org/2007/opf" unique-identifier="uid">'
              '<metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title>산책 수첩</dc:title>'
              '<dc:identifier id="uid">walk</dc:identifier><dc:language>ko</dc:language></metadata>'
              f'<manifest>{"".join(manifest)}</manifest><spine>{"".join(spine)}</spine></package>')


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def system_times():
    idle, kernel, user = (ctypes.c_uint64() for _ in range(3))
    if not ctypes.windll.kernel32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kernel), ctypes.byref(user)):
        raise ctypes.WinError()
    return idle.value, kernel.value + user.value


def measure(exe, work, task, runs, log):
    # Neither run inherits a cursor, a thumbnail cache or the user's app settings.
    data = exe.parent / "Data"
    if data.exists():
        if data.resolve().parent != exe.parent or exe.parent.parent != work:
            raise ValueError("Unexpected profile location")
        data.rename(exe.parent / ("profile-" + log.stem))
    idle, total = system_times()
    start = time.perf_counter()
    with log.open("wb") as output:
        result = subprocess.run([exe, "--performance", work, task, str(runs)], cwd=ROOT,
                                stdout=output, stderr=subprocess.STDOUT, timeout=1800,
                                env=dict(os.environ, MOAVIEW_SKIP_ASSOCIATION_UPDATE="1"))
    elapsed = time.perf_counter() - start
    idle_end, total_end = system_times()
    if result.returncode:
        raise RuntimeError(f"{task} failed, see {log}")
    lines = log.read_text(encoding="utf-8").splitlines()
    timings = [line.split(",")[1:] for line in lines if line.startswith("PERF,")]
    checks = [line for line in lines if line.startswith("CHECK,")]
    counts = {
        "shelf": {"panel": runs, "stars": runs, "favorite-filtered": runs, "panel-small": runs, "panel-nested": runs},
        "archive": {"zip-catalog": runs, "zip-open": 1, "subtitle": runs * 3, "zip-selection": runs * 3},
        "comic": {"cbz-decode": runs * 5, "jpeg-decode": runs * 5, "cbz-open": 1, "cbz-switch": 1,
                  "cbz-pair": runs * 2, "cbz-cached": runs * 3, "cbz-mixed": runs * 3, "cbz-turn": runs * 2,
                  "cbz-with-strip": runs * 2, "cbz-restore": 1, "cbz-burst": runs,
                  "cbz-paused": runs, "cbz-cycle": runs},
        "reading": {"epub-first": 1, "epub-open": 1, "paper": runs, "spacing": runs,
                    "direction": runs, "font-new": runs, "font-undo": runs, "font-redo": runs,
                    "epub-next": runs, "epub-back": runs, "epub-return": runs},
        "turns": {"epub-open-turn": 1, "epub-press": 1, "epub-resume": 1},
    }[task]
    for name, count in counts.items():
        if [int(i) for metric, i, *_ in timings if metric == name and int(i) >= 0] != list(range(count)):
            raise ValueError(f"Incomplete measurements for {name}, see {log}")
    if not checks:
        raise ValueError(f"No correctness evidence in {log}")
    peak, private, ticks = next(map(int, line.split(",")[1:]) for line in lines if line.startswith("PROCESS,"))
    return timings, checks, dict(seconds=elapsed, system_busy=1 - (idle_end - idle) / (total_end - total),
                                 peak_working_set=peak, private_bytes=private, process_cpu_seconds=ticks / 1e7)


def main():
    fixtures = {"shelf": shelf_fixtures, "archive": archive_fixtures, "comic": comic_fixtures,
                "reading": reading_fixtures, "turns": reading_fixtures}
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--task", choices=fixtures, help="Run only one workload")
    parser.add_argument("--rounds", type=int, default=4, choices=(2, 4, 6, 8))
    parser.add_argument("--samples", type=int, default=6, choices=range(1, 15))
    args = parser.parse_args()
    tasks = [args.task] if args.task else list(fixtures)
    CHECKS.mkdir(exist_ok=True, parents=True)
    output = Path(tempfile.mkdtemp(prefix="interactions-", dir=CHECKS)).resolve()
    print(f"Baseline {RELEASE}\nResults {output}", flush=True)
    rows, expected, processes = [], {}, {}
    with tempfile.TemporaryDirectory(prefix="run-", dir=output) as tmp:
        work = Path(tmp).resolve()
        if work.parent != output:
            raise ValueError("Unexpected work directory")
        source = baseline(work, RELEASE)
        programs = {"original": build(source, work / "A"), "candidate": build(ROOT, work / "B")}
        shutil.copyfile(programs["original"].with_suffix(".dll"), programs["candidate"].with_suffix(".dll"))
        for make_fixtures in dict.fromkeys(fixtures[task] for task in tasks):
            make_fixtures(work)
        binaries = ("Viewer.Smoke.dll", "MoaView.dll", "Viewer.Core.dll", "decoder/MoaView.DecodeHost.dll",
                    "decoder/Viewer.Imaging.dll", "decoder/Viewer.Core.dll")
        manifest = {
            "baseline": RELEASE, "tasks": tasks, "rounds": args.rounds, "samples": args.samples,
            "os": platform.platform(), "cpu": platform.processor(), "logical_cores": os.cpu_count(),
            "python": platform.python_version(), "pillow": pillow_version,
            "sdk": subprocess.check_output(["dotnet", "--version"], cwd=ROOT, text=True).strip(),
            "input_sha256": {name: digest(work / name) for name in
                             ("shelf.sqlite", "small.sqlite", "nested.sqlite", "album/000.jpg", "pages.cbz", "pages.jpg",
                              "tracks.zip", "novel.epub") if (work / name).is_file()},
            "sha256": {label: {name: digest(exe.parent / name) for name in binaries} for label, exe in programs.items()},
        }
        if manifest["sha256"]["original"]["Viewer.Smoke.dll"] != manifest["sha256"]["candidate"]["Viewer.Smoke.dll"]:
            raise ValueError("Mismatched test drivers")
        (output / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
        with (output / "samples.csv").open("w", encoding="utf-8", newline="") as out:
            writer = csv.writer(out)
            writer.writerow(["round", "build", "case", "sample", "ms", "process_allocated_bytes"])
            for r in range(1, args.rounds + 1):
                for task in tasks:
                    for label in (programs if r % 2 else reversed(programs)):
                        log = output / f"{r}-{task}-{label}.log"
                        print(f"Round {r} {task} {label}", flush=True)
                        timings, checks, processes[log.stem] = measure(programs[label], work, task, args.samples, log)
                        (output / "processes.json").write_text(json.dumps(processes, indent=2), encoding="utf-8")
                        reference = expected.setdefault(task, checks)
                        if reference != checks:
                            idx = next((i for i, (a, b) in enumerate(zip(reference, checks)) if a != b),
                                       min(len(reference), len(checks)))
                            raise ValueError(f"Output differs at check {idx + 1}: "
                                             f"{reference[idx:idx + 1]} vs {checks[idx:idx + 1]}, see {log}")
                        for row in timings:
                            rows.append([r, label, *row])
                            writer.writerow(rows[-1])
                        out.flush()
    print("Matched checks per build and round:", {name: len(lines) for name, lines in expected.items()})
    (output / "summary.json").write_text(json.dumps(report(rows, "processBytes"), indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
