"""Rule-based review of C# for Unity. Every finding says whether reading the code is enough (static) or whether it needs a measurement in the running game.

A rule reports a place to look at, not a verdict: `level` is error only where the code is wrong in every case.
"""
from __future__ import annotations

import re
from pathlib import Path
from typing import Any

from tree_sitter import Node, Parser

from .codebase import CS, Codebase, text_of

PER_FRAME = {"Update", "FixedUpdate", "LateUpdate", "OnGUI"}
FINDS = re.compile(r"\b(GameObject\.Find\w*|(?:Object\.)?Find(?:FirstObjectByType|AnyObjectByType|ObjectsByType|ObjectOfType|ObjectsOfType)\w*|Resources\.Load\w*)\s*[<(]")
SUPPRESS = re.compile(r"//\s*devstudio:\s*allow\s+([\w-]+)\s+(\S.*)")

RULES = {
    "find-in-update": ("warning", "static", "매 프레임 씬 전체를 검색한다. Awake에서 한 번 찾아 필드에 둔다"),
    "getcomponent-in-update": ("info", "measure", "매 프레임 GetComponent를 부른다. 자주 실행되면 필드에 저장한다"),
    "alloc-in-update": ("info", "measure", "매 프레임 메모리를 할당할 수 있다. Profiler의 GC Alloc으로 확인한다"),
    "event-not-released": ("warning", "static", "구독을 해제하는 코드가 이 파일에 없다. 상대가 더 오래 살면 누수와 MissingReferenceException이 생긴다"),
    "async-void": ("warning", "static", "async void의 예외는 호출한 쪽에서 잡을 수 없다. Awaitable을 돌려주거나 안에서 처리한다"),
    "await-without-cancel": ("info", "static", "객체가 파괴된 뒤에도 이어질 수 있다. destroyCancellationToken을 넘긴다"),
    "material-instance": ("info", "measure", "renderer.material은 머티리얼 복사본을 만든다. sharedMaterial이나 MaterialPropertyBlock을 검토한다"),
    "instantiate-in-update": ("warning", "measure", "반복 생성과 파괴는 GC와 프레임 튐의 원인이다. GameObjectPool을 검토한다"),
    "physics-in-update": ("info", "static", "Rigidbody에 힘이나 속도를 주는 코드는 FixedUpdate에 둔다"),
    "editor-api-in-runtime": ("error", "static", "UnityEditor는 빌드에 없다. #if UNITY_EDITOR로 감싸거나 Editor 어셈블리로 옮긴다"),
    "component-file-name": ("error", "static", "파일 이름과 다른 MonoBehaviour나 ScriptableObject는 씬이나 에셋에 저장되면 missing script가 된다"),
    "empty-message": ("info", "static", "비어 있는 Update 계열 메서드도 매 프레임 호출된다. 지운다"),
    "timescale-writer": ("info", "static", "Time.timeScale을 여러 곳에서 바꾸면 서로 덮어쓴다. TimeControl 한 곳에 요청한다"),
    "public-field": ("info", "static", "컴포넌트의 public 필드는 아무 코드나 바꿀 수 있다. [SerializeField] private을 검토한다"),
    "static-state": ("info", "static", "Enter Play Mode에서 도메인을 다시 불러오지 않으면 정적 상태가 남는다. SubsystemRegistration에서 초기화한다"),
    "addressables-not-released": ("warning", "static", "Addressables를 읽지만 Release하는 코드가 이 파일에 없다"),
    "swallowed-exception": ("warning", "static", "예외를 아무 기록 없이 버린다"),
    "syntax": ("error", "static", "구문을 해석하지 못했다"),
}


def _walk(n: Node):
    yield n
    for c in n.children:
        yield from _walk(c)


