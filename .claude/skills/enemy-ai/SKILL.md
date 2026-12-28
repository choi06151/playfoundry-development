---
name: enemy-ai
description: 적 상태, 시야, 추적, 웨이브. 적 행동과 웨이브가 필요할 때.
---

## 목적
적 상태, 시야, 추적, 웨이브.

## 적용 조건
적 행동과 웨이브가 필요할 때.

## 필요한 입력
적 종류와 위협값

## 실행 절차
1. 단순 행동은 `StateMachine`, 선택형은 `UtilitySelector`
2. 감지는 `Vision`, 이동은 `ChaseMover`
3. 웨이브는 `WaveDirector` + 시드 `Rng`

## 구현 방법
많은 적은 `ThinkScheduler`로 프레임당 판단 수를 제한하고 `GameObjectPool`을 쓴다.

## 검증
- 같은 시드에서 같은 웨이브
- MaxAlive 준수

## 실패 사례
- 사망 보고(`Died`) 누락 시 웨이브가 끝나지 않는다

## 도구와 모듈
- 명령: test run, profile
- 모듈: ai, foundation

## 시험 예
`Framework/Unity/com.aigamestudio.ai/Tests`
