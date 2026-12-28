# 환경과 도구 조사 (2026-12 확인)

## 이 컴퓨터
Windows 11, i9-14900HX, RAM 32GB, RTX 4060 Laptop. C: 드라이브가 거의 가득 차 있어 엔진 작업 전 2.5GB 여유를 요구한다.
Unity 6000.3.22f1 (Windows, WebGL, Android 모듈; iOS 없음, Personal), Unreal 5.8.4, MSVC 14.52, .NET SDK 10, uv, Node, claude CLI, Chrome, Edge.

## 엔진 연결 방식 비교 (Unity)
| 방식 | 라이선스/조건 | 판단 |
|---|---|---|
| Unity 공식 MCP (AI Assistant 패키지) | open beta, Unity Cloud 프로젝트와 Unity AI 구독/체험 필요 ([문서](https://docs.unity3d.com/Packages/com.unity.ai.assistant@2.0/manual/unity-mcp-overview.html)) | 요구 조건 때문에 채택하지 않음 |
| CoplayDev/unity-mcp | MIT | 편집기를 열어 둔 대화형 작업에 적합. 의존성으로 넣지 않음 |
| IvanMurzak/Unity-MCP | Apache-2.0 | 〃 |
| CoderGamester/mcp-unity | MIT | 〃 |
| **배치 모드 + 자체 Editor 패키지(tools)** | 추가 조건 없음 | **채택**: 헤드리스, 재현 가능, 결과가 파일로 남음 |

## Unreal
Epic의 Unreal MCP는 Experimental ([문서](https://dev.epicgames.com/documentation/unreal-engine/unreal-mcp-in-unreal-editor)). IvanMurzak/Unreal-MCP는 Apache-2.0. 이 Studio는 `Build.bat`, editor Python, Automation 시험을 명령줄로 직접 실행한다. 이 컴퓨터의 `unreal-mcp` 서버는 연결되지 않았다(ECONNREFUSED).

## 의존성 주입·비동기 라이브러리
VContainer, UniTask, R3, Extenject는 모두 MIT이지만 넣지 않았다. 작은 `ServiceHost`와 Unity 6 `Awaitable`로 충분했고, 프로젝트가 필요하면 추가할 수 있다.

## 네트워크 솔루션
| 솔루션 | 라이선스 | 비고 |
|---|---|---|
| Netcode for GameObjects 2.13.1 | Unity Companion License | **채택**: 에디터에 포함, 추가 소스 없이 설치 |
| Mirror | MIT | 커뮤니티 유지, 외부 소스 필요 |
| FishNet | 자체 라이선스 | 예측 기능이 강함, 별도 라이선스 검토 필요 |

비교는 문서와 배포 조건 기준이며 성능 측정 비교는 하지 않았다. 인터넷 중계/NAT 통과(Relay 등)는 외부 서비스라 구현하지 않았다.
