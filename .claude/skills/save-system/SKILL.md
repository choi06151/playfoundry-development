---
name: save-system
description: 버전·백업·원자적 저장. 진행을 저장하는 모든 게임.
---

## 목적
버전·백업·원자적 저장.

## 적용 조건
진행을 저장하는 모든 게임.

## 필요한 입력
저장 데이터 클래스, 버전

## 실행 절차
1. `UnitySaves.Create<T>(version)`
2. 형식 변경 시 `Migrate(from, step)`
3. `AutoSave`와 종료·포커스 상실 시 저장

## 구현 방법
WebGL은 종료 이벤트가 없어 포커스 상실 때 저장한다.

## 검증
- 손상 파일에서 백업 복구
- 쓰기 중 중단에도 이전 저장 유지

## 실패 사례
- 테스트가 사용자의 실제 저장을 건드리면 안 된다: `MemoryFiles` 주입

## 도구와 모듈
- 명령: test run
- 모듈: persistence

## 시험 예
`StarterKits/Incremental/Assets/Game/Tests/PlayMode/IncrementalPlayTests.cs`
