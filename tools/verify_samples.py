"""Verify the small sample ZIP after extracting it into a Korean path."""
import argparse
from io import BytesIO
from pathlib import Path
import struct
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from decoder_probe import RELEASE, ROOT, decoder, read_photo
from sample_archive import NAME, READING, READING_NAMES, SAMPLES, examples, raw_examples


def check_picture(worker, file):
    response, pixels = read_photo(worker, file, hdr=True)
    info = response["Info"]
    size = response["Width"], response["Height"]
    group = file.parent.name[:2]
    if group == "01" or file.parent.parent.name == "05 폴더 탐색":
        expected = {".heic": (128, 192), ".heif": (192, 128)}.get(file.suffix, (960, 540))
        if size != expected or info["Count"] != 1:
            raise ValueError(f"Unexpected dimensions or frame count for {file.name}")
    elif group == "02":
        expected = 3 if file.suffix == ".apng" else 5
        if not info["Animated"] or info["Count"] != expected:
            raise ValueError(f"Unexpected frame count for {file.name}")
        if read_photo(worker, file, expected-1)[1] == pixels or read_photo(worker, file)[1] != pixels:
            raise ValueError(f"Last and first frame mismatch in {file.name}")
        print("Animation", file.name, "frames", expected, "forward and reverse match")
    elif group == "03":
        if size != (192, 128) or not response["HasScRgb"] or info["Transfer"] != (16 if file.stem == "pq" else 18):
            raise ValueError(f"Missing or unexpected HDR metadata for {file.name}")
        # BGRA8 preview followed by RGBA16F. Sample the middle of each of the four vertical bands.
        steps = [struct.unpack_from("<e", pixels, 192*128*4 + (64*192+x)*8)[0] for x in (24, 72, 120, 168)]
        if not (0 <= steps[0] < steps[1] < steps[2] < steps[3] and 1 < steps[3] < 16):
            raise ValueError(f"Unexpected luminance in {file.name}: {steps}")
        print("HDR", file.name, "FP16", *[round(s, 4) for s in steps])
    elif group == "04":
        if any(abs(c-188) > 5 for c in pixels[:3]):
            raise ValueError(f"Wrong ICC conversion for {file.name}")
        print("ICC", file.name, list(pixels[:3]))
    elif group == "06":
        expected = {".heic": (192, 128), ".avif": (960, 540)}.get(file.suffix, (96, 64))
        if size != expected or info["Count"] != 1:
            raise ValueError(f"Unexpected comparison image size or count for {file.name}")
        if file.suffix == ".heic" and abs(pixels[-1] - 91) > 3:
            raise ValueError("Missing HEIC transparency")
    else:
        raise ValueError(f"Unknown group {group}")


def verify_reading(archive):
    prefix = f"{NAME}/10 전자책과 압축 파일/"
    data = {name: archive.read(prefix + name) for name in READING_NAMES}
    for name, body in data.items():
        if body != (READING / name).read_bytes():
            raise ValueError(f"Reading example differs from original: {name}")
    with ZipFile(BytesIO(data["여백의 기록.epub"])) as epub:
        if epub.testzip() or epub.read("mimetype") != b"application/epub+zip":
            raise ValueError("Invalid EPUB example")
    if not data["스케치.pdf"].startswith(b"%PDF-"):
        raise ValueError("Invalid PDF example")
    with ZipFile(BytesIO(data["도시 스케치.cbz"])) as comic:
        if comic.testzip() or comic.namelist() != [f"여백/{i:02}.png" for i in range(8)]:
            raise ValueError("Unexpected comic pages")
        cover = comic.read("여백/00.png")
    for name, paths in (
        ("압축 도서.zip", ["글/여백의 기록.epub"]),
        ("압축 문서.zip", ["문서/스케치.pdf"]),
        ("모음.zip", ["문서/스케치.pdf", "글/여백의 기록.epub", "사진/표지.png"]),
    ):
        with ZipFile(BytesIO(data[name])) as bundle:
            if bundle.namelist() != paths or any(
                bundle.read(path) != (cover if path.endswith(".png") else data[Path(path).name]) for path in paths
            ):
                raise ValueError(f"Unexpected book in {name}")
    with ZipFile(BytesIO(archive.read(prefix + "자막 재생.zip"))) as movies:
        if (len(movies.namelist()) != 4
                or movies.read("영상/01 색상 테스트.mp4") != (SAMPLES / "한글 테스트/04.mp4").read_bytes()
                or movies.read("영상/02 무음 테스트.mp4") != (SAMPLES / "silent.mp4").read_bytes()
                or "Ctrl+L" not in movies.read("영상/01 색상 테스트.srt").decode()
                or not movies.read("영상/02 무음 테스트.vtt").decode().startswith("WEBVTT\n\n")):
            raise ValueError("Invalid movie or subtitle sample")


