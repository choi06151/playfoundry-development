"""Long operations as jobs in their own process: they survive a closed terminal, can be cancelled, and can be resumed from their finished steps."""
from __future__ import annotations

import os
import subprocess
import sys
from typing import Any

from .ops import OPS, store
from .util import LOGS, ROOT, StudioError


def start(name: str, data: dict[str, Any]) -> str:
    if name not in OPS:
        raise StudioError("UNKNOWN_OPERATION", f"'{name}' 작업이 없다", "not_found")
    OPS[name].model.model_validate(data)
    return store().start_job(name, data.get("project"), data)


def execute(jid: str) -> dict[str, Any]:
    """Run the job in this process and store the outcome."""
    j = store().reopen_job(jid)
    try:
        out = OPS[j["kind"]].call(j["input"], jid)
    except StudioError as e:
        store().update_job(jid, "failed", error=e.as_dict())
        raise
    except KeyboardInterrupt:
        store().update_job(jid, "cancelled")
        raise
    except Exception as e:
        store().update_job(jid, "failed", error={"code": "INTERNAL", "message": f"{type(e).__name__}: {e}"})
        raise
    store().update_job(jid, "succeeded", output=out)
    return {"job": jid, **(out if isinstance(out, dict) else {"result": out})}


def background(jid: str) -> dict[str, Any]:
    log = LOGS / "jobs" / f"{jid}.log"
    log.parent.mkdir(parents=True, exist_ok=True)
    flags = subprocess.CREATE_NEW_PROCESS_GROUP | subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0
    with open(log, "ab") as f:
        p = subprocess.Popen([sys.executable, "-m", "devstudio.cli", "job", "exec", jid], cwd=ROOT, stdin=subprocess.DEVNULL, stdout=f, stderr=f, creationflags=flags, start_new_session=os.name != "nt")
    store().db.execute("UPDATE jobs SET pid=? WHERE id=?", (p.pid, jid))
    return {"job": jid, "status": "running", "log": str(log), "next": f"devstudio job status {jid}"}


def resume(jid: str) -> str:
    j = store().job(jid)
    if j["status"] in ("running", "succeeded"):
        raise StudioError("JOB_NOT_RESUMABLE", f"작업이 {j['status']} 상태다", "conflict")
    return jid


def cancel(jid: str) -> dict[str, Any]:
    j = store().job(jid)
    if j["status"] != "running":
        raise StudioError("JOB_NOT_RUNNING", f"작업이 {j['status']} 상태다", "conflict")
    if j["pid"] == os.getpid():
        raise StudioError("JOB_NOT_CANCELLABLE", "이 프로세스 안에서 실행 중인 작업이다", "conflict")
    subprocess.run(["taskkill", "/PID", str(j["pid"]), "/T", "/F"], capture_output=True)
    store().update_job(jid, "cancelled")
    return {"job": jid, "status": "cancelled", "note": "작업 중이던 파일은 Workspace/snapshots에 있는 직전 상태로 되돌릴 수 있다. 'job resume'은 자동으로 되돌린 뒤 이어서 실행한다"}
