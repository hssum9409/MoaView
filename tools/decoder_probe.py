"""Read known test pictures through a local MoaView decoder built by this project."""
from contextlib import contextmanager
import json
import mmap
from pathlib import Path
import subprocess
import threading
import uuid
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[1]
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
RELEASE = ROOT / f"artifacts/MoaView-{VERSION}-win-x64"
DOTNET_UNIX_EPOCH_TICKS = 621355968000000000


@contextmanager
def decoder(folder):
    folder = folder.resolve(strict=True)
    with subprocess.Popen(
        [folder / "MoaView.DecodeHost.exe"], cwd=folder, stdin=subprocess.PIPE,
        stdout=subprocess.PIPE, text=True, encoding="utf-8", creationflags=subprocess.CREATE_NO_WINDOW
    ) as worker:
        timeout = threading.Timer(45, worker.kill)
        timeout.start()
        try:
            yield worker
            worker.stdin.close()
            if worker.wait(10):
                raise RuntimeError("Decoder host failed to close")
        finally:
            timeout.cancel()
            if worker.poll() is None:
                worker.terminate()


def read_photo(worker, file, index=0, hdr=False, *, edge=0, limit=(1280, 854)):
    stamp = file.stat()
    exchange = uuid.uuid4().hex
    request = {
        "Path": str(file), "Index": index, "MaxEdge": edge, "Exchange": exchange, "IncludeHdr": hdr,
        "Size": stamp.st_size, "WriteTime": DOTNET_UNIX_EPOCH_TICKS + stamp.st_mtime_ns // 100,
    }
    worker.stdin.write(json.dumps(request) + "\n")
    worker.stdin.flush()
    response = json.loads(worker.stdout.readline())
    if response.get("Error"):
        raise RuntimeError(f"{file.name}: {response['Error']}")
    width, height = response["Width"], response["Height"]
    if not (0 < width <= limit[0] and 0 < height <= limit[1]) or (response["HasScRgb"] and not hdr):
        raise RuntimeError(f"Unexpected sample dimensions or HDR response for {file.name}")
    length = width * height * (12 if response["HasScRgb"] else 4)
    with mmap.mmap(-1, length, tagname="Local\\MoaView-" + exchange, access=mmap.ACCESS_READ) as section:
        pixels = section[:]
    worker.stdin.write("ok\n")
    worker.stdin.flush()
    return response, pixels
