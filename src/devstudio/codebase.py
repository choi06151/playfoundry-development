"""Understands a Unity project without starting Unity and without sending files to a model: symbols, references, assemblies, GUID links, change impact.

C# is parsed with tree-sitter, so it also works while the project does not compile. Results are cached per file content.
"""
from __future__ import annotations

import json
import re
import subprocess
from collections import defaultdict, deque
from functools import cached_property
from pathlib import Path
from typing import Any, Iterator

import tree_sitter_c_sharp
from tree_sitter import Language, Node, Parser

from .util import WORKSPACE, StudioError, digest, read_json

CS = Language(tree_sitter_c_sharp.language())
TYPES = {"class_declaration": "class", "struct_declaration": "struct", "interface_declaration": "interface", "enum_declaration": "enum", "record_declaration": "record"}
MEMBERS = {"method_declaration": "method", "constructor_declaration": "constructor", "property_declaration": "property", "field_declaration": "field", "event_field_declaration": "event", "event_declaration": "event"}
ASSETS = {".unity", ".prefab", ".asset", ".mat", ".controller", ".anim", ".overridecontroller", ".playable", ".spriteatlas", ".inputactions"}
SKIP = {"Library", "Temp", "obj", "Logs", "UserSettings", ".git", "Build", "Builds"}
GUID = re.compile(r"guid:\s*([0-9a-f]{32})")
CACHE_VERSION = 3


def text_of(n: Node | None) -> str:
    return n.text.decode("utf-8", "replace") if n and n.text else ""


def parse_cs(source: bytes) -> dict[str, Any]:
    """Declared symbols, used identifiers, base types and usings of one file."""
    tree = Parser(CS).parse(source)
    symbols: list[dict] = []
    used: set[str] = set()
    usings: list[str] = []
    state = {"ns": ""}

    def walk(n: Node, owner: str) -> None:
        t = n.type
        if t == "using_directive":
            usings.append(re.sub(r"^(global\s+)?using\s+(static\s+)?|;$", "", text_of(n)).strip())
            return
        if t == "file_scoped_namespace_declaration" or t == "namespace_declaration":
            state["ns"] = text_of(n.child_by_field_name("name"))
        if t in TYPES:
            name = text_of(n.child_by_field_name("name"))
            bases = next((c for c in n.children if c.type == "base_list"), None)
            symbols.append({"kind": TYPES[t], "name": name, "owner": owner, "namespace": state["ns"], "line": n.start_point[0] + 1, "end": n.end_point[0] + 1,
                            "bases": [text_of(c).split("<")[0].split(".")[-1] for c in bases.named_children if c.type != "argument_list"] if bases else [], "public": "public" in text_of(n)[:120].split("{")[0]})
            owner = f"{owner}.{name}" if owner else name
        elif t in MEMBERS:
            if t in ("field_declaration", "event_field_declaration"):
                names = [text_of(d.child_by_field_name("name") or d.named_children[0]) for v in n.named_children if v.type == "variable_declaration" for d in v.named_children if d.type == "variable_declarator"]
            else:
                names = [text_of(n.child_by_field_name("name"))]
            head = " ".join(text_of(n).split("{")[0].split("=>")[0].split())[:200]
            for name in names:
                symbols.append({"kind": MEMBERS[t], "name": name, "owner": owner, "namespace": state["ns"], "line": n.start_point[0] + 1, "end": n.end_point[0] + 1, "signature": head})
        if t == "identifier":
            used.add(text_of(n))
        for c in n.children:
            walk(c, owner)

    walk(tree.root_node, "")
    return {"symbols": symbols, "used": sorted(used), "usings": usings, "has_errors": tree.root_node.has_error}


