---
name: roguelite-procedural
description: 런 진행, 방 선택, 증강 드래프트, 생성 퀘스트. 한 판마다 조합이 달라지는 게임.
---

## 목적
런 진행, 방 선택, 증강 드래프트, 생성 퀘스트.

## 적용 조건
한 판마다 조합이 달라지는 게임.

## 필요한 입력
RunDef(route, draft, perks) JSON

## 실행 절차
1. `RunDirector`가 방 → 전투 → 증강 선택을 진행
2. 난수는 `Stream(purpose)`
3. 저장은 `Save()`, 재개는 생성자에 RunState

## 구현 방법
제안은 저장하지 않고 시드에서 다시 계산한다. 불러오기로 다시 뽑을 수 없다. 방 모양은 World Studio가 담당한다.

## 검증
- 같은 시드 같은 런
- 방 규칙을 여러 시드에서 확인

## 실패 사례
- 전부 보유해 제안이 없으면 선택 단계를 건너뛴다

## 도구와 모듈
- 명령: test run
- 모듈: runs, goals, foundation

## 시험 예
`Framework/Unity/com.aigamestudio.runs/Tests/Core/RunTests.cs`
