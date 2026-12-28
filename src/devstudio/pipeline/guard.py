"""What agent-written files must pass before Unity compiles or runs them: where they may be, what they may call, and that tests are not weakened."""
from __future__ import annotations

import hashlib
import re
import shutil
from pathlib import Path, PurePosixPath
from typing import Any

from ..review import review_source
from ..util import StudioError

# Generated game code has no reason to use these. A refusal is reported to the author; nothing is executed.
FORBIDDEN = [
    (r"\bSystem\.Diagnostics\.Process\b|\bProcess\.Start\b|\bProcessStartInfo\b", "다른 프로그램 실행"), (r"\[\s*DllImport|\bMarshal\.|\bunsafe\b", "네이티브 코드"), (r"\bSystem\.Reflection\.Emit\b|\bAssembly\.Load|\bActivator\.CreateInstance\s*\(\s*\"|\bCSharpCodeProvider\b", "실행 중 코드 불러오기"),
    (r"\bSystem\.Net\b|\bUnityWebRequest\b|\bHttpClient\b|\bTcpClient\b|\bSocket\b|\bWebClient\b", "네트워크 접근"), (r"\bSystem\.IO\b|\bFile\.(Write|Delete|Move|Copy|Open|Create|Append|Read)|\bDirectory\.", "파일 직접 접근. 저장은 SaveStore를 쓴다"),
    (r"\bUnityEditor\b|\[\s*InitializeOnLoad|\bAssetPostprocessor\b|\[\s*MenuItem", "에디터에서 실행되는 코드"), (r"\bMicrosoft\.Win32\b|\bRegistry\.|\bEnvironment\.(GetEnvironmentVariable|Exit|GetFolderPath)", "시스템 정보 접근"), (r"\bApplication\.OpenURL\b", "외부 주소 열기"),
]
NAME = re.compile(r"^[A-Za-z0-9_.\-]+$")


def check_path(rel: str, allowed: list[str], suffixes: tuple[str, ...]) -> str | None:
    p = PurePosixPath(rel.replace("\\", "/"))
    if p.is_absolute() or ":" in rel or any(x in ("..", "") or not NAME.match(x) for x in p.parts):
        return f"{rel}: 쓸 수 없는 경로다"
    if not any(str(p).startswith(a) for a in allowed):
        return f"{rel}: 이 작업은 {', '.join(allowed)} 아래에만 쓸 수 있다"
    if p.suffix.lower() not in suffixes:
        return f"{rel}: {', '.join(suffixes)} 파일만 쓸 수 있다"
    return None


def check_code(rel: str, text: str) -> list[str]:
    out = [f"{rel}: 허용하지 않는 코드({why})" for rx, why in FORBIDDEN if re.search(rx, _no_comments(text))]
    out += [f"{rel}:{f['line']}: {f['message']} [{f['rule']}] {f['detail']}" for f in review_source(text.encode(), rel, test="/Tests/" in rel) if f["level"] == "error"]
    return out


def _no_comments(t: str) -> str:
    return re.sub(r"//[^\n]*|/\*.*?\*/", "", t, flags=re.S)


def test_names(text: str) -> set[str]:
    return set(re.findall(r"\[(?:UnityTest|Test|TestCase\b[^\]]*)[^\]]*\](?:\s*\[[^\]]*\])*\s*public\s+(?:async\s+)?[\w.<>]+\s+(\w+)\s*\(", text))


def asserts(text: str) -> int:
    return len(re.findall(r"\bAssert\.\w+\s*\(|\bLogAssert\.", _no_comments(text)))


def weakened(before: str, after: str) -> list[str]:
    """Reasons why a changed test file checks less than before."""
    out = [f"테스트 {n}이 사라졌다" for n in sorted(test_names(before) - test_names(after))]
    if asserts(after) < asserts(before):
        out.append(f"검사가 {asserts(before)}개에서 {asserts(after)}개로 줄었다")
    if len(re.findall(r"\[\s*Ignore|Assert\.(Ignore|Inconclusive|Pass)\b", after)) > len(re.findall(r"\[\s*Ignore|Assert\.(Ignore|Inconclusive|Pass)\b", before)):
        out.append("테스트를 건너뛰게 했다")
    return out


class Snapshot:
    """A copy of the parts of the project that tasks may write, to undo a failed task completely."""
    PARTS = ("Assets/Game", "Specs")

    def __init__(self, project: Path, where: Path):
        self.project, self.where = project, where
        if where.exists():
            shutil.rmtree(where)
        for part in self.PARTS:
            if (project / part).exists():
                shutil.copytree(project / part, where / part)

    def restore(self) -> None:
        for part in self.PARTS:
            if (self.where / part).exists():
                shutil.rmtree(self.project / part, ignore_errors=True)
                shutil.copytree(self.where / part, self.project / part, dirs_exist_ok=True)

    def changes(self) -> dict[str, str]:
        def table(root: Path) -> dict[str, str]:
            return {f.relative_to(root).as_posix(): hashlib.sha256(f.read_bytes()).hexdigest() for part in self.PARTS for f in (root / part).rglob("*") if f.is_file() and f.suffix != ".meta"}
        a, b = table(self.where), table(self.project)
        return {k: "added" if k not in a else "deleted" if k not in b else "modified" for k in sorted({*a, *b}) if a.get(k) != b.get(k)}


def apply(project: Path, files: list[Any], edits: list[Any], allowed: list[str], suffixes: tuple[str, ...] = (".cs", ".json"), protect: tuple[str, ...] = ()) -> tuple[list[str], list[str]]:
    """Check everything first, then write everything. Returns (written paths, problems); with problems nothing is written."""
    new: dict[str, str] = {}
    problems: list[str] = []

    def bad(rel: str) -> bool:
        if (p := check_path(rel, allowed, suffixes)) or (p := next((f"{rel}: 이 역할은 이 파일을 바꿀 수 없다" for x in protect if rel.startswith(x)), None)):
            problems.append(p)
            return True
        return False
    for f in files:
        if not bad(f.path):
            new[f.path] = f.content
    for e in edits:
        if bad(e.path):
            continue
        src = new.get(e.path)
        if src is None:
            t = project / e.path
            if not t.exists():
                problems.append(f"{e.path}: 고칠 파일이 없다")
                continue
            src = t.read_text(encoding="utf-8-sig").replace("\r\n", "\n")
        n = src.count(e.old)
        if n != 1:
            problems.append(f"{e.path}: 바꿀 부분이 {n}번 나온다. 정확히 한 번 나오는 원문을 적어야 한다: {e.old[:120]!r}")
            continue
        new[e.path] = src.replace(e.old, e.new)
    for rel, text in new.items():
        if rel.endswith(".cs"):
            problems += check_code(rel, text)
        elif rel.endswith(".json"):
            import json
            try:
                json.loads(text)
            except ValueError as x:
                problems.append(f"{rel}: JSON이 아니다: {x}")
    if problems:
        return [], problems
    for rel, text in new.items():
        t = project / rel
        t.parent.mkdir(parents=True, exist_ok=True)
        t.write_text(text, encoding="utf-8", newline="\n")
    return sorted(new), []


def require_inside(project: Path, rel: str) -> Path:
    p = (project / rel).resolve()
    if project.resolve() not in p.parents:
        raise StudioError("PATH_OUTSIDE_WORKSPACE", f"{rel}는 프로젝트 밖이다")
    return p