class Codebase:
    """`roots` are Assets, embedded packages, and local file packages (read only)."""

    def __init__(self, project: Path):
        self.project = project.resolve()
        if not (self.project / "Assets").is_dir():
            raise StudioError("NOT_A_UNITY_PROJECT", f"{project}에 Assets 폴더가 없다")
        self.cache_file = WORKSPACE / "index" / f"{digest(str(self.project))}.json"

    @cached_property
    def roots(self) -> dict[str, Path]:
        out = {"Assets": self.project / "Assets"}
        pk = self.project / "Packages"
        if pk.is_dir():
            for d in pk.iterdir():
                if (d / "package.json").exists():
                    out[f"Packages/{d.name}"] = d
            man = pk / "manifest.json"
            for name, v in (read_json(man).get("dependencies", {}) if man.exists() else {}).items():
                if str(v).startswith("file:") and not str(v).endswith((".tgz", ".tar.gz")) and (p := (pk / v[5:]).resolve()).is_dir():
                    out[f"Packages/{name}"] = p
        return out

    def files(self, suffixes: set[str] | None = None) -> Iterator[tuple[str, Path]]:
        for prefix, root in self.roots.items():
            for f in sorted(root.rglob("*")):
                rel = f.relative_to(root)
                if f.is_file() and not SKIP.intersection(rel.parts) and not any(x.endswith("~") for x in rel.parts) and (suffixes is None or f.suffix.lower() in suffixes):
                    yield f"{prefix}/{rel.as_posix()}", f

    @cached_property
    def code(self) -> dict[str, dict[str, Any]]:
        try:
            old = json.loads(self.cache_file.read_text(encoding="utf-8"))
            old = old["files"] if old.get("version") == CACHE_VERSION else {}
        except (OSError, ValueError, KeyError):
            old = {}
        out = {}
        for rel, f in self.files({".cs"}):
            raw = f.read_bytes()
            dg = digest(raw)
            out[rel] = old[rel] if old.get(rel, {}).get("digest") == dg else {"digest": dg, "lines": raw.count(b"\n") + 1, **parse_cs(raw)}
        self.cache_file.parent.mkdir(parents=True, exist_ok=True)
        self.cache_file.write_text(json.dumps({"version": CACHE_VERSION, "files": out}, ensure_ascii=False), encoding="utf-8")
        return out

    # --- assemblies -----------------------------------------------------------------------------------------------
    @cached_property
    def assemblies(self) -> dict[str, dict[str, Any]]:
        out, by_guid = {}, {}
        for rel, f in self.files({".asmdef"}):
            d = json.loads(f.read_text(encoding="utf-8-sig"))
            out[d["name"]] = {"file": rel, "folder": rel.rsplit("/", 1)[0], "references": d.get("references", []), "editor_only": d.get("includePlatforms") == ["Editor"], "tests": "UNITY_INCLUDE_TESTS" in d.get("defineConstraints", [])}
            if g := self._meta_guid(f):
                by_guid[g] = d["name"]
        for a in out.values():
            a["references"] = [by_guid.get(r[5:], r) if r.startswith("GUID:") else r for r in a["references"]]
        return out

    def assembly_of(self, rel: str) -> str:
        best = max((a for a in self.assemblies.items() if rel.startswith(a[1]["folder"] + "/")), key=lambda a: len(a[1]["folder"]), default=None)
        return best[0] if best else ("Assembly-CSharp-Editor" if "/Editor/" in rel else "Assembly-CSharp")

    def assembly_cycles(self) -> list[list[str]]:
        found, done = [], set()

        def visit(n: str, path: list[str]) -> None:
            if n in path:
                found.append(path[path.index(n):] + [n])
                return
            if n in done or n not in self.assemblies:
                return
            for r in self.assemblies[n]["references"]:
                visit(r, [*path, n])
            done.add(n)
        for a in self.assemblies:
            visit(a, [])
        return found

    # --- asset links ----------------------------------------------------------------------------------------------
    @staticmethod
    def _meta_guid(f: Path) -> str | None:
        m = f.with_name(f.name + ".meta")
        g = GUID.search(m.read_text(encoding="utf-8", errors="replace")) if m.exists() else None
        return g.group(1) if g else None

    @cached_property
    def guids(self) -> dict[str, str]:
        return {g: rel for rel, f in self.files() if f.suffix != ".meta" and (g := self._meta_guid(f))}

    @cached_property
    def asset_links(self) -> dict[str, set[str]]:
        """asset -> assets and scripts it refers to."""
        out: dict[str, set[str]] = {}
        for rel, f in self.files(ASSETS):
            with open(f, "rb") as fh:
                if not fh.read(5).startswith(b"%YAML"):
                    continue                       # binary asset: only the editor can read it
            own = self._meta_guid(f)
            out[rel] = {self.guids[g] for g in set(GUID.findall(f.read_text(encoding="utf-8", errors="replace"))) if g != own and g in self.guids}
        return out

    def duplicate_guids(self) -> dict[str, list[str]]:
        seen = defaultdict(list)
        for rel, f in self.files():
            if f.suffix != ".meta" and (g := self._meta_guid(f)):
                seen[g].append(rel)
        return {g: v for g, v in seen.items() if len(v) > 1}

    # --- queries --------------------------------------------------------------------------------------------------
    def find(self, name: str, kind: str | None = None, limit: int = 50) -> list[dict[str, Any]]:
        q, hits = name.lower(), []
        for rel, d in self.code.items():
            for s in d["symbols"]:
                n = s["name"].lower()
                if q in n and (kind is None or s["kind"] == kind):
                    hits.append((0 if n == q else 1 if n.startswith(q) else 2, {**s, "file": rel, "assembly": self.assembly_of(rel)}))
        return [h for _, h in sorted(hits, key=lambda h: (h[0], h[1]["file"], h[1]["line"]))[:limit]]

    def references(self, name: str) -> dict[str, list[str]]:
        """Files that use the identifier. Matching is by name, so equal names in different types are listed together."""
        code = [rel for rel, d in self.code.items() if name in d["used"] or any(name in s.get("bases", []) for s in d["symbols"])]
        declared = {rel for rel, d in self.code.items() if any(s["name"] == name and s["kind"] in TYPES.values() for s in d["symbols"])}
        return {"declared_in": sorted(declared), "code": sorted(set(code) - declared), "assets": sorted(a for a, l in self.asset_links.items() if l & declared)}

    def _reaches(self, frm: str, to: str) -> bool:
        """Can code in assembly `frm` see assembly `to`?"""
        a, b = self.assembly_of(frm), self.assembly_of(to)
        return a == b or a.startswith("Assembly-CSharp") or b in self.assemblies.get(a, {}).get("references", [])

    def impact(self, changed: list[str], depth: int = 3) -> dict[str, Any]:
        """What may break when these files change: code that uses their types, assets that contain their scripts, tests to run."""
        types_by_file = {rel: {s["name"] for s in d["symbols"] if s["kind"] in TYPES.values()} for rel, d in self.code.items()}
        level = {c: 0 for c in changed}
        queue = deque(changed)
        while queue:
            f = queue.popleft()
            if level[f] >= depth:
                continue
            names = types_by_file.get(f, set())
            users = [r for r, d in self.code.items() if r not in level and names & set(d["used"]) and self._reaches(r, f)] + [a for a, l in self.asset_links.items() if a not in level and f in l]
            for u in users:
                level[u] = level[f] + 1
                if u.endswith((".cs", ".prefab", ".asset")):
                    queue.append(u)
        rest = {k: v for k, v in level.items() if v > 0}
        tests = sorted(k for k in rest if self.assemblies.get(self.assembly_of(k), {}).get("tests"))
        return {"changed": changed, "unknown": [c for c in changed if c not in self.code and c not in self.guids.values()], "code": sorted((k for k in rest if k.endswith(".cs") and k not in tests), key=lambda k: (rest[k], k)),
                "assets": sorted(k for k in rest if not k.endswith(".cs")), "tests": tests, "distance": rest}

    def context(self, names: list[str], budget_chars: int = 40_000) -> str:
        """Source of the named types plus signatures of what they use; this goes to an agent instead of whole folders."""
        out, size, done = [], 0, set()
        paths = dict(self.files({".cs"}))
        for name in names:
            for h in self.find(name, limit=5):
                if h["name"] != name or h["kind"] not in TYPES.values() or h["file"] in done:
                    continue
                done.add(h["file"])
                t = paths[h["file"]].read_text(encoding="utf-8-sig", errors="replace")
                if size + len(t) > budget_chars:
                    t = "\n".join(s["signature"] for s in self.code[h["file"]]["symbols"] if "signature" in s and "private" not in s["signature"])
                size += len(t)
                out.append(f"// ==== {h['file']}\n{t}")
        return "\n".join(out)

    def api(self, prefix: str = "Packages/com.aigamestudio.") -> str:
        """Public signatures of the installed framework modules, one line per member."""
        out = []
        for rel, d in self.code.items():
            if not rel.startswith(prefix) or "/Tests/" in rel or "/Editor/" in rel:
                continue
            current = None
            for s in d["symbols"]:
                if s["kind"] in TYPES.values() and s["public"]:
                    current = f"{s['owner']}.{s['name']}" if s["owner"] else s["name"]
                    out.append(f"{s['kind']} {s['namespace']}.{current}" + (f" : {', '.join(s['bases'])}" if s["bases"] else ""))
                elif current and s.get("signature", "").startswith("public") and s["owner"].endswith(current.split(".")[-1]):
                    out.append("  " + s["signature"].removeprefix("public "))
        return "\n".join(out)

    def summary(self) -> dict[str, Any]:
        man = self.project / "Packages" / "manifest.json"
        cs = {r: d for r, d in self.code.items() if r.startswith("Assets/")}
        kinds: dict[str, int] = defaultdict(int)
        for rel, _ in self.files():
            if rel.startswith("Assets/") and not rel.endswith(".meta"):
                kinds[Path(rel).suffix.lower() or "(none)"] += 1
        from .engines.unity import project_version
        return {"project": str(self.project), "engine_version": project_version(self.project), "packages": read_json(man).get("dependencies", {}) if man.exists() else {},
                "assemblies": {k: {**v, "files": sum(self.assembly_of(r) == k for r in self.code)} for k, v in self.assemblies.items() if v["file"].startswith("Assets/")},
                "assembly_cycles": self.assembly_cycles(), "code_files": len(cs), "code_lines": sum(d["lines"] for d in cs.values()), "types": sum(s["kind"] in TYPES.values() for d in cs.values() for s in d["symbols"]),
                "components": sorted(s["name"] for d in cs.values() for s in d["symbols"] if "MonoBehaviour" in s.get("bases", [])), "scriptable_objects": sorted(s["name"] for d in cs.values() for s in d["symbols"] if "ScriptableObject" in s.get("bases", [])),
                "files_by_type": dict(sorted(kinds.items(), key=lambda x: -x[1])), "scenes": [r for r, _ in self.files({".unity"}) if r.startswith("Assets/")], "duplicate_guids": self.duplicate_guids(),
                "unparsed_files": [r for r, d in cs.items() if d["has_errors"]], "git": self.git()}

    def git(self) -> dict[str, Any] | None:
        def run(*a: str) -> str | None:
            r = subprocess.run(["git", "-C", str(self.project), *a], capture_output=True)
            return r.stdout.decode("utf-8", "replace").strip() if r.returncode == 0 else None
        if run("rev-parse", "--git-dir") is None:
            return None
        return {"branch": run("branch", "--show-current"), "changed_files": len((run("status", "--porcelain", "--", ".") or "").splitlines()), "recent": (run("log", "-5", "--format=%h %cs %s", "--", ".") or "").splitlines()}
