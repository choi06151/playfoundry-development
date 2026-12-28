"""Makes Tests/specs/laser_idle/game_spec.json. TEST DATA written for this studio's own tests; it was not made by Design Studio. Growth numbers are the kit's own with small changes."""
import json
from pathlib import Path

HERE = Path(__file__).parent
growth = json.loads((HERE.parents[1] / "StarterKits/Incremental/Assets/Game/Data/growth.json").read_text(encoding="utf-8"))
growth["name"] = "laser_lab_test"
growth["stats"]["attack"] = 6
growth["upgrades"][0]["cost_growth"] = 1.12
growth |= {"horizon_minutes": 30, "players": [{"id": "casual", "clicks_per_s": 1}]}


def acc(*rows):
    return [{"id": f"{k}", "given": g, "when": w, "then": t} for k, g, w, t in rows]


def feat(i, name, systems, work, release, h, deps=()):
    return {"id": i, "name": name, "systems": list(systems), "work": work, "priority": "must", "release": release, "hours_low": round(h * .7, 1), "hours_likely": h, "hours_high": h * 1.6, "depends_on": list(deps), "value": 4}


systems = [
    {"id": "beam", "name": "자동 레이저", "kind": "combat", "purpose": "포탑이 적을 자동으로 쏜다", "pillar": "clear", "rules": ["펄스 피해 = power × attack × 부품 damage 배율 × beams", "초당 펄스 수 = attack_speed × 부품 rate 배율", "적 체력이 0이 되면 죽고 돈을 준다", "10단계마다 보스가 나오고 30초 안에 잡지 못하면 단계 진행이 되돌아간다"],
     "acceptance": acc(("beam1", "적이 살아 있다", "1초가 지난다", "적 체력이 펄스 피해만큼 줄어든다")), "edge_cases": ["적이 없는 동안에는 펄스가 나가지 않는다"]},
    {"id": "growth", "name": "강화", "kind": "upgrade", "purpose": "돈으로 능력치를 올린다", "pillar": "clear", "rules": ["비용은 simulations.growth의 수치를 그대로 쓴다", "돈이 비용보다 적으면 살 수 없다"], "depends_on": ["beam"],
     "acceptance": acc(("gr1", "돈이 비용 이상이다", "강화 버튼을 누른다", "레벨이 1 오르고 돈이 비용만큼 줄어든다"))},
    {"id": "parts", "name": "레이저 부품", "kind": "modular_parts", "purpose": "부품 조합으로 레이저 성질을 바꾼다", "pillar": "experiment", "rules": ["칸 하나에 부품 하나를 끼운다", "보스가 부품을 떨어뜨린다"], "depends_on": ["beam"],
     "acceptance": acc(("pa1", "맞는 부품이 있다", "끼운다", "레이저 능력치가 바뀐다"))},
    {"id": "save", "name": "저장과 오프라인 보상", "kind": "save_data", "purpose": "다시 켜도 이어서 한다", "pillar": "clear", "rules": ["10초마다, 그리고 종료할 때 저장한다", "꺼 둔 동안 수입의 50%를 최대 8시간까지 준다"], "depends_on": ["growth"],
     "acceptance": acc(("sv1", "저장이 있다", "게임을 다시 켠다", "돈과 레벨이 그대로다"))},
    {"id": "overdrive", "name": "오버드라이브", "kind": "skill", "purpose": "플레이어가 터뜨릴 순간을 고르는 능동 기술", "pillar": "experiment", "depends_on": ["beam"],
     "rules": ["열은 0에서 시작하고 최대 100이다", "평소 상태에서 레이저 펄스 1회마다 열이 2 오른다", "열이 100일 때만 오버드라이브를 시작할 수 있다. 플레이어가 버튼을 눌러야 시작하며 저절로 시작하지 않는다",
               "오버드라이브는 6초 동안 이어지고, 그동안 초당 펄스 수가 3배가 된다", "오버드라이브 동안 열은 100에서 0까지 6초에 걸쳐 일정하게 줄고, 펄스로 오르지 않는다", "오버드라이브가 끝나면 2초 동안 과열 상태가 된다. 과열 동안 초당 펄스 수는 0.5배이고 열은 오르지 않는다", "과열이 끝나면 평소 상태로 돌아가 열이 0부터 다시 오른다",
               "열은 저장하지 않는다. 게임을 다시 켜면 0에서 시작한다", "환생하면 열은 0이 되고 오버드라이브와 과열은 바로 끝난다"],
     "data": ["수치(최대 열 100, 펄스당 열 2, 지속 6초, 배율 3, 과열 2초, 과열 배율 0.5)는 코드가 아니라 데이터 파일에 둔다"], "ui": ["열 게이지", "오버드라이브 버튼. 충전 중, 사용 가능, 작동 중, 과열을 글자로 구분한다"],
     "acceptance": acc(("od1", "평소 상태이고 열이 0이다", "펄스가 10회 나간다", "열이 20이다"), ("od2", "열이 100보다 작다", "버튼을 누른다", "아무 일도 일어나지 않고 열이 그대로다"), ("od3", "열이 100이다", "버튼을 누른다", "초당 펄스 수가 3배가 되고 6초 뒤에 끝난다"), ("od4", "오버드라이브가 끝났다", "2초 동안 기다린다", "그동안 초당 펄스 수가 평소의 0.5배이고, 그 뒤 평소로 돌아온다"), ("od5", "오버드라이브 중이다", "환생한다", "오버드라이브가 끝나고 열이 0이며 초당 펄스 수가 배율 없는 값이다")),
     "edge_cases": ["긴 프레임(1초) 하나 안에서 오버드라이브가 끝나도 지속 시간이 늘어나지 않는다", "적이 없는 동안에도 오버드라이브 시간은 흐른다"]},
    {"id": "milestones", "name": "연구 업적", "kind": "achievement", "purpose": "짧은 목표를 주고 보상을 직접 받게 한다", "pillar": "clear", "depends_on": ["growth"],
     "rules": ["업적은 데이터 파일의 목록이다. 항목마다 id, 이름, 세는 값(metric), 목표값, 보상 돈이 있다", "metric은 kills(죽인 적의 누적 수), stage(도달한 가장 높은 단계), upgrades(강화를 산 누적 횟수) 세 가지다", "목표값에 도달하면 완료가 된다. 완료는 되돌아가지 않는다", "완료한 업적은 플레이어가 받기 버튼을 눌러 보상을 한 번만 받는다", "진행, 완료, 수령 상태는 저장되고 환생해도 남는다"],
     "data": ["kill_50: 적 50마리, 보상 200", "stage_5: 5단계 도달, 보상 300", "buy_20: 강화 20회, 보상 500"], "ui": ["업적마다 이름, 진행도, 상태(진행 중, 받기, 받음)를 보여 주는 목록"],
     "acceptance": acc(("ms1", "적을 49마리 죽였다", "한 마리를 더 죽인다", "kill_50이 완료가 되고 돈은 처치 보상만큼만 늘어난다"), ("ms2", "kill_50이 완료다", "받기를 두 번 누른다", "보상 200을 한 번만 받는다"), ("ms3", "완료하고 받은 업적이 있다", "저장하고 게임을 다시 켠다", "받은 상태가 그대로이고 다시 받을 수 없다"), ("ms4", "강화를 10개씩 묶어 산다", "두 번 산다", "buy_20이 완료된다"), ("ms5", "완료한 업적이 있다", "환생한다", "완료와 수령 상태가 남는다")),
     "edge_cases": ["업적이 생기기 전의 저장 파일을 읽어도 오류 없이 0부터 센다"]},
]
spec = {
    "schema_version": "1.0.0", "project_id": "laser-lab-test", "title": "Laser Lab (test)", "genre": ["incremental"], "target_platforms": ["Windows", "Web"], "target_markets": ["US"], "target_engine": "Unity", "team_size": 1, "development_weeks": 6, "hours_per_week": 40, "mechanics": ["modular_parts", "upgrade"],
    "vision": {"pitch": "레이저 포탑을 개조하고 과열 직전에 터뜨린다", "player_fantasy": "발명가", "core_fun": "조합 실험과 터뜨릴 순간 고르기", "pillars": [{"id": "experiment", "name": "실험", "description": "바꾸면 결과가 달라진다"}, {"id": "clear", "name": "명료", "description": "왜 강해졌는지 보인다"}], "players": [{"name": "증분 게임 팬", "motivation": "성장", "session_minutes": 15}],
               "core_loop": [{"id": "shoot", "action": "포탑이 쏜다"}, {"id": "burst", "action": "오버드라이브를 터뜨린다", "decision": "언제 쓸까"}, {"id": "tune", "action": "강화하고 부품을 바꾼다", "decision": "무엇을 살까"}]},
    "systems": systems,
    "graph": {"nodes": [{"id": "beam", "kind": "system", "label": "자동 레이저", "start": True}, {"id": "gold", "kind": "resource", "label": "돈"}, {"id": "growth", "kind": "system", "label": "강화"}, {"id": "when", "kind": "decision", "label": "터뜨릴 순간", "start": True}, {"id": "overdrive", "kind": "system", "label": "오버드라이브"}],
              "edges": [{"source": "beam", "target": "gold", "kind": "produces"}, {"source": "growth", "target": "gold", "kind": "consumes"}, {"source": "growth", "target": "beam", "kind": "increases"}, {"source": "when", "target": "overdrive", "kind": "decides"}, {"source": "overdrive", "target": "beam", "kind": "increases"}]},
    "simulations": {"growth": growth},
    "production": {"content": [{"id": "stage", "name": "단계", "count": 30, "minutes_each": 1, "make_hours_each": 0.2}], "levels": [], "player_ability": {}, "art_style": "neon", "art_rationale": "레이저가 잘 보인다", "assets": [{"id": "turret", "name": "Laser_Turret", "kind": "prop", "pipeline": "2D", "description": "가운데 포탑", "priority": "should", "phase": "mvp", "hours_each": 5}],
                   "screens": [{"id": "main", "name": "전투", "purpose": "쏘고 강화한다", "shows": ["돈", "단계", "열", "업적"], "actions": ["강화", "부품 끼우기", "오버드라이브", "업적 받기"]}], "onboarding": ["바로 쏜다"], "sounds": [{"id": "overdrive_start", "event": "오버드라이브 시작", "kind": "sfx", "description": "짧고 강하게"}]},
    "plan": {"features": [feat("core", "기본 전투와 강화", ["beam", "growth", "parts"], "code", "prototype", 20), feat("save", "저장", ["save"], "code", "prototype", 6, ["core"]), feat("overdrive", "오버드라이브", ["overdrive"], "code", "prototype", 8, ["core"]), feat("milestones", "연구 업적", ["milestones"], "code", "prototype", 8, ["core"]), feat("test", "시험", ["beam"], "qa", "mvp", 10, ["overdrive"])],
             "risks": [{"id": "r1", "risk": "오버드라이브를 채우는 즉시 누르기만 할 수 있다", "probability": 3, "impact": 3, "early_sign": "대기 시간이 0에 가깝다", "mitigation": "보스 직전에 쓰는 이유를 만든다"}],
             "prototype": {"question": "터뜨릴 순간을 고르는 것이 재미있나", "build": ["오버드라이브"], "variants": ["자동", "수동"], "measure": ["다시 하고 싶은지"], "max_days": 5}, "monetization": [{"model": "premium", "fit": 4, "why": "단순하다", "effect_on_balance": "없음", "running_cost": "낮음", "chosen": True}]},
}
(HERE / "laser_idle").mkdir(exist_ok=True)
(HERE / "laser_idle" / "game_spec.json").write_text(json.dumps(spec, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
