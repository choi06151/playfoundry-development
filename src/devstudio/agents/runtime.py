"""Runs role agents as separate processes. Every call starts empty: the agent gets its role file and the task text, has no tools and cannot touch
the disk. It answers with JSON that this studio checks; only the studio writes files, and only where the task allows it."""
from __future__ import annotations

import base64
import hashlib
import json
import os
import re
import shutil
import subprocess
import tempfile
import threading
import time
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Callable, Sequence, TypeVar

from pydantic import BaseModel, ValidationError

from ..store import Store
from ..util import ROOT, StudioError, config, digest, redact

T = TypeVar("T", bound=BaseModel)
AGENTS_DIR = ROOT / ".claude" / "agents"
PREFIX = "dev-"


@dataclass(frozen=True)
class Role:
    id: str
    description: str
    prompt: str
    knowledge: tuple[str, ...] = ()


def load_roles() -> dict[str, Role]:
    out = {}
    for f in sorted(AGENTS_DIR.glob(PREFIX + "*.md")):
        head, _, body = f.read_text(encoding="utf-8").removeprefix("---").partition("\n---")
        meta = dict(re.findall(r"^([\w-]+):\s*(.+)$", head, re.M))
        rid = f.stem.removeprefix(PREFIX)
        out[rid] = Role(rid, meta.get("description", ""), body.strip(), tuple(x.strip() for x in meta.get("knowledge", "").split(",") if x.strip()))
    return out


@dataclass
class Reply:
    data: Any
    model: str
    cost_usd: float | None = None
    input_tokens: int | None = None
    output_tokens: int | None = None


