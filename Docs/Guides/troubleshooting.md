# 문제 해결

`devstudio knowledge troubleshoot --help`, `devstudio errors`, `devstudio engine logs`를 먼저 본다.

| 증상 | 원인과 해결 |
|---|---|
| 여유 공간 부족으로 거절 | `devstudio project clean --project <id>` (Library 등 재생성 가능한 폴더만 삭제) |
| Unreal C1083 (PCH) | 한글 경로. Studio는 `%LOCALAPPDATA%\AIGameStudio\ue`의 junction으로 빌드한다 |
| CharacterController 점프가 가끔 안 됨 | 접지 유예(coyote time) |
| WebGL에서 저장이 안 남음 | `UnitySaves` 사용, 포커스 상실 때 저장 |
| IL2CPP에서 JSON 필드가 비어 있음 | `link.xml`에 대상 어셈블리 보존 |
| Android `Invalid project path` | 한글 경로. Studio가 `%LOCALAPPDATA%\AIGameStudio\unity\studio` junction으로 빌드한다 |
| CS0012 NetworkEndpoint | asmdef에 `Unity.Networking.Transport` 참조 |
