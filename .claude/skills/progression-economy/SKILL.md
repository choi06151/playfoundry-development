---
name: progression-economy
description: 재화·강화·스테이지·오프라인 보상·환생 (방치/인크리멘탈). 수치 성장이 핵심인 게임.
---

## 목적
재화·강화·스테이지·오프라인 보상·환생 (방치/인크리멘탈).

## 적용 조건
수치 성장이 핵심인 게임.

## 필요한 입력
Design Studio `simulations.growth` JSON

## 실행 절차
1. JSON을 `GrowthJson.Read`로 읽어 `GrowthGame` 생성
2. 화면은 상태를 읽기만 한다
3. 오프라인 보상은 저장 시각 기준으로 한 번만

## 구현 방법
큰 수는 `BigNum`. 공식은 Design Studio 시뮬레이터와 일치해야 한다.

## 검증
- `dotnet test Tests/dotnet`의 parity 사례 일치
- 재시작 후 중복 지급 없음

## 실패 사례
- double 사용 시 후반 수치가 깨진다

## 도구와 모듈
- 명령: design import, test run
- 모듈: progression, persistence

## 시험 예
`Tests/dotnet/Parity/GrowthParityTests.cs`
