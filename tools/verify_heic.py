"""Cross-check the local release's HEIC reader with an independent FFmpeg decode."""
import argparse
from pathlib import Path
import subprocess

from decoder_probe import ROOT, RELEASE, decoder, read_photo


PHOTO = ROOT / ".tools/libheif-1.23.7/examples/example.heic"


def compare(pixels, index):
    # example.heic holds two 1280 x 854 pictures, each with a 320 x 212 thumbnail.
    reference = subprocess.check_output([
        "ffmpeg", "-loglevel", "error", "-nostdin", "-i", str(PHOTO), "-map", f"0:{index}",
        "-frames:v", "1", "-pix_fmt", "bgra", "-f", "rawvideo", "-"
    ], creationflags=subprocess.CREATE_NO_WINDOW, timeout=25)
    if len(pixels) != len(reference):
        raise RuntimeError("Pixel buffer length mismatch")
    differences = [abs(reference[i+c] - pixels[i+c]) for i in range(0, len(reference), 4*23) for c in (0, 1, 2)]
    mae = sum(differences) / len(differences)
    print(f"FFmpeg stream {index}, RGB samples {len(differences)}, MAE {mae:.3f}, p95 {sorted(differences)[int(.95*len(differences))]}")
    return mae


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path, nargs="?", default=RELEASE)
    with decoder(parser.parse_args().folder) as worker:
        info, pixels = read_photo(worker, PHOTO)
    if info["Info"]["Format"] != "HEIC" or (info["Width"], info["Height"]) != (1280, 854):
        raise RuntimeError("Unexpected primary image format or size")
    primary, alternate = (compare(pixels, i) for i in (0, 2))
    if primary >= 8 or alternate <= 3 * primary:
        raise RuntimeError("Primary photo does not agree with the reference")
    print("PASS  1280 x 854 primary image and independent HEVC decoding")
