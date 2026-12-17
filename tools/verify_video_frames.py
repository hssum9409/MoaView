"""Read the visible stripe code, independently of the reader's time and FPS."""
import argparse
from pathlib import Path
import struct
import subprocess
from time import perf_counter

ROOT = Path(__file__).resolve().parents[1]
SAMPLES = ROOT / "artifacts/checks/frames"
HEADER = struct.Struct("<qiiii")


def read(reader, movie, anchor, delta, expected):
    raw = subprocess.run([str(reader), str(movie)], input=struct.pack("<qii", anchor, delta, 0),
                         capture_output=True, timeout=14)
    if raw.returncode or len(raw.stdout) < HEADER.size:
        raise AssertionError(f"exit {raw.returncode} at {anchor} us, delta {delta}, expected {expected}")
    us, w, h, num, den = HEADER.unpack_from(raw.stdout)
    pixels = raw.stdout[HEADER.size:]
    if (w, h) != (192, 96) or len(pixels) != w * h * 4 or min(num, den) <= 0:
        raise AssertionError(f"invalid frame header {(w, h, num, den)}")
    actual = sum(1 << i for i in range(8) if pixels[(w * (h // 2) + (2*i+1)*w//16)*4] > 125)
    if actual != expected:
        raise AssertionError(f"expected {expected}, got {actual} at {us} us, from {anchor} us delta {delta}")
    return us


def verify(reader, movie, thorough=False):
    start = perf_counter()
    us = read(reader, movie, 0, -1, 0)
    count = 1
    index = 0
    targets = [1, 2, 11, 12, 13, 23, 24, 25, 48, 50, 94, 95, 94, 73, 72, 71, 60, 36, 24, 12, 1, 0]
    if thorough:
        targets = list(range(1, 96)) + list(range(94, -1, -1)) + targets
    for target in targets:
        us = read(reader, movie, us, target - index, target)
        index = target
        count += 1
        if index == 95:
            us = read(reader, movie, us, 1, 95)
            count += 1
    print(f"PASS {movie.name}: {count} images, {perf_counter()-start:.2f} s", flush=True)
    return count


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--reader", type=Path, default=ROOT / ".tools/ffreader/bin/MoaView.FrameReader.exe")
    parser.add_argument("--all", action="store_true", help="Step through every image in both directions")
    parser.add_argument("--pattern", default="frame-*")
    args = parser.parse_args()
    clips = sorted(SAMPLES.glob(args.pattern))
    if not clips or not args.reader.is_file():
        raise SystemExit("Build the frame reader and run tools/frame_samples.py first.")
    failed = total = 0
    for clip in clips:
        try:
            total += verify(args.reader, clip, args.all)
        except (AssertionError, subprocess.TimeoutExpired) as error:
            print(f"FAIL {clip.name}: {error}", flush=True)
            failed += 1
    if failed:
        raise SystemExit(f"{failed} failure(s)")
    print(f"PASS {len(clips)} movies, {total} frames")


if __name__ == "__main__":
    main()
