"""Paths, errors, configuration and small helpers shared by every part of the studio."""
from __future__ import annotations

import subprocess
import hashlib
import json
import os
import re
import shutil
import tomllib
from datetime import datetime, timezone
from functools import lru_cache
from pathlib import Path
from typing import Any

ROOT = Path(os.environ.get("DEVSTUDIO_ROOT") or Path(__file__).resolve().parents[2])
FRAMEWORK = ROOT / "Framework" / "Unity"
KITS = ROOT / "StarterKits"
PROJECTS = ROOT / "Projects"
WORKSPACE = ROOT / "Workspace"
LOGS = ROOT / "Logs"
OUTPUT = ROOT / "Output"
KNOWLEDGE = ROOT / "Knowledge"

ID = re.compile(r"^[a-z0-9][a-z0-9_-]{0,63}$")


class StudioError(Exception):
    """An expected problem. `category` decides the exit code: invalid_input 2, not_found 3, unavailable 4, conflict 5, budget 6, tool_failure 1."""

    def __init__(self, code: str, message: str, category: str = "invalid_input", **details: Any):
        super().__init__(message)
        self.code, self.message, self.category, self.details = code, message, category, details

    def as_dict(self) -> dict[str, Any]:
        return {"code": self.code, "message": self.message, "category": self.category, "retryable": self.category in ("unavailable", "conflict"), "source": "development-studio", "details": self.details}


EXIT = {"invalid_input": 2, "not_found": 3, "unavailable": 4, "conflict": 5, "budget": 6, "tool_failure": 1}


@lru_cache
def config() -> dict[str, Any]:
    p = ROOT / "Config" / "studio.toml"
    return tomllib.loads(p.read_text(encoding="utf-8")) if p.exists() else {}


def now() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds")


def read_json(path: Path | str) -> Any:
    p = Path(path)
    try:
        return json.loads(p.read_text(encoding="utf-8-sig"))
    except FileNotFoundError:
        raise StudioError("FILE_NOT_FOUND", f"{p} 파일이 없다", "not_found") from None
    except ValueError as e:
        raise StudioError("BAD_JSON", f"{p}: JSON을 읽지 못했다: {e}") from None


def write_json(path: Path, data: Any) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + ".tmp")
    tmp.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    os.replace(tmp, path)
    return path


def digest(data: Any) -> str:
    raw = data if isinstance(data, bytes) else json.dumps(data, ensure_ascii=False, sort_keys=True, default=str).encode()
    return hashlib.sha256(raw).hexdigest()[:16]


def check_id(value: str, what: str = "id") -> str:
    if not ID.match(value or ""):
        raise StudioError("BAD_ID", f"{what} '{value}'는 영문 소문자, 숫자, '-', '_'만 쓸 수 있다")
    return value


def inside(path: Path | str, *roots: Path) -> Path:
    """Resolved path, or an error when it leaves every allowed root (.. and links included)."""
    p = Path(path).resolve()
    if not any(p == r.resolve() or r.resolve() in p.parents for r in roots):
        raise StudioError("PATH_OUTSIDE_WORKSPACE", f"{p}는 허용된 폴더 밖이다", allowed=[str(r) for r in roots])
    return p


def need_disk(mb: int, where: Path = ROOT) -> None:
    free = shutil.disk_usage(where).free // 2**20
    if free < mb:
        raise StudioError("DISK_FULL", f"여유 공간이 {free} MB뿐이다. {mb} MB가 필요하다", "unavailable", free_mb=free, needed_mb=mb)


_SECRET = re.compile(r"(?i)(sk-[a-z0-9_-]{16,}|gh[pousr]_[a-z0-9]{20,}|AKIA[0-9A-Z]{16}|(?:api[_-]?key|token|password|secret|passwd|authorization)[\"']?\s*[:=]\s*[\"']?)([^\s\"',;]{6,})?")


def redact(text: str) -> str:
    def fill(m: re.Match[str]) -> str:
        return (m.group(1) if m.group(2) else "") + "[redacted]" if m.group(2) or not re.search(r"[:=]", m.group(1)) else m.group(0)
    return _SECRET.sub(fill, text)


def ascii_path(p: Path, kind: str, name: str | None = None) -> Path:
    """Some engine tools (the Android tools of Unity, the compiler of Unreal) fail below folders with non-ASCII names. Such a folder is reached through a junction."""
    if str(p.resolve()).isascii():
        return p
    link = Path(os.environ["LOCALAPPDATA"]) / "AIGameStudio" / kind / (name or p.name)
    if not str(link).isascii():
        raise StudioError("PATH_NOT_ASCII", f"엔진 도구에는 영문 경로가 필요하다: {link}", "unsupported")
    if link.exists() and link.resolve() != p.resolve():
        raise StudioError("LINK_CONFLICT", f"{link}가 다른 폴더를 가리킨다", "conflict")
    if not link.exists():
        link.parent.mkdir(parents=True, exist_ok=True)
        subprocess.run(["cmd", "/c", "mklink", "/J", str(link), str(p)], check=True, capture_output=True)
    return link
