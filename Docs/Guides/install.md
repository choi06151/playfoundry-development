# 설치

1. 필요: Windows, Unity 6000.3.22f1(+WebGL/Android 모듈은 선택), Python 3.12+ 와 uv. 선택: .NET SDK(빠른 시험), claude CLI(에이전트), Chrome/Edge(WebGL 확인), Unreal 5.8 + MSVC(Unreal 확장).
2. `uv sync`
3. `Config/studio.toml`에서 Unity 버전, Unreal 경로, 예산을 확인한다. 비밀값은 넣지 않는다.
4. `.venv\Scripts\devstudio doctor`
5. 시험: `.venv\Scripts\python -m pytest`, `dotnet test Tests\dotnet`, `.venv\Scripts\devstudio framework verify`
