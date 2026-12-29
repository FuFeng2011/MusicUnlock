# -*- coding: utf-8 -*-
# SPDX-License-Identifier: AGPL-3.0-or-later
"""音乐解锁 CLI：python cli.py convert <files...> --output-dir DIR --json
               python cli.py capabilities --json"""
import argparse
import glob
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import core

SUPPORTED = {
    "ncm": "网易云音乐 (NCM)",
    "kgm": "酷狗音乐 (KGM 新旧格式)",
    "kgma": "酷狗音乐 (KGMA 新格式)",
    "kge": "酷狗音乐 (KGE / KGM v3)",
    "vpr": "酷狗音乐 (VPR)",
    "kgg": "酷狗音乐 (KGG / KGM v5 动态密钥)",
    "kwm": "酷我音乐 (KWM)",
    "xm": "喜马拉雅 (XM 桌面版)",
    "x2m": "喜马拉雅 (X2M 映射算法)",
    "x3m": "喜马拉雅 (X3M 映射算法)",
}
for _ext in sorted(core.QQ_EXTS):
    SUPPORTED.setdefault(_ext, "QQ 音乐 (QMC v1/v2、MFLAC、MGG 等)")
SUPPORTED_EXTS = tuple("." + _ext for _ext in SUPPORTED)


def expand_files(args):
    """把通配符和目录展开成受支持的文件列表。"""
    out = []
    for a in args:
        if os.path.isdir(a):
            for f in sorted(os.listdir(a)):
                if core._normalize_name(f)[1] in SUPPORTED:
                    out.append(os.path.join(a, f))
        elif any(ch in a for ch in "*?["):
            out.extend(glob.glob(a))
        else:
            out.append(a)
    return out


def main():
    ap = argparse.ArgumentParser(prog="music-unlock")
    sub = ap.add_subparsers(dest="cmd", required=True)
    c = sub.add_parser("convert", help="解密并还原为原始 flac/mp3/ogg/m4a 等音频")
    c.add_argument("files", nargs="+")
    c.add_argument("--output-dir", default=None, help="输出目录（默认程序目录下的 output）")
    c.add_argument("--json", action="store_true")
    c.add_argument("--kugou-db", default=None, help="酷狗 KGMusicV3.db 路径（默认自动查找本机密钥库）")
    c.add_argument("--qq-db", default=None, help="QQ 音乐密钥库（含 ekey 的 SQLite，供 STag/MusicEx 使用）")
    c.add_argument("--qq-ekey", default=None, help="直接指定 QQ 音乐 ekey（供 STag/MusicEx 使用）")
    cap = sub.add_parser("capabilities", help="查看支持的格式")
    cap.add_argument("--json", action="store_true")
    a = ap.parse_args()

    if a.cmd == "capabilities":
        out = {"version": core.__version__, "input_formats": SUPPORTED, "output_formats": ["flac", "mp3", "ogg", "aac", "m4a", "m4b", "mp4", "wav", "ape", "wma", "mka", "dff"], "engine": "pure-python+aes+sqlite"}
        if a.json:
            print(json.dumps(out, ensure_ascii=False))
        else:
            for ext, label in SUPPORTED.items():
                print(".%-14s %s" % (ext, label))
        return

    outdir = a.output_dir or os.path.join(os.path.dirname(os.path.abspath(__file__)), "output")
    os.makedirs(outdir, exist_ok=True)
    files = expand_files(a.files)
    results = []
    for f in files:
        if core._normalize_name(f)[1] not in SUPPORTED:
            results.append({"file": f, "status": "error", "error": "不支持的文件类型"})
            continue
        try:
            with open(f, "rb") as src:
                data = src.read()
            r = core.convert_bytes(data, f, outdir, kugou_db=a.kugou_db, qq_db=a.qq_db, qq_ekey=a.qq_ekey)
            results.append({"file": f, "status": "ok", **r})
        except Exception as e:
            results.append({"file": f, "status": "error", "error": str(e)})
    if a.json:
        print(json.dumps({"outputs": results}, ensure_ascii=False))
    else:
        for r in results:
            if r["status"] == "ok":
                print("OK   %s -> %s" % (os.path.basename(r["file"]), r["out"]))
            else:
                print("FAIL %s : %s" % (os.path.basename(r["file"]), r.get("error")))
    sys.exit(0 if all(r["status"] == "ok" for r in results) else 1)


if __name__ == "__main__":
    main()
