import shutil
from pathlib import Path

import pytest

from devstudio import ops, projects
from devstudio.store import Store
from devstudio.util import KITS, ROOT, config, write_json

SPEC = ROOT / "Tests" / "specs" / "laser_idle" / "game_spec.json"


@pytest.fixture
def store(tmp_path, monkeypatch):
    s = Store(tmp_path / "state" / "t.db")
    monkeypatch.setattr(ops, "_store", s)
    return s


@pytest.fixture
def game(tmp_path, monkeypatch):
    """The files of a kit project without a Unity import."""
    monkeypatch.setattr(projects, "PROJECTS", tmp_path / "Projects")
    p = tmp_path / "Projects" / "game"
    shutil.copytree(KITS / "Incremental" / "Assets", p / "Assets")
    shutil.copytree(KITS / "Incremental" / "Specs", p / "Specs")
    (p / "ProjectSettings").mkdir()
    (p / "ProjectSettings" / "ProjectVersion.txt").write_text(f"m_EditorVersion: {config()['unity']['version']}\n", encoding="utf-8")
    write_json(p / "Packages" / "manifest.json", {"dependencies": {"com.unity.ugui": "2.0.0"}})
    write_json(p / "devstudio.json", {"project_id": "game", "title": "Game", "kit": "incremental", "modules": []})
    return p


@pytest.fixture
def spec_path() -> Path:
    return SPEC
