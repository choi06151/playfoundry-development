# 엔진 고르기: Unity와 Unreal

```powershell
devstudio engine recommend --spec <game_spec.json>
devstudio prototype build --spec <game_spec.json> --project my_game                              # 엔진 자동
devstudio prototype build --spec <game_spec.json> --project my_ue --engine unreal --level <맵> --systems
```

## 누가 정하나

1. `--engine unity|unreal`을 준 사용자
2. 기획의 `target_engine`
3. 아래 규칙. 점수 차가 2점보다 작으면 `ENGINE_DECISION_NEEDED`로 멈추고 묻는다

1, 2번이 규칙과 다르면 그대로 따르고 `warnings`에 차이를 적는다.

## 규칙

| Unity | 점 | Unreal | 점 |
|---|---|---|---|
| 웹 플랫폼(Unreal은 불가) | 5 | 사실적·시네마틱·AAA 화풍 | 5 |
| 픽셀아트, 2D가 더 많음 | 5 | 3인칭·1인칭 3D 맵 | 3 |
| 모바일 | 3 | 소울라이크·슈터·호러 등 3D 장르 | 2 |
| 방치형·퍼즐·캐주얼 | 3 | 던전·보스·전투 맵 | 1 |
| 성장 시뮬레이션, 단순한 화풍, 복셀·지형 맵, 12인주 이하 | 각 2 | 5명 이상 | 1 |

"실사가 아닌"처럼 부정한 말은 세지 않는다. 규칙은 `src/devstudio/pipeline/engine_choice.py`에 있다.

## 할 수 있는 일

| 작업 | Unity | Unreal |
|---|---|---|
| 키트로 생성, 컴파일, 자동 시험, Windows 빌드, 실행 | O | O |
| World Studio 맵 | O | O (새 레벨이 시작 맵이 된다. 박스 형태, 고품질 성당, 스캔 배경) |
| 기획 시스템의 에이전트 구현 | O | X |
| UI·소리·Art Studio 통합, 성능 측정, 정적 리뷰 | O | X |
| Web, Android | O | X |

## 고품질 배경 (Unreal)

```powershell
devstudio level integrate --project my_ue --level AAA_Cathedral --quality high
devstudio prototype build --spec <game_spec.json> --project my_ue --engine unreal --level AAA_Cathedral --level-quality high --systems
```

Blender로 고밀도 모델을 만들고 길이 막히지 않는지 검사한 뒤, 박스 레벨 위에 Nanite 모델·재질·조명을 입힌다. 박스는 보이지 않는 충돌체로 남는다.

- Blender 5.x가 필요하다. 자동으로 찾지 못하면 `Config/studio.toml`의 `[blender] path`에 적는다.
- 지금은 `boss_arena` 맵의 성당 하나, 정해진 크기(x 2..37, z 2..90)에만 맞는다. 다른 맵은 `LEVEL_UNSUITABLE`로 거절한다.
- 배경만 바뀐다. 플레이어와 적은 키트의 임시 도형이다.
- 하드웨어 레이트레이싱을 쓰므로 그래픽카드 성능에 크게 좌우된다.

## 스캔 배경 (Unreal)

```powershell
devstudio level integrate --project my_ue --level my_place --quality scan
devstudio prototype build --spec <game_spec.json> --project my_ue --engine unreal --level my_place --level-quality scan --systems
```

`--level`에는 맵이 아니라 프로젝트의 배치 이름(`Specs/Scenes/<이름>.json`, 테마는 `Specs/Themes`)이나 배치 파일 경로를 준다. 실제 돌과 식물을 스캔한 CC0 재질을 내려받아 Blender로 장면을 만들고, 바람·물·안개·구름 그림자가 움직이는 레벨로 가져온다. 같은 배치를 다시 넣으면 그 레벨을 새로 채운다.

