"""Deterministic, original camera test charts. No external photos or metadata."""
import io
import struct
from pathlib import Path
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parents[1] / "artifacts/checks/raw"


def chart(width, height):
    # Known corners, a neutral ramp, and increasingly fine resolution bars.
    canvas = Image.new("RGB", (width, height), "#15191e")
    draw = ImageDraw.Draw(canvas)
    pitch = width // 12
    margin = pitch // 8
    for row, shades in enumerate((
        ("e14845", "e38141", "ecc058", "87b95d", "42b395", "30aa68"),
        ("764d43", "d7a17d", "e7c9a9", "a690b7", "884b87", "d4457d"),
        ("434abb", "347fc2", "39b6cc", "68a293", "446975", "38304d"),
    )):
        for i, shade in enumerate(shades):
            x = i * pitch * 2
            y = row * pitch * 2
            draw.rounded_rectangle((x + margin, y + margin, x + 2*pitch - margin, y + 2*pitch - margin),
                                   radius=margin // 2, fill="#" + shade)
    for i in range(12):
        value = 20 + 20*i
        draw.rectangle((i*pitch+margin, pitch*6+margin, (i+1)*pitch-margin, pitch*7-margin),
                       fill=(value, value, value))
    for group, spacing in enumerate((32, 16, 10, 6, 4, 2)):
        for x in range(2*pitch*group + margin, 2*pitch*(group+1) - margin, 2*spacing):
            draw.rectangle((x, pitch*7 + margin, x+spacing-1, height-margin), fill="#dfdfdf")
    return canvas


def pack(code, *values):
    return struct.pack("<" + str(len(values)) + code, *values)


def dng(width, height, preview=True, orientation=1):
    image = chart(width, height)
    # Linear 14-bit signal carried in a 16-bit RGGB plane.
    lut = []
    for i in range(256):
        x = i / 255
        linear = x/12.92 if x < 0.04045 else ((x+0.055)/1.055)**2.4
        lut.append(pack("H", round(64 + linear * (16383-64))))
    rgb = image.tobytes()
    raw = bytearray()
    for y in range(height):
        row = rgb[y*width*3:(y+1)*width*3]
        base = y & 1
        raw.extend(b"".join(lut[row[x*3+base+(x & 1)]] for x in range(width)))
    jpg = io.BytesIO()
    if preview:
        image.resize((width//2, height//2), Image.Resampling.LANCZOS).save(
            jpg, "JPEG", quality=93, subsampling=0)
    result = bytearray(b"II*\x00\x08\x00\x00\x00")

    def scalar(tag, n, kind=4):
        return tag, kind, 1, pack("H" if kind == 3 else "I", n)

    def label(tag, name):
        return tag, 2, len(name)+1, name.encode("ascii")+b"\0"

    def store(data):
        if len(result) % 2:
            result.append(0)
        at = len(result)
        result.extend(data)
        return at

    def ifd(tags):
        at = store(pack("H", len(tags)) + bytes(len(tags)*12+4))
        fields = {}
        for i, (tag, kind, count, value) in enumerate(sorted(tags)):
            if len(value) > 4:
                value = pack("I", store(value))
            fields[tag] = at + 10 + i*12
            struct.pack_into("<HHI4s", result, at+2+i*12, tag, kind, count, value)
        return at, fields

    def pointer(fields, tag, address):
        struct.pack_into("<I", result, fields[tag], address)

    matrix = [32405, -15371, -4985, -9693, 18760, 415, 556, -2040, 10572]
    common = [label(271, "MoaView"), label(272, "Color chart"), scalar(274, orientation, 3),
              (50706, 1, 4, bytes([1, 4, 0, 0])), (50707, 1, 4, bytes([1, 1, 0, 0])),
              label(50708, "MoaView Color chart"), (50721, 10, 9, b"".join(pack("i", x, 10000) for x in matrix)),
              (50728, 5, 3, pack("I", 1, 1, 1, 1, 1, 1)), scalar(50778, 21, 3)]
    sensor = [scalar(254, 0), scalar(256, width), scalar(257, height), scalar(258, 16, 3),
              scalar(259, 1, 3), scalar(262, 32803, 3), scalar(273, 0), scalar(277, 1, 3),
              scalar(278, height), scalar(279, len(raw)), scalar(284, 1, 3),
              (33421, 3, 2, pack("H", 2, 2)), (33422, 1, 4, b"\0\1\1\2"),
              scalar(50714, 64, 3), scalar(50717, 16383)]
    if preview:
        _, primary = ifd(common + [scalar(254, 1), scalar(256, width//2), scalar(257, height//2),
            (258, 3, 3, pack("H", 8, 8, 8)), scalar(259, 7, 3), scalar(262, 6, 3),
            scalar(273, 0), scalar(277, 3, 3), scalar(278, height//2), scalar(279, len(jpg.getvalue())),
            scalar(284, 1, 3), scalar(330, 0)])
        location, main = ifd(sensor)
        pointer(primary, 330, location)
        pointer(primary, 273, store(jpg.getvalue()))
    else:
        _, main = ifd(common + sensor)
    pointer(main, 273, store(raw))
    return bytes(result), jpg.getvalue()


def main():
    OUT.mkdir(exist_ok=True, parents=True)
    landscape, jpeg = dng(3072, 2048)
    portrait, _ = dng(768, 512, preview=False, orientation=6)
    rotated, _ = dng(1536, 1024, orientation=6)
    (OUT / "chart.dng").write_bytes(landscape)
    (OUT / "portrait.dng").write_bytes(portrait)
    (OUT / "rotated.dng").write_bytes(rotated)
    (OUT / "only-preview.nef").write_bytes(b"MOA_TEST_PREVIEW_ONLY\0" + jpeg + bytes(16))
    (OUT / "damaged.cr3").write_bytes(b"\0\0\0\x18ftypcrx \0\0\0\0crx isom")
    with ZipFile(OUT / "package.eip", "w") as package:
        package.writestr(ZipInfo("Settings/ignored.cos"), b"<Recipe />", compress_type=ZIP_DEFLATED)
        package.writestr(ZipInfo("Original/Chart.dng"), landscape, compress_type=ZIP_DEFLATED)
    with ZipFile(OUT / "photos.zip", "w") as archive:
        for name, photo in [("01.dng", landscape), ("02.dng", portrait)]:
            archive.writestr(ZipInfo(name), photo, compress_type=ZIP_DEFLATED)
    print("Generated DNG charts, orientation, preview-only, malformed input and RAW archives.")


if __name__ == "__main__":
    main()
