"""Bundle a small, known-good subset of the generated media for hands-on checks."""
from hashlib import sha256
from io import BytesIO
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
SAMPLES = ROOT / "artifacts/samples"
VERSION = ElementTree.parse(ROOT / "Directory.Build.props").findtext("./PropertyGroup/Version")
if not VERSION or len(VERSION.split(".")) != 3 or not all(part.isdecimal() for part in VERSION.split(".")):
    raise ValueError("Invalid project version")
NAME = f"MoaView-{VERSION}-samples"
READING = ROOT / "artifacts/checks" / VERSION / "reading-samples"
READING_NAMES = ("여백의 기록.epub", "스케치.pdf", "압축 도서.zip", "압축 문서.zip", "모음.zip", "도시 스케치.cbz")


raw_examples = {
    "01 내장 미리보기.dng": ("chart.dng", (3072, 2048)),
    "02 세로 사진.dng": ("portrait.dng", (512, 768)),
    "03 RAW 묶음.eip": ("package.eip", (3072, 2048)),
}


def examples():
    for name in ("01.jpg", "02.webp", "03.avif", "04.mp4", "05.png"):
        yield "01 사진과 동영상/" + name, "한글 테스트/" + name
    yield "01 사진과 동영상/06.heic", "color/rotated.heic"
    yield "01 사진과 동영상/07.heif", "color/tiles.heif"
    for i, name in enumerate(("loop.gif", "loop.webp", "blend.apng", "loop.avif"), 1):
        yield f"02 프레임 이동/{i:02}{Path(name).suffix}", name
    for signal in ("pq", "hlg"):
        for ext in ("heic", "avif", "png"):
            yield f"03 HDR/{signal}.{ext}", f"color/{signal}.{ext}"
    for ext in ("avif", "heic", "jpg", "png", "webp"):
        yield f"04 ICC/linear.{ext}", f"color/linear.{ext}"
    for directory, indexes in (("a1", (1, 2, 10)), ("a2", (1, 2)), ("a3", (1, 2))):
        for number in indexes:
            source = {1: "01.jpg", 2: "02.webp", 10: "03.avif"}[number]
            yield f"05 폴더 탐색/{directory}/{number}{Path(source).suffix}", "한글 테스트/" + source
    yield "06 비교와 변환/01 원본.jpg", "reference.jpg"
    yield "06 비교와 변환/02 사본.jpg", "reference.jpg"
    yield "06 비교와 변환/03 다른 형식.png", "corners.png"
    yield "06 비교와 변환/04 투명.heic", "color/alpha.heic"
    yield "06 비교와 변환/05 사진.avif", "한글 테스트/03.avif"


def sample_contents():
    manifest = (SAMPLES / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()
    hashes = {path: digest for digest, path in (line.split("  ", 1) for line in manifest)}
    contents = {"시작하기.txt": (ROOT / "docs/기능확인.txt").read_bytes()}
    for destination, source in examples():
        data = (SAMPLES / source).read_bytes()
        if sha256(data).hexdigest() != hashes[source]:
            raise ValueError(f"Unexpected media contents in {source}")
        contents[destination] = data
    book = BytesIO()
    with ZipFile(book, "w", ZIP_DEFLATED) as pages:
        for name, data in contents.items():
            if name.startswith("05 폴더 탐색/"):
                pages.writestr(ZipInfo(name.split("/", 1)[1]), data, compress_type=ZIP_DEFLATED)
    contents["07 이어보기/테스트 사진.cbz"] = book.getvalue()
    for song in ("01 바람.wav", "02 산책.mp3"):
        contents["08 배경음악/" + song] = (ROOT / "artifacts/checks/music" / song).read_bytes()
    contents["02 프레임 이동/05 프레임 번호.mp4"] = (ROOT / "artifacts/checks/frames/counter.mp4").read_bytes()
    for title, (source, _) in raw_examples.items():
        contents["09 카메라 RAW/" + title] = (ROOT / "artifacts/checks/raw" / source).read_bytes()
    for name in READING_NAMES:
        contents["10 전자책과 압축 파일/" + name] = (READING / name).read_bytes()
    silent = (SAMPLES / "silent.mp4").read_bytes()
    if sha256(silent).hexdigest() != hashes["silent.mp4"]:
        raise ValueError("Unexpected media contents in silent.mp4")
    playback = BytesIO()
    with ZipFile(playback, "w") as movies:
        for name, data in (
            ("영상/01 색상 테스트.mp4", contents["01 사진과 동영상/04.mp4"]),
            ("영상/01 색상 테스트.srt", "1\n00:00:00,000 --> 00:00:04,900\nCtrl+L로 자막을 켜고 끕니다.\n".encode()),
            ("영상/02 무음 테스트.mp4", silent),
            ("영상/02 무음 테스트.vtt", "WEBVTT\n\n00:00:00.000 --> 00:00:01.950\n무음 영상의 WebVTT 자막입니다.\n".encode()),
        ):
            movies.writestr(ZipInfo(name), data, compress_type=ZIP_DEFLATED)
    contents["10 전자책과 압축 파일/자막 재생.zip"] = playback.getvalue()
    return contents


def main():
    contents = sample_contents()
    output = ROOT / "artifacts" / (NAME + ".zip")
    with ZipFile(output, "x", ZIP_DEFLATED) as package:
        for name, data in contents.items():
            # ZIP timestamps keep the sample's date order different from name order.
            day = {"1": 4, "2": 9, "10": 7}.get(Path(name).stem, 1)
            entry = ZipInfo(f"{NAME}/{name}", (2025, 1, day, 12, 0, 0))
            package.writestr(entry, data, compress_type=ZIP_DEFLATED)
    with ZipFile(output) as package:
        if len(package.namelist()) != len(contents):
            raise ValueError("Unexpected sample count")
        for name, data in contents.items():
            if package.read(f"{NAME}/{name}") != data:
                raise ValueError(f"Archive mismatch in {name}")
    print(f"Verified {len(contents)-1} media files and guide, {output.stat().st_size} bytes")


if __name__ == "__main__":
    main()