def verify(folder):
    with TemporaryDirectory(dir=ROOT / ".tools", prefix="확인용 표본 ") as stage, \
            ZipFile(ROOT / "artifacts" / (NAME + ".zip")) as archive, decoder(folder) as worker:
        photos = videos = 0
        pages = {}
        for name, source in examples():
            data = archive.read(f"{NAME}/{name}")
            if name.startswith("05 폴더 탐색/"):
                pages[name.split("/", 1)[1]] = data
                day = {"1": 4, "2": 9, "10": 7}[Path(name).stem]
                if archive.getinfo(f"{NAME}/{name}").date_time[:3] != (2025, 1, day):
                    raise ValueError(f"Unexpected folder example date for {name}")
            if data != (SAMPLES / source).read_bytes():
                raise ValueError(f"Archive differs from original sample {name}")
            if name.endswith(".mp4"):
                videos += 1
                continue  # Video playback is covered by VerifyPortable.ps1.
            file = Path(stage) / NAME / name
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_bytes(data)
            check_picture(worker, file)
            photos += 1
        with ZipFile(BytesIO(archive.read(f"{NAME}/07 이어보기/테스트 사진.cbz"))) as book:
            if len(pages) != 7 or book.namelist() != list(pages):
                raise ValueError("Unexpected CBZ order or page count")
            for path, data in pages.items():
                if book.read(path) != data:
                    raise ValueError(f"CBZ page differs from decoded picture {path}")
        for song in ("01 바람.wav", "02 산책.mp3"):
            if archive.read(f"{NAME}/08 배경음악/{song}") != (ROOT / "artifacts/checks/music" / song).read_bytes():
                raise ValueError(f"Song differs from playback fixture {song}")
        if archive.read(f"{NAME}/시작하기.txt") != (ROOT / "docs/기능확인.txt").read_bytes():
            raise ValueError("Outdated sample guide")
        counter = archive.read(f"{NAME}/02 프레임 이동/05 프레임 번호.mp4")
        if counter != (ROOT / "artifacts/checks/frames/counter.mp4").read_bytes():
            raise ValueError("Counter differs from the verified frame sample")
        for title, (source, dimensions) in raw_examples.items():
            file = Path(stage) / NAME / "09 카메라 RAW" / title
            data = archive.read(f"{NAME}/09 카메라 RAW/{title}")
            if data != (ROOT / "artifacts/checks/raw" / source).read_bytes():
                raise ValueError("Unexpected RAW fixture contents")
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_bytes(data)
            fit, _ = read_photo(worker, file, edge=384)
            full, pixels = read_photo(worker, file, limit=dimensions)
            if fit["Info"]["Raw"] != (2 if source == "portrait.dng" else 1) or full["Info"]["Raw"] != 2:
                raise ValueError("Wrong RAW display mode")
            if (full["Width"], full["Height"]) != dimensions or max(pixels[1::12292]) < 128:
                raise ValueError("Wrong RAW output size or color")
        verify_reading(archive)
        if (photos, videos, len(archive.namelist())) != (33, 1, 49):
            raise ValueError("Unexpected sample count")
        print("PASS 48 samples and guide, including EPUB, PDF, 2 CBZs, ZIP books and MP4s with SRT/VTT")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path, nargs="?", default=RELEASE)
    verify(parser.parse_args().folder)
