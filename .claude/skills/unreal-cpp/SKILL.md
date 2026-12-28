---
name: unreal-cpp
description: Unreal C++ 게임: 엔진 추천, 키트 생성, 맵, 자동 시험, Windows 빌드와 실행. Unreal 프로젝트를 만들거나 고칠 때.
---

## 목적
Unreal C++ 게임을 만들고 시험하고 빌드한다.

## 적용 조건
`engine recommend`가 Unreal을 권하거나 사용자가 Unreal을 정했을 때.

## 필요한 입력
UnrealAction3D 키트

## 실행 절차
1. `engine recommend --spec` 결과를 사용자에게 보여 준다. `needs_decision`이면 사용자가 정한다
2. `prototype build --spec ... --project ... --level ... --systems`(빈 값) 또는 `starterkit create --kit unreal_action3d`
3. C++을 고친 뒤 `compile` → `errors` → `test run` → `build`
4. 영문이 아닌 경로는 junction으로 빌드한다

## 구현 방법
에이전트의 기능 자동 구현은 Unity만 지원한다. `not_implemented`에 나온 시스템을 구현된 것으로 말하지 않는다.

## 검증
- Automation 7/7, Windows Shipping 빌드와 실행 화면

## 실패 사례
- 컨트롤러 없는 캐릭터는 `SetDefaultMovementMode` 필요
- 등록되지 않은 컴포넌트에 `TickComponent` 호출 시 assert
- 스크립트 인자의 `\u`는 유니코드 이스케이프로 읽힌다

## 도구와 모듈
- 명령: `engine`, `starterkit`, `level integrate`, `compile`, `errors`, `test run`, `build`, `engine run`
- 모듈: AIGSFoundation

## 시험 예
`Framework/Unreal/AIGSFoundation`
