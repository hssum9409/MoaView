"""Generate our tiny, deterministic codec probes and optional local stress inputs."""
from pathlib import Path
import argparse
import hashlib
import struct
import subprocess
import zlib

root = Path(__file__).resolve().parents[1] / 'artifacts' / 'samples'
mixed = root / '한글 테스트'
mixed.mkdir(parents=True, exist_ok=True)

def ffmpeg(path, *args):
    cmd = ['ffmpeg', '-hide_banner', '-loglevel', 'error', '-nostdin', '-y', *args, str(path)]
    subprocess.run(cmd, check=True)

def chunk(kind, data):
    return struct.pack('>I', len(data)) + kind + data + struct.pack('>I', zlib.crc32(kind + data))

def png(w, h, rgba):
    head = struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)
    data = b''.join(b'\0' + b''.join(bytes(rgba(x, y)) for x in range(w)) for y in range(h))
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', head) + chunk(b'IDAT', zlib.compress(data)) + chunk(b'IEND', b'')

def make_apng(path):
    def control(seq, width, x, dispose, blend):
        return chunk(b'fcTL', struct.pack('>IIIIIHHBB',seq, width, 2, x, 0, 1, 5, dispose, blend))
    def data(width, color):
        return zlib.compress((b'\0' + bytes(color) * width) * 2)
    header = png(4, 2, lambda *_: (0,0,0,0))[:33]
    frames = control(0,4,0,0,0) + chunk(b'IDAT',data(4,[255,0,0,255]))
    frames += control(1,2,0,2,1) + chunk(b'fdAT',struct.pack('>I',2) + data(2,[0,0,255,128]))
    frames += control(3,2,2,0,0) + chunk(b'fdAT',struct.pack('>I',4) + data(2,[0,255,0,255]))
    path.write_bytes(header + chunk(b'acTL', struct.pack('>II',3,2)) + frames + chunk(b'IEND',b''))
    poster = chunk(b'IDAT',data(4,[255,255,255,255]))
    frames = control(0,2,0,1,0) + chunk(b'fdAT',struct.pack('>I',1) + data(2,[255,0,0,255]))
    frames += control(2,2,2,0,0) + chunk(b'fdAT',struct.pack('>I',3) + data(2,[0,255,0,255]))
    (root/'poster.apng').write_bytes(header + chunk(b'acTL',struct.pack('>II',2,1)) + poster + frames + chunk(b'IEND',b''))

def multi_page():
    # Two uncompressed grayscale TIFF pages with different aspect ratios.
    def page(offset, w, h, shade, last):
        pixels = offset + 2 + 9 * 12 + 4
        entries = [(256,4,w),(257,4,h),(258,3,8),(259,3,1),(262,3,1),
                   (273,4,pixels),(277,3,1),(278,4,h),(279,4,w*h)]
        directory = b''.join(struct.pack('<HHII', key, kind, 1, val) for key,kind,val in entries)
        return struct.pack('<H',len(entries)) + directory + struct.pack('<I',0 if last else pixels+w*h) + bytes([shade])*w*h
    first = page(8,8,4,32,False)
    (root/'pages.tiff').write_bytes(b'II*\0\x08\0\0\0'+first+page(8+len(first),4,8,224,True))
    detail = page(8,2000,1000,120,False)
    (root/'detail.tiff').write_bytes(b'II*\0\x08\0\0\0'+detail+page(8+len(detail),4,8,192,True))
    # Embed three PNGs deliberately out of size order.
    directory, payload = struct.pack('<HHH',0,1,3), b''
    for edge in (16,64,32):
        item = png(edge,edge,lambda *_:(edge,0,0,255))
        directory += struct.pack('<BBBBHHII',edge,edge,0,0,1,32,len(item),6+3*16+len(payload))
        payload += item
    (root/'sizes.ico').write_bytes(directory+payload)

def orient_avif():
    # FFmpeg writes a single-item AVIF. Add an essential irot property (90° CCW)
    # and adjust its item offset without changing the compressed AV1 bitstream.
    data = bytearray((root/'depth10.avif').read_bytes())
    def bump(pos, delta):
        size, = struct.unpack_from('>I',data,pos)
        struct.pack_into('>I',data,pos,size+delta)
    ipma, mdat = data.index(b'ipma'), data.index(b'mdat')
    count = data[ipma+14]
    assert ipma+15+count == mdat-4 and data[data.index(b'iloc')+8]==0x44
    for kind, delta in [(b'meta',10),(b'iprp',10),(b'ipco',9),(b'ipma',1)]:
        bump(data.index(kind)-4,delta)
    bump(data.index(b'iloc')+18,10)
    data[ipma+14] += 1
    data[mdat-4:mdat-4] = bytes([0x80 | (count+1)])
    data[ipma-4:ipma-4] = struct.pack('>I4sB',9,b'irot',1)
    (root/'rotated.avif').write_bytes(data)

