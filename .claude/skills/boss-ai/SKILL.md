---
name: boss-ai
description: 패턴·예고·페이즈가 있는 보스. 보스전.
---

## 목적
패턴·예고·페이즈가 있는 보스.

## 적용 조건
보스전.

## 필요한 입력
boss.json (페이즈, 패턴, 예고 시간)

## 실행 절차
1. `BossDef`를 데이터로 작성하고 `Validate()`
2. `BossBrain`의 TelegraphStarted/AttackStarted에 연출과 판정을 연결
3. 새 공격 종류는 `BossActor.Begin`에 case 하나

## 구현 방법
예고 시간이 0.35초 미만이면 거절한다.

## 검증
- 페이즈 전환
- 예고 후에만 피해

## 실패 사례
- 예고 표시와 실제 판정 범위가 다르면 불공정하다

## 도구와 모듈
- 명령: test run
- 모듈: combat

## 시험 예
`StarterKits/Action2D/Assets/Game/Tests/PlayMode/ActionPlayTests.cs`
