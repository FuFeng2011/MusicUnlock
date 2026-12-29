# -*- coding: utf-8 -*-
# SPDX-License-Identifier: AGPL-3.0-or-later
"""音乐解锁桌面版：系统 WebView2 窗口 + 本机 HTTP 服务，双击即用。
加 --browser 参数则改用系统浏览器打开（开发调试用）。"""
import http.server
import json
import os
import subprocess
import sys
import threading
import urllib.parse

ROOT = os.path.dirname(os.path.abspath(__file__))
if getattr(sys, "frozen", False):  # PyInstaller onefile 运行时资源目录
    ROOT = sys._MEIPASS
sys.path.insert(0, ROOT)
import core

CONFIG_DIR = os.path.join(os.environ.get("APPDATA") or os.path.expanduser("~"), "MusicUnlock")
CONFIG = os.path.join(CONFIG_DIR, "config.json")


def _default_out():
    return os.path.join(os.path.expanduser("~"), "Music", "音乐解锁")


def _load_out():
    try:
        with open(CONFIG, "r", encoding="utf-8") as f:
            d = json.load(f).get("out_dir")
        if isinstance(d, str) and os.path.isabs(d):
            return d
    except Exception:
        pass
    return _default_out()


def _save_out(d):
    os.makedirs(CONFIG_DIR, exist_ok=True)
    with open(CONFIG, "w", encoding="utf-8") as f:
        json.dump({"out_dir": d}, f, ensure_ascii=False)


out_dir = _load_out()
try:
    os.makedirs(out_dir, exist_ok=True)
except OSError:
    out_dir = _default_out()
    os.makedirs(out_dir, exist_ok=True)

state = {"total": 0, "done": 0, "ok": 0, "fail": 0}
lock = threading.Lock()


class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def _check_origin(self):
        origin = self.headers.get("Origin")
        if origin is None or origin == "http://127.0.0.1:%d" % self.server.server_address[1]:
            return True
        self._send(403, json.dumps({"status": "error", "error": "请求来源不受信任"}, ensure_ascii=False))
        return False

    def _send(self, code, body, ctype="application/json; charset=utf-8"):
        if isinstance(body, str):
            body = body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def _body(self):
        return self.rfile.read(int(self.headers.get("Content-Length") or 0))

    def do_GET(self):
        if not self._check_origin():
            return
        p = urllib.parse.urlparse(self.path)
        if p.path in ("/", "/index.html"):
            with open(os.path.join(ROOT, "web", "index.html"), "rb") as f:
                self._send(200, f.read(), "text/html; charset=utf-8")
            return
        if p.path == "/api/status":
            with lock:
                self._send(200, json.dumps(dict(state, out_dir=out_dir, version=core.__version__), ensure_ascii=False))
            return
        if p.path == "/api/agent-setup":
            with open(os.path.join(ROOT, "web", "AGENT-SETUP.txt"), "rb") as f:
                self._send(200, f.read(), "text/plain; charset=utf-8")
            return
        if p.path == "/api/open":
            subprocess.Popen(["explorer", out_dir])
            self._send(200, "{}")
            return
        self._send(404, "{}")

    def do_PUT(self):
        if not self._check_origin():
            return
        p = urllib.parse.urlparse(self.path)
        if p.path != "/api/convert":
            self._send(404, "{}")
            return
        name = (urllib.parse.parse_qs(p.query).get("name") or ["unknown.bin"])[0]
        data = self._body()
        with lock:
            state["total"] += 1
        try:
            r = core.convert_bytes(data, name, out_dir)
            with lock:
                item = {"name": name, "status": "ok", **r}
                state["done"] += 1
                state["ok"] += 1
        except Exception as e:
            with lock:
                item = {"name": name, "status": "error", "error": str(e)}
                state["done"] += 1
                state["fail"] += 1
        self._send(200, json.dumps(item, ensure_ascii=False))

    def do_POST(self):
        if not self._check_origin():
            return
        global out_dir
        p = urllib.parse.urlparse(self.path)
        if p.path == "/api/clear":
            with lock:
                state.update(total=0, done=0, ok=0, fail=0)
            self._send(200, "{}")
            return
        if p.path == "/api/config":
            try:
                raw = str(json.loads(self._body() or b"{}").get("out_dir") or "").strip()
                d = os.path.expanduser(raw)
                if not raw or not os.path.isabs(d) or os.path.isfile(d):
                    raise ValueError
                d = os.path.abspath(d)
                os.makedirs(d, exist_ok=True)
                _save_out(d)
                out_dir = d
                self._send(200, json.dumps({"out_dir": d}, ensure_ascii=False))
            except Exception:
                self._send(400, json.dumps({"status": "error", "error": "无法保存到这个文件夹，请换一个试试"}, ensure_ascii=False))
            return
        self._send(404, "{}")


class Api:
    """暴露给网页的接口：只有「选择文件夹」这一件事。"""

    def __init__(self):
        self.window = None

    def pick_folder(self):
        import webview
        if not self.window:
            return None
        r = self.window.create_file_dialog(webview.FOLDER_DIALOG, directory=out_dir)
        return r[0] if r else None


def main():
    # 随机空闲端口，避免与残留服务或多开实例冲突
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    url = "http://127.0.0.1:%d" % server.server_address[1]
    if "--browser" in sys.argv:
        import webbrowser
        print("音乐解锁已启动: " + url + "  (保存到: " + out_dir + ")")
        threading.Timer(0.8, lambda: webbrowser.open(url)).start()
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass
        return
    import webview
    threading.Thread(target=server.serve_forever, daemon=True).start()
    api = Api()
    api.window = webview.create_window(
        "音乐解锁 " + core.__version__, url, js_api=api,
        width=960, height=780, min_size=(720, 620), background_color="#F3F3F3")
    webview.start()


if __name__ == "__main__":
    main()