- 배치와 테마를 새로 쓰는 방법, 아직 부족한 점은 World Studio의 `Docs/Guides/SCENES.md`에 있다.
- 스캔은 `Output/scans`에 한 번만 받는다(배경 하나에 약 1GB). 다른 곳에 두려면 `DEVSTUDIO_SCANS`에 폴더를 적는다.
- `Output/<프로젝트>/CREDITS.md`에 스캔 출처가 생긴다. 게임과 함께 둔다.
- 완성된 배치는 들어 있지 않다. 안내서의 품질 기준과 부품 견본을 보고 새로 쓰거나 아래 명령으로 만든다. 길이 막히지 않는지는 검사하지 않는다.

### 한 문장으로 새 배경 만들기

```powershell
devstudio scene make --project my_abbey --brief "비 온 뒤의 무너진 수도원, 해 질 녘" --background
devstudio job status <작업 번호>
```

1. `scene-artist`가 먼저 계획(주인공, 빛, 앞·중간·뒤, 중간 크기의 것, 사연)을 세우고, World Studio의 안내서와 스캔 목록으로 배치와 테마를 쓴다. 안내서의 **품질 기준, 빛의 출발점, 카메라 값**이 장소마다 같은 수준을 내게 하는 부분이다. 목록에 없는 스캔, 잘못된 값, 부품 견본을 그대로 옮긴 것은 제작 전에 거절한다. 빈 벽이나 시선 둘 곳이 없는 화면처럼 약해 보일 곳은 첫 제작 전에 한 번 조언하고 고칠 기회를 준다.
2. 초안을 Blender와 Unreal로 만들고 실행해서 여러 시점의 화면을 찍는다. 화면에서 어두운 곳이 허옇게 떴는지, 빛이 평평한지, 가장 밝은 곳이 따뜻한지, 움직임이 있는지를 숫자로 잰다.
3. 다른 모델을 쓰는 `art-critic`이 화면과 잰 숫자를 보고 8가지를 0~10점으로 매기고 고칠 점을 적는다. 여덟째 `impact`는 멈춰 서서 보게 되는지다. 총점은 평균이지만 가장 낮은 항목보다 2점 넘게 높을 수 없고, 치명적인 문제가 있으면 6점을 넘지 못한다.
4. `scene-artist`가 평가, 잰 숫자, 남은 조언을 보고 고친다. `--target`(기본 8점)에 닿거나 `--rounds`(기본 3회)를 채우면 끝난다. 나빠진 회차는 버리고 가장 좋은 것을 이어서 고친다.
5. 가장 좋은 것을 완성 품질로 다시 만들고 Windows 게임으로 빌드해 실행한다(`--no-build`면 빌드하지 않는다).

- 프로젝트가 없으면 새로 만든다. 결과는 `Output/<프로젝트>/scene/<작업>/result.json`, 배치와 테마는 프로젝트의 `Specs/Scenes`, `Specs/Themes`에 남는다.
- 로그인한 Claude 계정의 사용량을 쓴다. 한도는 `--max-calls`, `--max-usd`(정가 기준)로 정한다. 시간 한도는 `Config/studio.toml`의 `scene_max_seconds`(기본 4시간)이고 새 AI 호출을 막을 뿐 진행 중인 제작을 끊지는 않는다. 멈춘 작업은 `devstudio job resume <작업 번호>`로 잇는다.
- 점수는 AI의 판단이다. 완성 화면은 사람이 직접 본다. 부품이 없어 만들지 못한 모양은 결과의 `unmet`에 적힌다. 중요한 모양이면 World Studio에 그 모양을 만드는 코드를 더하고 다시 돌린다. 방법은 `SCENES.md`에 있다.
- 부품은 돌과 폐허, 자연에 맞춰져 있다. 현대 도시, 실내 가구, 기계 같은 장소는 아직 부품이 없다. 캐릭터는 만들지 않는다.

Unreal에는 5.8, Visual Studio C++ 도구, 빌드 때 10GB 여유가 필요하다.
