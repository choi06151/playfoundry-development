# Studio 연동

| Studio | 상태 |
|---|---|
| Core | 격리한 작업 공간에서 실제 등록, health, 작업 2개 Completed + 산출물 등록, 에이전트 작업은 WaitingForApproval 확인. 사용자의 Core 설정은 바꾸지 않았다 |
| Design | GameSpec 스키마 읽기, `simulations.growth` 수치 parity 시험. 완성된 실제 기획이 없어 시험용 명세(`Tests/specs/laser_idle`, TEST DATA)를 썼다 |
| Art | 패키지 가져오기(Stylized_Sword 확인) |
| World | 맵 JSON 통합(Combat_Arena). 받는 키트는 `kit.json`의 `accepts.world_map`이 있는 것뿐이고 지금은 Action3D(Unity)와 UnrealAction3D(Unreal, World Studio의 가져오기 도구를 실행)다 |
| UI | `ui integrate`: UI Studio의 화면이 키트의 임시 화면을 대신한다. 값, 버튼, 화면 전환은 `signals` 모듈로 이어진다. HUD에서 게임에 없는 값의 칸은 빼고, 기술 칸에는 그 게임의 실제 조작 키를 적는다. 남은 차이는 `warnings`에 이름이 나온다 |
| Audio | `audio integrate`: Audio Studio의 빌드를 게임의 사건 이름과 맞춰 넣는다. 맞는 소리가 없으면 `warnings`, 비슷한 것으로 대신했으면 `substitutes`에 남는다 |
| QA, Marketing, Orchestrator | 이 Studio가 직접 부르지 않는다. 빌드는 Core에 등록되어 전달된다 |

다른 Studio의 파일은 읽기만 한다. Core 연동 진입점: `devstudio core manifest`, `devstudio core job`.

## 화면과 소리를 받는 방법

게임은 상태, 사건, 명령을 `GameSignals`에 이름으로 알리고 누가 듣는지는 모른다. 게임이 쓰는 이름의 목록은 `Assets/Game/Data/signals.json`이고, `SignalsPlayTests`가 한 판을 돌려 목록과 실제가 같은지, 설치된 화면과 소리가 실제로 뜨고 재생됐는지 확인한다. 받은 것은 프로젝트에 복사되므로 다른 Studio가 없어도 게임을 열고 빌드할 수 있다.

다른 Studio의 사본을 쓰려면 `DEVSTUDIO_UI_ROOT`, `DEVSTUDIO_UI_PYTHON`(AUDIO, WORLD, DESIGN도 같다)을 준다.
