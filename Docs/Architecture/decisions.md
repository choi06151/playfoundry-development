# 구조와 결정

```
기획 명세(game_spec.json) → pipeline(spec→plan→implement→review→test→build)
                              │ agents(claude -p, 도구 없음, JSON 응답) → guard 검사 → Studio만 파일 기록
Framework/Unity/*  ← StarterKits ← Projects/*   → Output/*
ops.py 한 곳의 작업 목록 → CLI · REST · MCP · Core manifest
```

1. **모듈은 `Runtime/Core`(엔진 없음)와 `Runtime/Unity`로 나눈다.** 규칙은 `dotnet test`로 수 초에 확인하고 Unity에서도 같은 시험을 돌린다.
2. **데이터는 JSON, 싱글턴·전역 이벤트 버스 없음.** 게임을 바꾸는 가장 흔한 일이 데이터 수정이 되게 한다.
3. **씬은 JSON 명세에서 멱등하게 조립한다.** 손으로 만든 객체는 보존한다. 맵 통합 기록은 재조립 때 다시 적용한다.
4. **에이전트는 파일을 직접 쓰지 않는다.** 경로·크기·금지 API를 검사한 뒤 Studio가 쓴다. 작성자와 검토자는 다른 프로세스·모델이다.
5. **검증 상태는 실행 기록에서만 만든다.** 소스 해시가 바뀌면 `Needs Recheck`. 모듈 시험 통과 = Partially Verified, 그 모듈을 참조한 키트 PlayMode 통과 = Fully Verified.
6. **엔진은 사용자 > 기획의 `target_engine` > 고정 규칙 순으로 정한다.** 점수 차가 작으면 만들기 전에 사용자에게 묻는다. 같은 명령이 프로젝트의 엔진을 보고 갈라지고, 안 되는 작업은 `ENGINE_UNSUPPORTED`로 거절한다.
7. **배치 모드 Unity**를 쓴다. MCP 서버에 의존하지 않는다.
8. **네트워크는 선택 모듈**이다. 설치하지 않은 프로젝트에는 Netcode 의존성이 없다.
