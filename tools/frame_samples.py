"""Create local video stepping fixtures with a different 8-bit stripe code in each frame."""
from pathlib import Path
import subprocess
from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / "artifacts/checks/frames"


def numbered_clip():
    """User-facing counter. Keep the high-contrast machine fixtures out of the sample ZIP."""
    fonts = {size: ImageFont.truetype("segoeuib.ttf", size) for size in (20, 28, 206)}
    target = OUT / "counter.mp4"
    args = ["ffmpeg", "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24",
            "-video_size", "960x540", "-framerate", "24", "-i", "pipe:0", "-an", "-c:v", "libx264",
            "-threads", "3", "-g", "24", "-bf", "3", "-pix_fmt", "yuv420p", "-crf", "14",
            "-movflags", "+faststart", str(target)]
    with subprocess.Popen(args, stdin=subprocess.PIPE) as encoder:
        for i in range(96):
            image = Image.new("RGB", (960, 540), "#10151B")
            draw = ImageDraw.Draw(image)
            draw.ellipse((51, 49, 65, 63), fill="#91E5BF")
            draw.text((78, 54), "MoaView", font=fonts[28], fill="#E6F0ED", anchor="lm")
            draw.text((908, 55), "24 FPS     /     04 s", font=fonts[20], fill="#B2C0C7", anchor="rm")
            draw.line((51, 99, 909, 99), fill="#2C363C", width=2)
            draw.text((480, 336), f"{i+1:02}", font=fonts[206], fill="#9DECCB", anchor="ms")
            draw.text((480, 382), "FRAME   /   96", font=fonts[20], fill="#B2C0C7", anchor="mm")
            for j in range(96):
                x = 52 + 9*j
                top = 440 if i == j else (452 if j % 24 == 0 else 461)
                draw.rounded_rectangle((x, top, x+4, 484), radius=2, fill="#91E5BF" if j <= i else "#38464E")
            encoder.stdin.write(image.tobytes())
        encoder.stdin.close()
        if encoder.wait():
            raise RuntimeError("Could not generate sample counter")
    print("Numbered frames 1-96", target.name)


def encode(name, rate, options):
    frames = bytearray()
    for i in range(96):
        line = b"".join(bytes([230 if i & (1 << b) else 18]) * 24 for b in range(8))
        frames.extend(line * 96)
    target = OUT / name
    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-f", "rawvideo",
                    "-pix_fmt", "gray", "-video_size", "192x96", "-framerate", rate, "-i", "pipe:0",
                    "-an", "-pix_fmt", "yuv420p", *options, str(target)], input=frames, check=True)
    print("Frame codes 0-95", name)


def navigation_clip():
    """Long enough for three ten-second seeks, including on the Windows decoder."""
    subprocess.run(["ffmpeg", "-nostdin", "-loglevel", "error", "-y", "-f", "lavfi", "-i",
                    "testsrc2=s=320x180:r=24:d=40", "-an", "-c:v", "libx264", "-preset", "veryfast",
                    "-g", "24", "-threads", "2", str(OUT / "navigation.mp4")], check=True)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    navigation_clip()
    h264 = ["-c:v", "libx264", "-bf", "3", "-g", "12", "-crf", "9"]
    encode("frame-24.mp4", "24", h264)
    encode("frame-ntsc.mp4", "30000/1001", h264)
    encode("frame-25.webm", "25", ["-c:v", "libvpx-vp9", "-g", "12", "-crf", "14", "-b:v", "0"])
    encode("frame-60.mkv", "60", h264)
    encode("frame-variable.mp4", "30", ["-vf", "setpts=PTS+floor(N/3)*2", "-fps_mode", "vfr", *h264])
    encode("frame-hevc.m4v", "24", ["-c:v", "libx265", "-x265-params", "pools=2:log-level=error:keyint=24",
                                     "-tag:v", "hvc1", "-crf", "12", "-f", "mp4"])
    encode("frame-av1.mkv", "30", ["-c:v", "libaom-av1", "-cpu-used", "8", "-threads", "2",
                                     "-g", "24", "-crf", "15", "-b:v", "0"])
    encode("frame-mpeg4.mov", "24", ["-c:v", "mpeg4", "-g", "16", "-bf", "2", "-q:v", "3"])
    encode("frame-mjpeg.avi", "25", ["-c:v", "mjpeg", "-pix_fmt", "yuvj420p", "-q:v", "3"])
    encode("frame-wmv.wmv", "25", ["-c:v", "wmv2", "-g", "12", "-q:v", "3"])
    encode("frame-dvd.mpg", "25", ["-c:v", "mpeg2video", "-bf", "2", "-g", "12", "-q:v", "3"])
    encode("frame-ts.ts", "25", [*h264, "-f", "mpegts"])
    numbered_clip()


if __name__ == "__main__":
    main()
