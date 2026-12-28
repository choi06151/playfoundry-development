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
devstudio level integrate --project my_ue --level chapel_shrine --quality scan
devstudio prototype build --spec <game_spec.json> --project my_ue --engine unreal --level chapel_shrine --level-quality scan --systems
```

`--level`에는 맵이 아니라 World Studio의 배치 이름(`Templates/Scenes`)이나 배치 파일 경로를 준다. 실제 돌과 식물을 스캔한 CC0 재질을 내려받아 Blender로 장면을 만들고, 바람·물·안개·구름 그림자가 움직이는 레벨로 가져온다. 같은 배치를 다시 넣으면 그 레벨을 새로 채운다.

- 배치와 테마를 새로 쓰는 방법, 아직 부족한 점은 World Studio의 `Docs/Guides/SCENES.md`에 있다.
- 스캔은 `Output/scans`에 한 번만 받는다(약 1GB). 다른 곳에 두려면 `DEVSTUDIO_SCANS`에 폴더를 적는다.
- `Output/<프로젝트>/CREDITS.md`에 스캔 출처가 생긴다. 게임과 함께 둔다.
- 지금 있는 배치는 폐허 성당 `chapel_shrine` 하나다. 길이 막히지 않는지는 검사하지 않는다.

Unreal에는 5.8, Visual Studio C++ 도구, 빌드 때 10GB 여유가 필요하다.
