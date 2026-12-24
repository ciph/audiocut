"""Exercise embedded dependencies in isolation with no developer tools on PATH."""
import os
import shutil
from pathlib import Path
import subprocess
import sys
import tempfile
import wave

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from build import BUILD, ROOT, SRC, CSC, EXE


def main():
    dest = ROOT / "artifacts" / "portable"
    dest.mkdir(parents=True, exist_ok=True)
    env = dict(os.environ, PATH=os.environ["WINDIR"] + r"\System32;" + os.environ["WINDIR"])
    args = [str(CSC), "/nologo", "/target:exe", "/platform:x64", "/codepage:65001",
            "/main:AudioCut.Check", "/out:" + str(dest / "Check.exe"),
            "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll",
            "/r:" + str(BUILD / "NAudio.dll"), "/r:" + str(BUILD / "TagLibSharp.dll")]
    for name in ["NAudio.dll", "TagLibSharp.dll", "libsndfile_x64.dll", "vcruntime140.dll", "Notices.txt"]:
        args.append(f"/resource:{BUILD / name}.gz,{name}")
    args.extend(str(p) for p in SRC.glob("*.cs"))
    args.extend(str(p) for p in (SRC / "tests").glob("*.cs"))
    subprocess.run(args, cwd=ROOT, check=True)
    assert 0 < EXE.stat().st_size < 10_000_000
    with tempfile.TemporaryDirectory(dir=dest) as d:
        env.update(TEMP=d, TMP=d)
        alone = Path(d) / EXE.name
        shutil.copyfile(EXE, alone)
        subprocess.run([sys.executable, "-B", str(ROOT / "scripts" / "check_package.py"), str(alone)],
                       cwd=d, env=env, check=True, timeout=50)
        assert list(Path(d).iterdir()) == [alone]
    for rate, channels in [(44100, 2), (48000, 1)]:
        with tempfile.TemporaryDirectory(dir=dest) as d:
            env.update(TEMP=d, TMP=d)
            with wave.open(str(Path(d) / "静音 测试.wav"), "wb") as audio:
                audio.setparams((channels, 2, rate, 0, "NONE", "not compressed"))
                audio.writeframes(bytes(rate * 2 * channels * 2))
            subprocess.run([str(dest / "Check.exe")], cwd=d, env=env, check=True, timeout=45)
            assert not list(Path(d).glob("AudioCut-*")), list(Path(d).iterdir())


if __name__ == "__main__":
    main()
