"""Generate two short original piano-like phrases and local decoder checks."""
import math
import struct
import subprocess
import wave
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "artifacts/checks/music"
RATE = 44100


def phrase(path, chords):
    samples = bytearray()
    for chord in chords:
        notes = [440 * 2 ** ((midi - 69) / 12) for midi in chord]
        for i in range(2 * RATE):
            t = i / RATE
            sample = 0
            for j, freq in enumerate(notes):
                s = t - j * .18
                if s < 0:
                    continue
                angle = 2 * math.pi * freq * s
                env = min(1, s * 50, (2 - t) * 5) * math.exp(-1.55 * s)
                sample += env * (math.sin(angle) + .22 * math.sin(2 * angle) + .06 * math.sin(3 * angle))
            samples.extend(struct.pack("<h", int(3600 * sample)))
    with wave.open(str(path), "wb") as stream:
        stream.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        stream.writeframes(samples)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    first = OUT / "01 바람.wav"
    second = OUT / "02 산책.wav"
    phrase(first, [(48, 55, 64, 74), (43, 55, 62, 71), (45, 52, 60, 67), (41, 53, 64, 69), (48, 55, 62, 64)])
    phrase(second, [(50, 57, 65, 72), (53, 60, 64, 69), (48, 57, 62, 67), (43, 55, 59, 62)])
    for ext in ("mp3", "flac", "m4a", "aac", "ogg", "opus", "wma", "aiff", "aif"):
        target = second.with_suffix("." + ext)
        subprocess.run(["ffmpeg", "-loglevel", "error", "-nostdin", "-y", "-i", str(second), str(target)], check=True)
    print(f"Audio samples ready in {OUT}")


if __name__ == "__main__":
    main()
