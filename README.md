# AI Game Development Studio

> [PlayFoundry](https://github.com/choi06151/playfoundry)를 이루는 11개 스튜디오 중 하나입니다. 전체를 한 번에 설치하는 방법과 사용법은 [그곳](https://github.com/choi06151/playfoundry)에서 시작하세요.

게임 기획 명세를 실제로 실행·시험할 수 있는 Unity 또는 Unreal 게임으로 만들고, 검증된 부분을 다음 게임에 다시 쓰는 Studio다. 기획이 정해지면 어느 엔진이 맞는지 근거와 함께 추천한다. 에이전트의 기능 구현, UI·소리 통합은 Unity만 된다. [엔진 고르기](Docs/Guides/engines.md)

기능별 검증 수준과 남은 일은 [Docs/STATUS.md](Docs/STATUS.md)에 있다.

## 빠른 시작

```powershell
uv sync
.venv\Scripts\devstudio doctor
.venv\Scripts\devstudio starterkit list
.venv\Scripts\devstudio starterkit create --help
.venv\Scripts\devstudio serve      # http://127.0.0.1:8750 대시보드
```

## 문서

- [설치](Docs/Guides/install.md) · [엔진 고르기](Docs/Guides/engines.md) · [개발자 안내](Docs/Guides/developer.md) · [씬 명세](Docs/Guides/scene-spec.md) · [문제 해결](Docs/Guides/troubleshooting.md)
- [구조와 결정](Docs/Architecture/decisions.md)
- [Framework 안내](Docs/Framework/guide.md) · [라이선스](Docs/Framework/licenses.md)
- [Studio 연동](Docs/Integration/studios.md)
- [환경과 도구 조사](Docs/Research/environment.md)

## 라이선스

[MIT](LICENSE). 자유롭게 쓰고 고치고 팔 수 있습니다. 함께 들어 있는 다른 사람의 폰트, 소리, 코드는 각자의 라이선스를 따릅니다.