class ClaudeCli:
    """`claude -p` with the signed-in account. No tools, settings, MCP servers or saved session."""
    name = "claude_cli"

    def __init__(self, model: str = "sonnet"):
        self.model, self.exe = model, shutil.which("claude")

    def available(self) -> bool:
        return bool(self.exe)

    def ask(self, system: str, prompt: str, schema: dict, timeout: float, max_usd: float, images: Sequence[Path] = ()) -> Reply:
        if not self.exe:
            raise StudioError("AGENT_UNAVAILABLE", "claude CLI를 찾지 못했다", "unavailable")
        args = [self.exe, "-p", "--model", self.model, "--output-format", *(("stream-json", "--verbose", "--input-format", "stream-json") if images else ("json",)), "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--disable-slash-commands", "--no-session-persistence",
                "--max-budget-usd", f"{max_usd:.2f}", "--system-prompt", system]
        text = json.dumps(schema, ensure_ascii=False, separators=(",", ":"))
        if len(text) + sum(map(len, args)) < 30_000:                          # Windows limits a command line to 32767 characters
            args += ["--json-schema", text]
        else:
            prompt += f"\n\nReply with one JSON object that matches this JSON Schema, without a code block or any other text.\n{text}"
        if images:                                           # pictures only fit into a message of the stream format; the agent still has no tools
            blocks = [{"type": "image", "source": {"type": "base64", "media_type": "image/jpeg" if f.suffix.lower() in (".jpg", ".jpeg") else "image/png", "data": base64.b64encode(f.read_bytes()).decode()}} for f in images]
            prompt = json.dumps({"type": "user", "message": {"role": "user", "content": [*blocks, {"type": "text", "text": prompt}]}}, ensure_ascii=False) + "\n"
        try:
            p = subprocess.run(args, input=prompt.encode(), capture_output=True, timeout=timeout, cwd=tempfile.gettempdir(), creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
        except subprocess.TimeoutExpired:
            raise StudioError("AGENT_TIMEOUT", f"{timeout:.0f}초 안에 답이 없다", "tool_failure") from None
        try:
            out = p.stdout.decode("utf-8", "replace")
            r = next(x for x in map(json.loads, reversed(out.splitlines())) if x.get("type") == "result") if images else json.loads(out)
        except (ValueError, StopIteration):
            raise StudioError("AGENT_FAILED", redact((p.stderr or p.stdout).decode("utf-8", "replace")[-500:]) or f"exit {p.returncode}", "tool_failure") from None
        u = r.get("usage", {})
        reply = Reply(r.get("structured_output"), self.model, r.get("total_cost_usd"), sum(u.get(k) or 0 for k in ("input_tokens", "cache_creation_input_tokens", "cache_read_input_tokens")), u.get("output_tokens"))
        if r.get("is_error"):
            err = StudioError("AGENT_FAILED", redact(f"{r.get('subtype')}: {str(r.get('result') or r.get('errors'))[:400]}"), "tool_failure")
            err.reply = reply  # type: ignore[attr-defined]
            raise err
        if reply.data is None:
            reply.data = extract_json(r.get("result") or "")
        return reply


class Scripted:
    """Answers from a function, for tests of the workflow itself. Results are marked `scripted` and never count as agent work."""
    name = model = "scripted"

    def __init__(self, fn: Callable[[str, str, dict], Any]):
        self.fn = fn

    def available(self) -> bool:
        return True

    def ask(self, system: str, prompt: str, schema: dict, timeout: float, max_usd: float, images: Sequence[Path] = ()) -> Reply:
        return Reply(self.fn(system, prompt, schema), self.model, 0.0, 0, 0)


def extract_json(text: str) -> Any:
    start = text.find("{")
    if start < 0:
        raise StudioError("AGENT_BAD_OUTPUT", "답에 JSON 객체가 없다", "tool_failure")
    try:
        return json.JSONDecoder().raw_decode(text[start:])[0]
    except ValueError as e:
        raise StudioError("AGENT_BAD_OUTPUT", f"JSON을 읽지 못했다: {e}", "tool_failure") from None


@dataclass
class Budget:
    max_calls: int = 20
    max_usd: float = 6.0
    max_seconds: float = 3600
    calls: int = 0
    usd: float = 0.0
    started: float = field(default_factory=time.monotonic)
    lock: threading.Lock = field(default_factory=threading.Lock, repr=False)

    @classmethod
    def from_config(cls, **over: Any) -> "Budget":
        b = config().get("budget", {})
        return cls(**{k: over.get(k) or b.get(k, d) for k, d in (("max_calls", 20), ("max_usd", 6.0), ("max_seconds", 3600))})

    def reserve(self) -> float:
        """Count a call before it starts, so parallel calls cannot pass the limit together. Returns the seconds left."""
        with self.lock:
            left = self.max_seconds - (time.monotonic() - self.started)
            for over, what in ((self.calls >= self.max_calls, f"호출 {self.max_calls}회"), (self.usd >= self.max_usd, f"${self.max_usd:g}"), (left <= 0, f"{self.max_seconds:g}초")):
                if over:
                    raise StudioError("BUDGET_EXHAUSTED", f"예산 한도({what})에 도달했다. 한도를 올려 'job resume'으로 이어서 실행할 수 있다", "budget", calls=self.calls, usd=round(self.usd, 3))
            self.calls += 1
            return left

    def spend(self, r: Reply) -> None:
        with self.lock:
            self.usd += r.cost_usd or 0


class Team:
    """Delegates to roles, checks answers, keeps the budget and the call log. Finished answers are stored, so a resumed job does not pay twice."""

    def __init__(self, store: Store, provider: Any = None, budget: Budget | None = None, job_id: str | None = None):
        c = config().get("agents", {})
        self.store, self.budget, self.job_id = store, budget or Budget.from_config(), job_id
        self.provider = provider or ClaudeCli(c.get("model", "sonnet"))
        self.role_models = c.get("models", {}) if isinstance(self.provider, ClaudeCli) else {}
        self.parallel, self.timeout, self.roles = c.get("max_parallel", 2), c.get("timeout_seconds", 900), load_roles()

    def call(self, role: str, task: str, model: type[T], key: str = "", check: Callable[[T], list[str]] | None = None, attempts: int = 2, images: Sequence[Path] = ()) -> T:
        if role not in self.roles:
            raise StudioError("UNKNOWN_ROLE", f"'{role}' 역할 파일이 없다", "not_found", known=list(self.roles))
        r = self.roles[role]
        provider = ClaudeCli(self.role_models[role]) if role in self.role_models else self.provider
        if r.knowledge:
            from ..knowledge import brief
            task = f"{task}\n\n<studio_knowledge>\n{brief(r.knowledge)}\n</studio_knowledge>"
        schema = model.model_json_schema()
        seen = {"images": images} if images else {}
        dg, name = digest([r.prompt, task, schema, provider.name, provider.model, *(hashlib.sha256(f.read_bytes()).hexdigest() for f in images)]), f"agent:{role}:{key}"
        if self.job_id and (hit := self.store.step(self.job_id, name, dg)) is not None:
            return model.model_validate(hit)
        prompt, problem = task, ""
        for n in range(attempts):
            left, t0, reply, error = self.budget.reserve(), time.monotonic(), None, None
            try:
                reply = provider.ask(r.prompt, prompt, schema, min(self.timeout, left), max(0.05, self.budget.max_usd - self.budget.usd), **seen)
                out = model.model_validate(reply.data)
                if problems := (check(out) if check else []):
                    raise ValueError("; ".join(problems[:12]))
                self._log(role, provider, reply, t0, None)
                if self.job_id:
                    self.store.save_step(self.job_id, name, dg, out.model_dump(mode="json"))
                return out
            except ValidationError as e:
                problem = error = "; ".join(f"{'.'.join(map(str, x['loc']))}: {x['msg']}" for x in e.errors()[:12])
            except ValueError as e:
                problem = error = str(e)
            except StudioError as e:
                reply, problem, error = getattr(e, "reply", None), "", e.message
                if e.category in ("unavailable", "budget") or n == attempts - 1:
                    self._log(role, provider, reply, t0, error)
                    raise
            self._log(role, provider, reply, t0, error)
            if problem and reply:
                prompt = f"{task}\n\n---\nYour previous answer was refused by a check. Return the whole answer again with only these problems fixed.\nProblems: {problem}\nPrevious answer: {json.dumps(reply.data, ensure_ascii=False)[:60000]}"
        raise StudioError("AGENT_BAD_OUTPUT", f"{role}: {attempts}번 모두 검사를 통과하지 못했다: {problem}", "tool_failure")

    def _log(self, role: str, provider: Any, reply: Reply | None, t0: float, error: str | None) -> None:
        if reply:
            self.budget.spend(reply)
        self.store.log_call(job_id=self.job_id, role=role, provider=provider.name, model=provider.model, ok=int(error is None), cost_usd=reply.cost_usd if reply else None, input_tokens=reply.input_tokens if reply else None,
                            output_tokens=reply.output_tokens if reply else None, seconds=round(time.monotonic() - t0, 1), error=redact(error)[:500] if error else None)

    def map(self, jobs: list[Callable[[], Any]]) -> list[Any]:
        """Independent jobs at the same time; the first error is raised after all have ended."""
        with ThreadPoolExecutor(self.parallel) as pool:
            futures = [pool.submit(j) for j in jobs]
            return [f.result() for f in futures]
