"""Build the offline Windows x64 edition. Only the build machine needs Python."""
from __future__ import annotations

import gzip
import hashlib
import os
from pathlib import Path
import subprocess
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "portable"
BUILD = ROOT / "build" / "portable"
EXE = ROOT / "release" / "AudioCut.exe"
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
NUGET = "https://api.nuget.org/v3-flatcontainer/"
GH = "https://raw.githubusercontent.com/"


def fetch(url: str, digest: str, name: str = "") -> Path:
    path = BUILD / (name or url.rsplit("/", 1)[1])
    if not path.is_file():
        with urllib.request.urlopen(url, timeout=60) as response:
            data = response.read()
        if hashlib.sha256(data).hexdigest() != digest:
            raise ValueError(f"Unexpected download: {url}")
        path.write_bytes(data)
    if hashlib.sha256(path.read_bytes()).hexdigest() != digest:
        raise ValueError(f"Unexpected local content: {path}")
    return path


def prepare():
    audio = fetch(NUGET + "naudio/1.10.0/naudio.1.10.0.nupkg",
                  "e4a80eed41dad794695f9c114432de4667d20bdfa80825aa94d159708cf29217")
    tags = fetch(NUGET + "taglibsharp/2.3.0/taglibsharp.2.3.0.nupkg",
                 "3c3f5b55988f69e0bc84dc760feb8351fef4d5c09a322d88462e683d334dfbfc")
    sound = fetch("https://files.pythonhosted.org/packages/14/e9/6b761de83277f2f02ded7e7ea6f07828ec78e4b229b80e4ca55dd205b9dc/"
                  "soundfile-0.13.1-py2.py3-none-win_amd64.whl",
                  "1e70a05a0626524a69e9f0f4dd2ec174b4e9567f4d8b6c11d38b5c289be36ee9")
    with zipfile.ZipFile(audio) as a, zipfile.ZipFile(tags) as t, zipfile.ZipFile(sound) as s:
        (BUILD / "NAudio.dll").write_bytes(a.read("lib/net35/NAudio.dll"))
        (BUILD / "TagLibSharp.dll").write_bytes(t.read("lib/net462/TagLibSharp.dll"))
        (BUILD / "libsndfile_x64.dll").write_bytes(s.read("_soundfile_data/libsndfile_x64.dll"))
        notices = [(SRC / "NOTICE.txt").read_bytes(), s.read("_soundfile_data/COPYING")]
    for name, url, sha in [
        ("NAudio", "naudio/NAudio/v1.10.0/license.txt",
         "0027e744e6750bc02408b90c6909a7a33093477083d59a7e2660477e05307689"),
        ("libsndfile", "libsndfile/libsndfile/1.2.2/AUTHORS",
         "373fb9abaa154db5da8ab692853da32ced8977b817a713913953c63e50eb4499"),
        ("taglib-sharp", "mono/taglib-sharp/TaglibSharp-2.3.0.0/AUTHORS",
         "90da58ec1980154bd38d9991b314dc2db9a3e8526df77ccdf8b936871231db41"),
    ]:
        notices.extend([name.encode(), fetch(GH + url, sha, name + ".txt").read_bytes()])
    (BUILD / "Notices.txt").write_bytes(b"\n\n".join(notices))
    runtimes = [p for key in ("ProgramFiles(x86)", "ProgramFiles")
                for p in Path(os.environ[key]).glob(
                    "Microsoft Visual Studio/*/*/VC/Redist/MSVC/*/x64/Microsoft.VC*.CRT/vcruntime140.dll")]
    if not runtimes:
        raise RuntimeError("Install the VS C++ build tools with the x64 redistributable.")
    crt = max(runtimes, key=lambda p: tuple(map(int, p.parents[2].name.split("."))))
    (BUILD / "vcruntime140.dll").write_bytes(crt.read_bytes())


def main():
    BUILD.mkdir(parents=True, exist_ok=True)
    EXE.parent.mkdir(exist_ok=True)
    prepare()
    args = [str(CSC), "/nologo", "/target:winexe", "/platform:x64", "/optimize+",
            "/codepage:65001", "/warnaserror+", "/win32icon:assets/AudioCut.ico",
            "/win32manifest:portable/app.manifest", "/out:" + str(EXE),
            "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll",
            "/r:" + str(BUILD / "NAudio.dll"), "/r:" + str(BUILD / "TagLibSharp.dll")]
    for name in ["NAudio.dll", "TagLibSharp.dll", "libsndfile_x64.dll", "vcruntime140.dll", "Notices.txt"]:
        zipped = BUILD / (name + ".gz")
        zipped.write_bytes(gzip.compress((BUILD / name).read_bytes(), mtime=0))
        args.append(f"/resource:{zipped},{name}")
    subprocess.run(args + [str(p) for p in sorted(SRC.glob("*.cs"))], cwd=ROOT, check=True)
    size = EXE.stat().st_size
    print(f"{EXE}: {size:,} bytes")
    if size >= 10_000_000:
        raise RuntimeError("Over the 10 MB budget")


if __name__ == "__main__":
    main()
