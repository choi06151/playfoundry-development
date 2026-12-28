"""Asks Design Studio's own simulator for numbers and stores them as Tests/dotnet/Parity/cases.json. Run again when its formulas change:
run it with the Python of Design Studio, which has its packages: "../게임 디자인 파이프라인/.venv/Scripts/python" -B Tests/parity/make_cases.py. Nothing is written there."""
import json
import random
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT.parent / "게임 디자인 파이프라인" / "src"))
sys.dont_write_bytecode = True
from designstudio.sim.progression import ProgressionSpec, _Run, prestige_points  # noqa: E402

growth = json.loads((ROOT / "Tests/specs/laser_idle/game_spec.json").read_text(encoding="utf-8"))["simulations"]["growth"]
spec, rng, cases = ProgressionSpec.model_validate(growth), random.Random(7), []
for i in range(60):
    levels = {u.id: rng.randint(0, min(u.max_level or 60, 60)) for u in spec.upgrades}
    stage, clicks, points, lifetime = rng.randint(1, 80), rng.choice([0, 1, 2.5]), rng.choice([0, 0, 3, 250]), 10 ** rng.uniform(3, 12)
    r = _Run(spec, spec.players[0], 1, points)
    r.levels.update(levels)
    r.stage, r.stats_cache = stage, None
    st = r.stats()
    income, _ = r.rates(st, clicks)
    hp, reward, _, boss = r.enemy(stage)
    cases.append({"levels": levels, "stage": stage, "clicks": clicks, "points": points, "lifetime": lifetime, "stats": st, "dps": r.dps(st, clicks), "income": income, "hp": hp, "reward": reward, "boss": boss, "costs": {u.id: u.cost_base * u.cost_growth ** levels[u.id] for u in spec.upgrades}, "prestige": prestige_points(spec.prestige, lifetime)})
out = ROOT / "Tests/dotnet/Parity/cases.json"
out.write_text(json.dumps({"source": "Design Studio sim/progression.py", "growth": growth, "cases": cases}, indent=1) + "\n", encoding="utf-8")
print(len(cases), out)