def static():
    original = root/'corners.png'
    original.write_bytes(png(96, 64, lambda x,y: [(250,5,2,255),(0,251,3,255),(3,4,252,255),(33,88,200,96)][2*(y>=32)+(x>=48)]))
    for output, enc in [('reference.jpg',['-q:v','1']),('lossless.webp',['-c:v','libwebp','-lossless','1']),
                        ('lossy.webp',['-c:v','libwebp','-quality','90']),
                        ('depth10.avif',['-pix_fmt','yuv444p10le','-c:v','libaom-av1','-still-picture','1','-cpu-used','8','-crf','8']),
                        ('still.tif',[]),('image.bmp',[])]:
        ffmpeg(root/output,'-i',original,'-frames:v','1',*enc)
    ffmpeg(root/'alpha.avif','-i',original,'-filter_complex',
           '[0:v]split=2[a][b];[a]format=yuv444p[base];[b]alphaextract,setparams=colorspace=bt709[alpha]',
           '-map','[base]','-map','[alpha]','-c:v','libaom-av1','-colorspace','bt709',
           '-cpu-used','8','-crf','0','-still-picture','1')
    orient_avif()
    multi_page()
    for orientation in range(1,9):
        jpeg = (root/'reference.jpg').read_bytes()
        exif = b'Exif\0\0II*\0\x08\0\0\0\x01\0\x12\x01\x03\0\x01\0\0\0' + bytes([orientation])+b'\0'*7
        (root/f'ori{orientation}.jpg').write_bytes(jpeg[:2]+b'\xff\xe1'+struct.pack('>H',len(exif)+2)+exif+jpeg[2:])
    (root/'broken.avif').write_bytes((root/'depth10.avif').read_bytes()[:60])
    (root/'이름이 달라요.jpg').write_bytes((root/'lossless.webp').read_bytes())
    (root/'invalid.png').write_bytes(b'not a raster')
    (root/'cap.png').write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',65535,65535,8,6,0,0,0)))
    make_apng(root/'blend.apng')
    for name, codec in [('loop.gif',[]),('loop.webp',['-c:v','libwebp_anim','-lossless','1','-loop','0']),
                        ('loop.avif',['-pix_fmt','yuv420p','-c:v','libaom-av1','-cpu-used','8'])]:
        ffmpeg(root/name,'-f','lavfi','-i','testsrc2=size=128x96:rate=5:duration=1','-frames:v','5',*codec)
    for idx, ext, src, codec in [(1,'jpg','testsrc2',['-q:v','2']),(2,'webp','smptebars',['-c:v','libwebp','-lossless','1']),
                                 (3,'avif','gradients=seed=465:c0=0x5DD6AB:c1=0x403A83:x0=0:y0=0:x1=960:y1=540',
                                  ['-pix_fmt','yuv420p','-c:v','libaom-av1','-cpu-used','8','-still-picture','1']),
                                 (5,'png','rgbtestsrc',[])]:
        spec = src + (':' if '=' in src else '=') + 'size=960x540'
        ffmpeg(mixed/f'{idx:02}.{ext}','-f','lavfi','-i',spec,'-frames:v','1',*codec)

def videos():
    for path in (mixed/'04.mp4',root/'sample.webm',root/'sample.mkv'):
        v = ['-c:v','libvpx-vp9','-deadline','realtime','-cpu-used','8','-c:a','libopus'] if path.suffix=='.webm' else ['-c:v','libx264','-preset','veryfast','-c:a','aac']
        ffmpeg(path,'-f','lavfi','-i','testsrc2=s=640x360:r=24:d=5','-f','lavfi','-i','sine=frequency=330:duration=5','-af','volume=0.08',*v,'-threads','3','-shortest')
    (root/'자막.srt').write_text('1\n00:00:00,000 --> 00:00:04,000\n모아뷰 자막\n', encoding='utf-8')
    ffmpeg(root/'silent.mp4','-f','lavfi','-i','testsrc2=s=360x640:r=24:d=2','-c:v','libx264','-preset','veryfast','-an')
    (root/'broken.mp4').write_bytes((mixed/'04.mp4').read_bytes()[:120])
    ffmpeg(root/'rotation.mp4','-display_rotation','90','-i',mixed/'04.mp4','-c','copy')
    ffmpeg(root/'sample.mov','-i',mixed/'04.mp4','-c','copy')
    ffmpeg(root/'motion.avi','-i',mixed/'04.mp4','-t','2','-pix_fmt','yuvj420p','-c:v','mjpeg','-c:a','pcm_s16le','-threads','2')
    ffmpeg(root/'hevc.mp4','-i',mixed/'04.mp4','-t','2','-c:v','libx265','-x265-params',
           'pools=2:frame-threads=2:log-level=error','-preset','ultrafast','-tag:v','hvc1','-c:a','copy')
    ffmpeg(root/'av1.mkv','-i',mixed/'04.mp4','-t','2','-c:v','libaom-av1','-cpu-used','8',
           '-threads','2','-row-mt','1','-c:a','libopus')

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--large', action='store_true', help='Generate the 12/48 MP images and 1080p video')
    options = parser.parse_args()
    from color_fixtures import make as color_fixtures, large as large_heic
    static()
    videos()
    color_fixtures(root)
    if options.large:
        for size in ('4000x3000','8000x6000'):
            ffmpeg(root/(size+'.jpg'),'-f','lavfi','-i','testsrc2=s='+size,'-frames:v','1','-q:v','2','-threads','1')
        large_heic(root)
        for name,codec in [('webp',['-c:v','libwebp','-quality','85']),
                           ('avif',['-c:v','libaom-av1','-cpu-used','8','-still-picture','1','-crf','30'])]:
            ffmpeg(root/('4000x3000.'+name),'-i',root/'4000x3000.jpg','-frames:v','1','-pix_fmt','yuv420p',*codec,'-threads','2')
        ffmpeg(root/'fullhd.mp4','-f','lavfi','-i','testsrc2=s=1920x1080:r=24:d=4','-f','lavfi','-i',
               'sine=frequency=230:duration=4','-af','volume=0.08','-c:v','libx264','-preset','veryfast','-c:a','aac',
               '-threads','3','-shortest')
    samples=sorted(p for p in root.rglob('*') if p.is_file() and p.name!='SHA256SUMS.txt')
    (root/'SHA256SUMS.txt').write_text(''.join(
        f'{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.relative_to(root).as_posix()}\n'
        for p in samples),encoding='utf-8')
    print('Generated',len(samples),'sample files and a SHA-256 manifest.')