def review_source(source: bytes, rel: str, editor: bool = False, test: bool = False) -> list[dict[str, Any]]:
    root = Parser(CS).parse(source).root_node
    text = source.decode("utf-8", "replace")
    lines = text.splitlines()
    out: list[dict[str, Any]] = []

    def add(rule: str, node: Node | int, detail: str = "") -> None:
        line = node if isinstance(node, int) else node.start_point[0] + 1
        for k in (line - 1, line - 2):
            if 0 <= k < len(lines) and (m := SUPPRESS.search(lines[k])) and m.group(1) == rule:
                return
        level, basis, why = RULES[rule]
        out.append({"rule": rule, "level": level, "basis": basis, "file": rel, "line": line, "message": why, "detail": detail or lines[line - 1].strip()[:160]})

    if root.has_error:
        bad = next((n for n in _walk(root) if n.type == "ERROR" or n.is_missing), root)
        add("syntax", bad)
    stem = Path(rel).stem
    in_editor_block = _editor_lines(lines)
    if not editor:
        for i, l in enumerate(lines, 1):
            if re.match(r"\s*using\s+UnityEditor\b|.*\bUnityEditor\.", l) and i not in in_editor_block and not l.strip().startswith(("//", "///")):
                add("editor-api-in-runtime", i)
    for cls in (n for n in _walk(root) if n.type == "class_declaration"):
        name = text_of(cls.child_by_field_name("name"))
        base = next((text_of(c) for c in cls.children if c.type == "base_list"), "")
        head = text_of(cls).split("{")[0]
        component = bool(re.search(r"\b(MonoBehaviour|NetworkBehaviour|ScriptableObject|GameBootstrap|StateMachineBehaviour)\b", base))
        body = text_of(cls)
        if component and "abstract" not in head and name != stem and not test and "<" not in head.split(":")[0]:
            add("component-file-name", cls, f"{name}은 {name}.cs에 있어야 한다")
        for m in re.finditer(r"([\w.\[\]]+)\s*\+=\s*(?!\s*(?:\d|\"|\$|-))([A-Za-z_]\w*)\s*;", body):
            event, handler = m.group(1).split(".")[-1], m.group(2)
            is_method = re.search(rf"\b(?:void|async\s+\w+)\s+{handler}\s*[(<]", body)
            if is_method and component and not re.search(rf"{re.escape(event)}\s*-=\s*{handler}\b", body):
                add("event-not-released", cls.start_point[0] + 1 + body[:m.start()].count("\n"), m.group(0))
        if re.search(r"Addressables\.(Load|Instantiate)", body) and "Release" not in body:
            add("addressables-not-released", cls)
        for n in _walk(cls):
            if n.type == "method_declaration":
                _method(n, component, add, test)
            elif n.type == "field_declaration" and component:
                sig = text_of(n)
                if n.parent and n.parent.parent == cls and re.match(r"(\[[^\]]*\]\s*)*public\s+(?!const|static|readonly|override)", sig) and "ScriptableObject" not in base and not test:
                    add("public-field", n)
                if re.search(r"\bstatic\b", sig) and not re.search(r"\b(readonly|const)\b", sig) and "SubsystemRegistration" not in body and not test:
                    add("static-state", n)
            elif n.type == "assignment_expression" and re.match(r"(UnityEngine\.)?Time\.timeScale\b", text_of(n)) and name != "TimeControl" and not test:
                add("timescale-writer", n)
            elif n.type == "catch_clause":
                b = next((c for c in n.children if c.type == "block"), None)
                if b and not b.named_children:
                    add("swallowed-exception", n)
    return out


def _method(n: Node, component: bool, add, test: bool) -> None:
    name, ret, code = text_of(n.child_by_field_name("name")), text_of(n.child_by_field_name("returns") or n.child_by_field_name("type")), text_of(n)
    head = code.split("{")[0]
    if re.search(r"\basync\s+void\b", head) and not test:
        add("async-void", n)
    if "async" in head and component and re.search(r"await\s+Awaitable\.\w+Async\(\s*[^,)]*\)", code) and "ancel" not in code:
        add("await-without-cancel", n)
    if not component or name not in PER_FRAME:
        return
    body = n.child_by_field_name("body")
    if body and body.type == "block" and not body.named_children:
        add("empty-message", n)
    for c in _walk(n):
        if c.type == "invocation_expression":
            t = text_of(c)
            if FINDS.match(t):
                add("find-in-update", c)
            elif re.match(r"(?:\w+\.)*GetComponent(InChildren|InParent|s\w*)?\s*[<(]", t):
                add("getcomponent-in-update", c)
            elif re.match(r"(Object\.)?(Instantiate|Destroy)\s*[<(]", t):
                add("instantiate-in-update", c)
            elif name == "Update" and re.search(r"\.(AddForce|AddTorque|MovePosition|MoveRotation)\s*\($", t.split("(")[0] + "("):
                add("physics-in-update", c)
            elif re.search(r"\.(ToList|ToArray|Where|Select|OrderBy)\s*\($", t.split("(")[0] + "("):
                add("alloc-in-update", c)
        elif c.type == "object_creation_expression" and re.match(r"new\s+(List|Dictionary|HashSet|Queue)\b", text_of(c)):
            add("alloc-in-update", c)
        elif c.type == "member_access_expression" and re.search(r"\.materials?$", text_of(c)):
            add("material-instance", c)


def _editor_lines(lines: list[str]) -> set[int]:
    out, stack = set(), []
    for i, l in enumerate(lines, 1):
        s = l.strip()
        if s.startswith("#if"):
            stack.append(bool(re.search(r"(?<!!)\bUNITY_EDITOR\b", s)))
        elif s.startswith(("#else", "#elif")) and stack:
            stack[-1] = False
        elif s.startswith("#endif") and stack:
            stack.pop()
        elif any(stack):
            out.add(i)
    return out


def review(cb: Codebase, only: list[str] | None = None, prefix: str = "Assets/") -> dict[str, Any]:
    out = []
    for rel, f in cb.files({".cs"}):
        if not rel.startswith(prefix) or only and rel not in only:
            continue
        a = cb.assemblies.get(cb.assembly_of(rel), {})
        out += review_source(f.read_bytes(), rel, editor=a.get("editor_only", False) or "/Editor/" in rel, test=a.get("tests", False))
    if not only:
        out += [{"rule": "assembly-cycle", "level": "error", "basis": "static", "file": cb.assemblies[c[0]]["file"], "line": 1, "message": "어셈블리가 서로를 참조한다", "detail": " -> ".join(c)} for c in cb.assembly_cycles()]
        out += [{"rule": "duplicate-guid", "level": "error", "basis": "static", "file": v[0], "line": 1, "message": "같은 GUID를 쓰는 에셋이 있다. .meta 파일을 복사하면 생긴다", "detail": ", ".join(v)} for v in cb.duplicate_guids().values()]
    order = {"error": 0, "warning": 1, "info": 2}
    out.sort(key=lambda x: (order[x["level"]], x["file"], x["line"]))
    return {"ok": not any(x["level"] == "error" for x in out), "counts": {k: sum(x["level"] == k for x in out) for k in order}, "findings": out}
