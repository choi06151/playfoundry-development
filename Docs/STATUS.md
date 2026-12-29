# 기능별 검증 상태 (2026-12-28)

Fully Verified: 실제 엔진/도구에서 시험했고 게임에서 사용까지 확인. Partially: 일부만 실제 확인. Untested: 구현만. Mock: 대본·가짜 엔진 시험. Blocked: 환경 때문에 불가. Not Implemented.

## 시험 결과
- `framework verify`: Unity EditMode+PlayMode 145/145, dotnet 184/184
- Python 120/120 (에이전트 흐름 시험은 대본 응답 + 가짜 엔진 = Mock)
- 키트 PlayMode: Action2D 8/8, Action3D 9/9, Incremental 6/6, Roguelite 8/8, PhysicsIncremental 5/5. 화면과 소리(Action3D는 맵도)를 넣은 사본: Action3D 9/9, Incremental 6/6, Roguelite 8/8, Action2D 8/8, PhysicsIncremental 5/5
- Unreal 5.8.4 Automation 7/7

## Framework 모듈
| 모듈 | 상태 |
|---|---|
| foundation, progression, combat, gameplay, inventory, persistence, ai, goals, runs, feedback | Fully Verified |
| net | Partially: 같은 컴퓨터·한 프로세스의 호스트+클라이언트 실접속 시험. 별도 기기/지연 환경, 게임 키트 적용 없음 |
| tools | Partially: 자체 EditMode 시험 (실제 빌드·조립에 계속 사용) |
| AIGSFoundation (Unreal) | Partially |

## 기능
| 기능 | 상태 | 근거·한계 |
|---|---|---|
| Unity 프로젝트 생성·분석·씬 조립·컴파일·시험 | Fully Verified | 실제 6000.3.22f1 배치 모드 |
| Windows 빌드와 실행 화면 | Fully Verified | kit_action2d/3d, laser_lab, roguelite |
| WebGL 빌드·브라우저 실행·저장 | Fully Verified | incremental (17.3MB, 새로고침 후 저장 유지) |
| Android 빌드 | Partially | incremental APK 36.7MB 생성(영문 junction 경유). 기기·에뮬레이터에서 실행하지 않음 |
| iOS 빌드 | Blocked | macOS/Xcode/서명 필요 |
| 기획 → 구현 다중 에이전트 파이프라인 | Partially | 실제 실행 1회(laser_lab: 2개 시스템, 시험 25/25, 독립 리뷰 승인, Windows 빌드). 입력은 시험용 명세(TEST DATA). 리뷰 지적 1건 남음(4:3에서 업적 패널이 체력바와 겹침) |
| 작업 재개(job resume) | Mock | 실제 실행의 재개는 해 보지 않음 |
| 학습 절차(등록→별도 검증→승격) | Fully Verified | goals 모듈 |
| 지식 검색·등록 | Fully Verified | 30개 항목 |
| CLI | Fully Verified | |
| REST·대시보드 | Partially | 10개 화면 렌더링 확인, 마지막 문구 수정 후 재촬영 안 함 |
| MCP 서버 | Partially | Python 시험. 외부 MCP 클라이언트 연결 시험 없음 |
| Studio Core 연동 | Partially | 격리 작업 공간에서 확인. 사용자 Core에는 등록하지 않음 |
| Design 연동 | Partially | 스키마·수치 parity. 실제 완성 기획 없음 |
| Art / World 연동 | Partially | 에셋 1종, 맵 1종 확인 |
| UI·Audio 연동 | Partially | `signals` 모듈, `ui integrate`, `audio integrate`. 키트 5종 모두에 화면과 소리를 넣고 PlayMode 시험, Windows 빌드, 실행 화면을 확인했다. 실제 스피커로 듣는 확인은 하지 않았다 |
| QA·Marketing 연동 | Not Implemented | 빌드 폴더를 넘기는 것까지. QA가 찾은 문제를 받아 고치는 기능은 없다 |
| 성능 측정 | Partially | kit_action3d: p95 4.27ms, GC 333B/frame, 84 draw calls (이 PC 1회) |
| 엔진 추천(`engine recommend`) | Partially | 고정 규칙. 점수는 경험 규칙이며 실제 출시작으로 맞춰 보지 않았다. 시험용 기획만 사용 |
| Unreal 게임 제작 | Partially | 기획(시험용) → 키트 생성 → World 맵(AAA_Cathedral) → Automation 7/7 → Windows Shipping 빌드(691MB, 104초) → 실행 화면 1회(약 184 FPS, 이 PC, 1280x720) 확인. 기획 시스템의 C++ 구현, UI·소리·Art 통합, Web·모바일 빌드 없음. 캐릭터는 임시 도형 |
| Unreal 고품질 배경 | Partially | `--level-quality high`로 빈 프로젝트에서 생성 → Blender → 가져오기(인스턴스 16,338개, 화면 삼각형 약 2,870만) → Automation 7/7 → Shipping 빌드(802MB) → 실행까지 한 번에 확인. 1920x1080 고정 카메라 5곳 131~140 FPS(RTX 4070 SUPER). 성당 `boss_arena` 한 크기만 된다 |
| Unreal 스캔 배경 | Partially | `--level-quality scan`으로 빈 프로젝트에서 생성 → Blender → 가져오기(인스턴스 17,247개, 화면 삼각형 약 9,240만) → Automation 7/7 → Shipping 빌드(1.69GB) → 실행(1280x720 약 116 FPS, RTX 4070 SUPER)까지 한 번에 확인. 이때 스캔과 돌 쌓기 결과는 미리 받아 둔 것을 썼다. 다른 장소 두 장면(눈, 비와 카메라 후보정)도 2026-12-29에 생성 → Automation 7/7 → Shipping 빌드(1.9GB) → 실행(1280x720 약 65 FPS, RTX 4060 Laptop)까지 확인했다. 눈 장면의 마지막 모습은 에디터 실행만 했고 빌드는 그 전 판으로 했다. 확인에 쓴 장면들은 저장소에 넣지 않았다. 만드는 방법만 들어 있다. 길 막힘 검사 없음 |
| 한 문장으로 배경 만들기 | Partially | `scene make`. 반복, 채점, 되돌리기, 예산, 이어하기는 대본 답으로 시험했다. 화면 촬영은 실제 Unreal 레벨에서, 그림 전달은 실제 `claude` 프로그램과 가짜 서버로 확인했다. **진짜 AI가 새 배경을 끝까지 만든 기록은 아직 없다.** 결과의 품질은 모른다 |

