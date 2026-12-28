---
name: goals-quests
description: 업적·퀘스트·목표 추적과 보상. 업적, 미션, 튜토리얼 목표.
---

## 목적
업적·퀘스트·목표 추적과 보상.

## 적용 조건
업적, 미션, 튜토리얼 목표.

## 필요한 입력
GoalDef 목록

## 실행 절차
1. 게임 이벤트에서 `Add(metric)`
2. `TryClaim`으로 한 번만 보상
3. `Save`/`Load`

## 구현 방법
선행 조건은 `Requires`.

## 검증
- 보상 중복 수령 불가

## 실패 사례
- metric 이름 오타는 진행이 0으로 남는다

## 도구와 모듈
- 명령: test run
- 모듈: goals

## 시험 예
`Framework/Unity/com.aigamestudio.goals/Tests/Core/GoalTrackerTests.cs`
