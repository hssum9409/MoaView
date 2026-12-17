"""Owned RGB patches and independent HEIF encodes. Used only when preparing tests."""
import io
from pathlib import Path
import struct
import subprocess
import zlib
from PIL import Image, ImageCms
import pillow_heif as heif


def linear_profile():
    # Change the three sRGB parametric response curves to gamma 1.0.
    profile = bytearray(ImageCms.ImageCmsProfile(ImageCms.createProfile("sRGB")).tobytes())
    profile[84:100] = bytes(16)
    for index in range(struct.unpack_from(">I", profile, 128)[0]):
        entry = 132 + index * 12
        name, start, length = struct.unpack_from(">4sII", profile, entry)
        if name in (b"rTRC", b"gTRC", b"bTRC"):
            assert length >= 14
            profile[start:start+14] = b"curv" + bytes(4) + struct.pack(">IH", 1, 256)
            struct.pack_into(">I", profile, entry + 8, 14)
    return bytes(profile)


def make(root):
    target = root / 'color'
    target.mkdir(exist_ok=True)
    size = (192, 128)
    data = Image.new("RGB", size)
    data.paste((236, 32, 18), (0, 0, 96, 128))
    data.paste((12, 43, 232), (96, 0, 192, 128))
    def save(image, file, **opts):
        heif.from_pillow(image).save(target / file, quality=95, chroma="444", **opts)
    save(data, "principal.heic", thumbnails=[64])
    assert heif.open_heif(target / "principal.heic").info["thumbnails"] == [64]
    sequence = heif.from_pillow(Image.new("RGB", (64, 64), (0, 0, 0)))
    sequence.add_from_pillow(data)
    sequence.save(target / "collection.heic", save_all=True, primary_index=1, quality=95, chroma="444")
    collection = heif.open_heif(target / "collection.heic")
    assert len(collection) == 2 and collection.primary_index == 1
    save(data, "tiles.heif", tiling={"tile_width": 64, "tile_height": 64})
    exif = Image.Exif()
    exif[274] = 6
    save(data, "rotated.heic", exif=exif.tobytes())
    alpha = data.convert("RGBA")
    alpha.paste((20, 60, 220, 91), (96, 0, 192, 128))
    save(alpha, "alpha.heic")
    (target / "truncated.heic").write_bytes((target / "principal.heic").read_bytes()[:120])
    icc = linear_profile()
    (target / 'linear.icc').write_bytes(icc)
    gray = Image.new("RGB", size, (128, 128, 128))
    converted = ImageCms.profileToProfile(gray, ImageCms.ImageCmsProfile(io.BytesIO(icc)), ImageCms.createProfile('sRGB'))
    assert 187 <= converted.getpixel((0, 0))[0] <= 189
    gray.save(target / "linear.png", icc_profile=icc)
    gray.save(target / "linear.jpg", icc_profile=icc, quality=100)
    gray.save(target / "linear.webp", icc_profile=icc, lossless=True)
    gray.save(target / "linear.avif", icc_profile=icc, quality=100, subsampling="4:4:4")
    save(gray, "linear.heic", icc_profile=icc)
    gray.save(target / "bad-icc.webp", icc_profile=b'broken', lossless=True)
    save(gray, "plain.heic")
    save(gray, "linear-nclx.heic", save_nclx_profile=True, color_primaries=1,
         transfer_characteristics=8, matrix_coefficients=6)
    save(Image.new("RGB", size, (192, 90, 32)), "p3.heic",
         save_nclx_profile=True, color_primaries=12, transfer_characteristics=13, matrix_coefficients=6)
    pattern = b''.join(struct.pack('<HHH', v, v, v) * 48 for v in [0, 16384, 32768, 49152]) * size[1]
    for name, trc, tag in [('pq', 16, 'smpte2084'), ('hlg', 18, 'arib-std-b67')]:
        def chunk(kind, payload):
            return struct.pack('>I', len(payload)) + kind + payload + struct.pack('>I', zlib.crc32(kind + payload))
        def write_png(suffix, levels, full):
            scanline = b'\0' + b''.join(struct.pack('>HHHH', v, v, v, 65535) * 48 for v in levels)
            contents = (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', *size, 16, 6, 0, 0, 0))
                        + chunk(b'cICP', bytes([9, trc, 0, full]))
                        + chunk(b'IDAT', zlib.compress(scanline * size[1])) + chunk(b'IEND', b''))
            (target / (name + suffix + '.png')).write_bytes(contents)
        write_png('', [0, 16384, 32768, 49152], 1)
        write_png('-limited', [(16 * 256) + (219 * 64) * i for i in range(4)], 0)
        heif.from_bytes("RGB;16", size, pattern).save(target / (name+".heic"), quality=100, bit_depth=10,
            save_nclx_profile=True, color_primaries=9, transfer_characteristics=trc, matrix_coefficients=9)
        subprocess.run(['ffmpeg','-v','error','-y','-f','rawvideo','-pix_fmt','rgb48le','-s','192x128',
                        '-i','pipe:0','-frames:v','1','-vf',f'format=yuv444p10le,setparams=color_primaries=bt2020:color_trc={tag}:colorspace=bt2020nc',
                        '-pix_fmt','yuv444p10le','-c:v','libaom-av1','-cpu-used','8',
                        '-threads','2','-still-picture','1','-crf','0','-colorspace','bt2020nc','-color_primaries','bt2020',
                        '-color_trc',tag,str(target / (name+".avif"))],input=pattern,check=True)
        assert b'nclx' + struct.pack(">HHH", 9, trc, 9) in (target / (name+".avif")).read_bytes()
    assert b"grid" in (target / "tiles.heif").read_bytes()
    assert heif.open_heif(target / "rotated.heic").size == (128, 192)
    print("Generated HEIC, ICC, BT.2100 PQ and HLG fixtures.")


def large(root):
    with Image.open(root / "4000x3000.jpg") as photo:
        heif.from_pillow(photo).save(root / "4000x3000.heic", quality=86, chroma="420",
                                    enc_params={"preset": "ultrafast", "x265:pools": "3", "x265:frame-threads": "2"})


if __name__ == "__main__":
    make(Path(__file__).resolve().parents[1] / "artifacts" / "samples")