## 시험 게임 (§44)
A Incremental Laser: Fully (laser_lab 일부는 에이전트 구현) · B Physics Web: Fully (WebGL 17.7MB, 헤드리스 Chrome에서 탭·보상·새로고침 후 저장 확인, 60fps는 실기기 성능 아님) · C 2D Boss Rush: Fully (타임슬로우·피격 연출 포함, Animator 애니메이션 없음) · D 3D Action: Partially (애니메이션은 임시 도형) · E Roguelite: Fully · F Cross-Studio: Partially (Design 실제 기획, Core를 통한 빌드 없음) · G Unreal: Partially

## 알려진 문제
- 물리 키트 보드의 9개짜리 줄에서 끝 핀이 오른쪽 벽에 반쯤 겹쳐 보인다.
- 영문이 아닌 경로에서는 Android·Unreal 빌드를 위해 `%LOCALAPPDATA%\AIGameStudio` 아래에 junction을 만든다.
- C: 드라이브 여유가 작아 여러 Unity 프로젝트를 동시에 유지하기 어렵다.
- Unreal 프로젝트는 하나에 약 6GB를 쓴다. `project clean`으로 다시 만들 수 있는 폴더를 지운다.
- Unreal 키트의 적은 길찾기 없이 곧장 다가와 벽에 걸릴 수 있다.
- Unreal unreal-mcp 서버는 연결되지 않았다.
- 모든 화면·에셋은 임시이며 애니메이션 클립이 없다.
- Skill은 18개만 있다. §8의 Addressables, Shader Graph, Animation, UI Toolkit, GAS, Niagara, Replication, Voxel, Puzzle, Mobile 등은 없다.
- 대규모 Unity 프로젝트 분석, 장시간 플레이, 실제 게임패드·터치 입력은 시험하지 않았다.

## 다음 단계
Android 기기 실행, net을 쓰는 협동 키트와 지연 환경 시험, Animator 통합, Unreal C++ 에이전트 구현, 성당 외의 Unreal 고품질 맵, 실제 Design 기획으로 전체 파이프라인 재실행.
