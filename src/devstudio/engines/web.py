"""Runs a WebGL build in a real, invisible browser and reports what happened: start, console errors, screenshot, frame rate, saved data after a reload."""
from __future__ import annotations

import asyncio
import base64
import functools
import http.server
import json
import os
import shutil
import subprocess
import tempfile
import threading
import time
import urllib.request
from pathlib import Path
from typing import Any

from ..util import StudioError


def browser() -> str | None:
    for p in (os.environ.get("DEVSTUDIO_BROWSER"), r"C:\Program Files\Google\Chrome\Application\chrome.exe", r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", shutil.which("chromium"), shutil.which("google-chrome")):
        if p and Path(p).exists():
            return p
    return None


class _Handler(http.server.SimpleHTTPRequestHandler):
    extensions_map = {**http.server.SimpleHTTPRequestHandler.extensions_map, ".wasm": "application/wasm", ".js": "text/javascript", ".data": "application/octet-stream"}

    def end_headers(self) -> None:                       # a build that is compressed without the fallback needs the encoding header
        for ext, enc in ((".br", "br"), (".gz", "gzip")):
            if self.path.split("?")[0].endswith(ext):
                self.send_header("Content-Encoding", enc)
        super().end_headers()

    def log_message(self, *a: Any) -> None:
        pass


def play_web(folder: Path, seconds: float = 12, screenshot: Path | None = None, reload: bool = True, clicks: list[tuple[int, int]] | None = None) -> dict[str, Any]:
    exe = browser()
    if not exe:
        raise StudioError("BROWSER_MISSING", "Chrome이나 Edge를 찾지 못했다", "unavailable")
    if not (folder / "index.html").exists():
        raise StudioError("NOT_A_WEB_BUILD", f"{folder}에 index.html이 없다", "not_found")
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(_Handler, directory=str(folder)))
    threading.Thread(target=server.serve_forever, daemon=True).start()
    profile = tempfile.mkdtemp(prefix="devstudio-web-")
    p = subprocess.Popen([exe, "--headless=new", "--remote-debugging-port=0", f"--user-data-dir={profile}", "--no-first-run", "--mute-audio", "--window-size=1280,760", "--enable-unsafe-swiftshader", "about:blank"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        port_file, t0 = Path(profile) / "DevToolsActivePort", time.monotonic()
        while not (port_file.exists() and port_file.read_text().strip()):
            if time.monotonic() - t0 > 20:
                raise StudioError("BROWSER_FAILED", "브라우저가 시작되지 않았다", "tool_failure")
            time.sleep(0.1)
        port = port_file.read_text().split()[0]
        page = next(t for t in json.load(urllib.request.urlopen(f"http://127.0.0.1:{port}/json")) if t["type"] == "page")
        return asyncio.run(_session(page["webSocketDebuggerUrl"], f"http://127.0.0.1:{server.server_port}/index.html", seconds, screenshot, reload, clicks or []))
    finally:
        subprocess.run(["taskkill", "/PID", str(p.pid), "/T", "/F"], capture_output=True) if os.name == "nt" else p.kill()
        server.shutdown()
        time.sleep(0.3)
        shutil.rmtree(profile, ignore_errors=True)


_FRAMES = "new Promise(r=>{let n=0,t=performance.now(),d=[],l=t;const f=x=>{n++;d.push(x-l);l=x;x-t<3000?requestAnimationFrame(f):(d.sort((a,b)=>a-b),r({fps:n/((x-t)/1000),p95_ms:d[Math.floor(d.length*.95)]}))};requestAnimationFrame(f)})"
_SAVES = """(async()=>{const out=[];for(const d of await indexedDB.databases()){if(d.name!='/idbfs')continue;const db=await new Promise(r=>{const q=indexedDB.open(d.name);q.onsuccess=()=>r(q.result)});
if(!db.objectStoreNames.contains('FILE_DATA')){db.close();continue}const st=db.transaction('FILE_DATA').objectStore('FILE_DATA');const keys=await new Promise(r=>{const q=st.getAllKeys();q.onsuccess=()=>r(q.result)});for(const k of keys){const v=await new Promise(r=>{const q=st.get(k);q.onsuccess=()=>r(q.result)});if(v&&v.contents)out.push({file:k.split('/').slice(3).join('/'),bytes:v.contents.length})}db.close()}return out})()"""


async def _session(ws_url: str, url: str, seconds: float, screenshot: Path | None, reload: bool, clicks: list[tuple[int, int]]) -> dict[str, Any]:
    import websockets
    errors: list[str] = []
    warnings: list[str] = []
    waiting: dict[int, asyncio.Future] = {}
    async with websockets.connect(ws_url, max_size=None) as ws:
        n = 0

        async def reader() -> None:
            async for raw in ws:
                m = json.loads(raw)
                if "id" in m and (f := waiting.pop(m["id"], None)):
                    f.set_result(m)
                elif m.get("method") == "Runtime.exceptionThrown":
                    errors.append(str(m["params"]["exceptionDetails"].get("exception", {}).get("description") or m["params"]["exceptionDetails"].get("text"))[:500])
                elif m.get("method") == "Runtime.consoleAPICalled" and m["params"]["type"] in ("error", "warning"):
                    (errors if m["params"]["type"] == "error" else warnings).append(" ".join(str(a.get("value", a.get("description", ""))) for a in m["params"]["args"])[:500])
        task = asyncio.create_task(reader())

        async def send(method: str, **params: Any) -> dict[str, Any]:
            nonlocal n
            n += 1
            waiting[n] = f = asyncio.get_running_loop().create_future()
            await ws.send(json.dumps({"id": n, "method": method, "params": params}))
            return (await asyncio.wait_for(f, 60)).get("result", {})

        async def js(code: str) -> Any:
            return (await send("Runtime.evaluate", expression=code, awaitPromise=True, returnByValue=True)).get("result", {}).get("value")

        async def started(limit: float = 60) -> float | None:
            """Unity's page hides the loading bar when the first frame is ready."""
            t = time.monotonic()
            while time.monotonic() - t < limit:
                if await js("(()=>{const b=document.querySelector('#unity-loading-bar');const c=document.querySelector('canvas');return !!c&&(!b||getComputedStyle(b).display==='none')&&document.readyState==='complete'})()"):
                    return round(time.monotonic() - t, 1)
                await asyncio.sleep(0.25)
            return None
        await send("Runtime.enable")
        await send("Page.enable")
        await send("Page.navigate", url=url)
        load = await started()
        out: dict[str, Any] = {"started": load is not None, "load_seconds": load}
        if load is not None:
            for x, y in clicks:                             # a mouse press and release, as a player would
                for kind in ("mouseMoved", "mousePressed", "mouseReleased"):
                    await send("Input.dispatchMouseEvent", type=kind, x=x, y=y, button="left", buttons=1 if kind == "mousePressed" else 0, clickCount=1)
                    await asyncio.sleep(0.1)
            await asyncio.sleep(max(0, seconds - 3))
            out["frames"] = await js(_FRAMES)
            out["frames_note"] = "보이지 않는 브라우저의 소프트웨어 렌더링일 수 있어 실제 기기 성능이 아니다"
            out["gpu"] = await js("(()=>{const g=document.createElement('canvas').getContext('webgl2');const e=g&&g.getExtension('WEBGL_debug_renderer_info');return g?g.getParameter(e?e.UNMASKED_RENDERER_WEBGL:g.RENDERER):null})()")
            out["saved_files"] = await js(_SAVES)
            if screenshot:
                shot = await send("Page.captureScreenshot", format="png")
                screenshot.parent.mkdir(parents=True, exist_ok=True)
                screenshot.write_bytes(base64.b64decode(shot["data"]))
                out["screenshot"] = str(screenshot)
            if reload:
                await send("Page.reload")
                await asyncio.sleep(1)
                out["reloaded"] = await started() is not None
                await asyncio.sleep(2)
                out["saved_files_after_reload"] = await js(_SAVES)
                if screenshot:
                    shot = await send("Page.captureScreenshot", format="png")
                    screenshot.with_stem(screenshot.stem + "-reload").write_bytes(base64.b64decode(shot["data"]))
        task.cancel()
    out.update(ok=out["started"] and not errors, errors=errors[:20], warnings=warnings[:10])
    return out
