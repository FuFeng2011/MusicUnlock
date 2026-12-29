# -*- coding: utf-8 -*-
"""构建正式版：打包时标为 1.0.0，源码保持测试版号不变。"""
import os, shutil, subprocess, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CORE = os.path.join(ROOT, "core.py")
BETA = '__version__ = "0.2.0-Beta 01"'
RELEASE = "1.0.0"
README_BETA = "当前版本：0.2.0-Beta 01（测试版）。"
README_RELEASE = "当前版本：1.0.0（正式版）。"

def main():
    with open(CORE, "r", encoding="utf-8") as f:
        orig = f.read()
    if BETA not in orig:
        raise SystemExit("unexpected core.py version")
    try:
        with open(CORE, "w", encoding="utf-8", newline="") as f:
            f.write(orig.replace(BETA, '__version__ = "%s"' % RELEASE, 1))
        cmd = [
            os.path.join(ROOT, "build", "venv", "Scripts", "pyinstaller.exe"),
            os.path.join(ROOT, "build", "MusicUnlock.spec"),
            "--noconfirm",
            "--distpath", os.path.join(ROOT, "dist"),
            "--workpath", os.path.join(ROOT, "build", "work"),
        ]
        if subprocess.call(cmd) != 0:
            raise SystemExit("pyinstaller failed")
    finally:
        with open(CORE, "w", encoding="utf-8", newline="") as f:
            f.write(orig)

    exe = os.path.join(ROOT, "dist", "MusicUnlock.exe")
    shutil.copy2(exe, os.path.join(ROOT, "MusicUnlock.exe"))
    with open(os.path.join(ROOT, "README.md"), "r", encoding="utf-8") as f:
        readme = f.read().replace(README_BETA, README_RELEASE, 1)
    zpath = os.path.join(ROOT, "MusicUnlock-v%s.zip" % RELEASE)
    files = ["LICENSE", "THIRD-PARTY-NOTICES.md"]
    with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED) as z:
        for name in files:
            with open(os.path.join(ROOT, name), "rb") as f:
                z.writestr(name, f.read())
        with open(exe, "rb") as f:
            z.writestr("MusicUnlock.exe", f.read())
        z.writestr("README.md", readme.encode("utf-8"))
    old = os.path.join(ROOT, "MusicUnlock-v0.2.0.zip")
    if os.path.exists(old):
        os.remove(old)
    print("release=%s zip=%s" % (RELEASE, zpath))

if __name__ == "__main__":
    main()
