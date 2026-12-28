"""Local state: jobs, resumable steps, agent calls, test and build history. Plain SQLite; other studios never read it directly."""
from __future__ import annotations

import json
import os
import sqlite3
import threading
import uuid
from pathlib import Path
from typing import Any

from .util import WORKSPACE, StudioError, now, redact

SCHEMA = """
CREATE TABLE IF NOT EXISTS jobs(id TEXT PRIMARY KEY, kind TEXT, project TEXT, status TEXT, input TEXT, output TEXT, error TEXT, progress TEXT, pid INTEGER, created TEXT, updated TEXT);
CREATE TABLE IF NOT EXISTS steps(job_id TEXT, name TEXT, digest TEXT, output TEXT, created TEXT, PRIMARY KEY(job_id, name));
CREATE TABLE IF NOT EXISTS agent_calls(id INTEGER PRIMARY KEY, job_id TEXT, role TEXT, provider TEXT, model TEXT, ok INTEGER, cost_usd REAL, input_tokens INTEGER, output_tokens INTEGER, seconds REAL, error TEXT, created TEXT);
CREATE TABLE IF NOT EXISTS records(id INTEGER PRIMARY KEY, project TEXT, kind TEXT, ok INTEGER, data TEXT, created TEXT);
CREATE INDEX IF NOT EXISTS records_by_project ON records(project, kind, id);
"""


class Store:
    def __init__(self, path: Path | None = None):
        self.path = path or WORKSPACE / "devstudio.db"
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self._local = threading.local()
        self.db.executescript(SCHEMA)

    @property
    def db(self) -> sqlite3.Connection:
        c = getattr(self._local, "c", None)
        if c is None:
            c = self._local.c = sqlite3.connect(self.path, timeout=30, isolation_level=None)
            c.row_factory = sqlite3.Row
            c.execute("PRAGMA journal_mode=WAL")
        return c

    # jobs
    def start_job(self, kind: str, project: str | None, data: dict) -> str:
        jid = f"{kind}-{uuid.uuid4().hex[:10]}"
        self.db.execute("INSERT INTO jobs VALUES(?,?,?,?,?,?,?,?,?,?,?)", (jid, kind, project, "running", json.dumps(data, ensure_ascii=False, default=str), None, None, "", os.getpid(), now(), now()))
        return jid

    def update_job(self, jid: str, status: str | None = None, output: Any = None, error: Any = None, progress: str | None = None) -> None:
        for col, v in (("status", status), ("output", None if output is None else json.dumps(output, ensure_ascii=False, default=str)),
                       ("error", None if error is None else redact(json.dumps(error, ensure_ascii=False, default=str))), ("progress", progress)):
            if v is not None:
                self.db.execute(f"UPDATE jobs SET {col}=?, updated=? WHERE id=?", (v, now(), jid))

    def reopen_job(self, jid: str) -> dict:
        j = self.job(jid)
        self.db.execute("UPDATE jobs SET status='running', error=NULL, pid=?, updated=? WHERE id=?", (os.getpid(), now(), jid))
        return j

    def job(self, jid: str) -> dict:
        r = self.db.execute("SELECT * FROM jobs WHERE id=?", (jid,)).fetchone()
        if not r:
            raise StudioError("JOB_NOT_FOUND", f"작업 '{jid}'가 없다", "not_found")
        d = self._row(r)
        if d["status"] == "running" and not _alive(d["pid"]):
            d["status"] = "interrupted"            # the process died; `job resume` continues from the finished steps
        return d

    def jobs(self, project: str | None = None, limit: int = 50) -> list[dict]:
        q = "SELECT id FROM jobs" + (" WHERE project=?" if project else "") + " ORDER BY rowid DESC LIMIT ?"
        return [self.job(r["id"]) for r in self.db.execute(q, (project, limit) if project else (limit,))]

    @staticmethod
    def _row(r: sqlite3.Row) -> dict:
        d = dict(r)
        for k in ("input", "output", "error", "data"):
            if d.get(k):
                d[k] = json.loads(d[k])
        return d

    # resumable steps
    def step(self, jid: str, name: str, dg: str) -> Any | None:
        r = self.db.execute("SELECT output FROM steps WHERE job_id=? AND name=? AND digest=?", (jid, name, dg)).fetchone()
        return json.loads(r["output"]) if r else None

    def save_step(self, jid: str, name: str, dg: str, output: Any) -> None:
        self.db.execute("INSERT OR REPLACE INTO steps VALUES(?,?,?,?,?)", (jid, name, dg, json.dumps(output, ensure_ascii=False, default=str), now()))

    # history
    def record(self, project: str, kind: str, ok: bool, data: dict) -> None:
        self.db.execute("INSERT INTO records(project,kind,ok,data,created) VALUES(?,?,?,?,?)", (project, kind, int(ok), json.dumps(data, ensure_ascii=False, default=str), now()))

    def records(self, project: str | None = None, kind: str | None = None, limit: int = 20) -> list[dict]:
        cond, args = [], []
        for col, v in (("project", project), ("kind", kind)):
            if v:
                cond.append(f"{col}=?")
                args.append(v)
        return [self._row(r) for r in self.db.execute("SELECT * FROM records" + (" WHERE " + " AND ".join(cond) if cond else "") + " ORDER BY id DESC LIMIT ?", (*args, limit))]

    def log_call(self, **k: Any) -> None:
        cols = ("job_id", "role", "provider", "model", "ok", "cost_usd", "input_tokens", "output_tokens", "seconds", "error")
        self.db.execute(f"INSERT INTO agent_calls({','.join(cols)},created) VALUES({','.join('?' * len(cols))},?)", (*[k.get(c) for c in cols], now()))

    def calls(self, job_id: str | None = None) -> list[dict]:
        return [dict(r) for r in self.db.execute("SELECT * FROM agent_calls" + (" WHERE job_id=?" if job_id else "") + " ORDER BY id", (job_id,) if job_id else ())]


def _alive(pid: int | None) -> bool:
    if not pid:
        return False
    if os.name != "nt":
        try:
            os.kill(pid, 0)
            return True
        except OSError:
            return False
    import ctypes
    k = ctypes.windll.kernel32
    h = k.OpenProcess(0x1000, False, pid)
    if not h:
        return False
    code = ctypes.c_ulong()
    k.GetExitCodeProcess(h, ctypes.byref(code))
    k.CloseHandle(h)
    return code.value == 259
