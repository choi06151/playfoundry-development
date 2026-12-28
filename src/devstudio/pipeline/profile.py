"""Performance capture in a real build. The numbers come from counters inside a running player; the report only compares them with the budget."""
from __future__ import annotations

import subprocess
import time
from pathlib import Path
from typing import Any

from ..engines import unity
from ..util import LOGS, OUTPUT, StudioError, now, read_json, write_json

LIMITS = {"frame_ms_p95": 16.6, "gc_bytes_per_frame": 1024, "draw_calls": 1000}
ADVICE = {
    "frame_ms_p95": "프레임 시간이 목표를 넘는다. Profiler에서 스크립트, 물리, 렌더링 중 큰 것부터 본다", "gc_bytes_per_frame": "매 프레임 메모리를 할당한다. 문자열 조립, LINQ, 박싱을 찾는다",
    "draw_calls": "그리기 호출이 많다. 재질 공유, 배칭, 아틀라스를 검토한다", "memory_growth_mb": "실행 중 메모리가 계속 늘었다. 풀 반환과 이벤트 해제를 확인한다",
}


def capture(p: Path, seconds: float = 10, warmup: float = 3, build: bool = True) -> dict[str, Any]:
    """Build a development player, let it measure itself, read the file."""
    folder = OUTPUT / p.name / "profile"
    if build or not any(folder.glob("*.exe")):
        unity.build(p, "windows", folder, development=True)
    exe = next(f for f in folder.glob("*.exe") if not f.name.startswith("UnityCrashHandler"))
    out = LOGS / "performance" / f"{p.name}-{time.strftime('%Y%m%d-%H%M%S')}.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    log = out.with_suffix(".log")
    t0 = time.monotonic()
    try:
        r = subprocess.run([str(exe), "-logFile", str(log), "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720", "-aigsPerf", str(out), "-aigsPerfSeconds", str(seconds), "-aigsPerfWarmup", str(warmup)], timeout=seconds + warmup + 60)
    except subprocess.TimeoutExpired:
        raise StudioError("PROFILE_TIMEOUT", "게임이 측정을 끝내지 않았다", "tool_failure", log=str(log)) from None
    if not out.exists():
        raise StudioError("NO_MEASUREMENT", f"게임이 {time.monotonic() - t0:.0f}초 만에 끝나 측정하지 못했다 (exit {r.returncode}). 창을 닫았거나 게임이 스스로 종료했다", "tool_failure", log=str(log))
    d = read_json(out)
    d.update(project=p.name, captured=now(), where="Windows 개발 빌드, 수직 동기화 끔. 개발 빌드라 출시 빌드보다 조금 느리다", note="입력 없이 둔 상태의 측정이다", file=str(out))
    write_json(out, d)
    return {**d, "report": report(d)}


def report(d: dict[str, Any], limits: dict[str, float] | None = None) -> dict[str, Any]:
    limits, rows = {**LIMITS, **(limits or {})}, []
    for k, lim in limits.items():
        if (v := d.get(k)) is not None:
            rows.append({"metric": k, "value": v, "limit": lim, "ok": v <= lim, "advice": "" if v <= lim else ADVICE.get(k, "")})
    if (g := d.get("memory_growth_mb")) is not None and g > 20:
        rows.append({"metric": "memory_growth_mb", "value": g, "limit": 20, "ok": False, "advice": ADVICE["memory_growth_mb"]})
    return {"ok": all(r["ok"] for r in rows), "metrics": rows}


def compare(before: Path, after: Path) -> dict[str, Any]:
    a, b = read_json(before), read_json(after)
    rows = [{"metric": k, "before": a[k], "after": b[k], "change_percent": round((b[k] - a[k]) / a[k] * 100, 1) if a[k] else None} for k in a if isinstance(a[k], (int, float)) and not isinstance(a[k], bool) and isinstance(b.get(k), (int, float))]
    return {"before": str(before), "after": str(after), "scene": a.get("scene"), "same_scene": a.get("scene") == b.get("scene"), "metrics": rows, "note": "한 번씩 잰 값이다. 10% 안쪽 차이는 우연일 수 있다"}
