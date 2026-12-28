---
name: combat-system
description: 체력·피해·상태 이상·스킬·히트 피드백. 피해를 주고받는 게임.
---

## 목적
체력·피해·상태 이상·스킬·히트 피드백.

## 적용 조건
피해를 주고받는 게임.

## 필요한 입력
캐릭터 수치, 스킬 데이터

## 실행 절차
1. `Damageable`에 팀과 체력을 설정
2. 공격은 `HitArea` 또는 `Projectile`
3. `SkillRunner`로 선딜·후딜·쿨다운
4. `HitFlash`, `TimeControl`로 피드백

## 구현 방법
한 번의 휘두름은 대상당 한 번만 맞힌다. `Time.timeScale`은 `TimeControl`만 바꾼다.

## 검증
- 공격당 피격 1회
- 무적 시간 중 피해 무시

## 실패 사례
- 여러 곳에서 timeScale을 바꾸면 슬로모션이 풀리지 않는다

## 도구와 모듈
- 명령: test run
- 모듈: combat

## 시험 예
`Framework/Unity/com.aigamestudio.combat/Tests/Core/CombatTests.cs`
