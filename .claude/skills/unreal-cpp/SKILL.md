---
name: unreal-cpp
description: Unreal C++ 확장: 컴파일, 레벨, 자동 시험. Unreal 프로토타입.
---

## 목적
Unreal C++ 확장: 컴파일, 레벨, 자동 시험.

## 적용 조건
Unreal 프로토타입.

## 필요한 입력
UnrealAction3D 키트

## 실행 절차
1. `devstudio.engines.unreal.create` → `compile_project` → `run_python(make_arena.py)` → `run_tests`
2. 영문이 아닌 경로는 junction으로 빌드한다

## 구현 방법
기획에서의 자동 구현은 Unity만 지원한다.

## 검증
- Automation 4/4

## 실패 사례
- 컨트롤러 없는 캐릭터는 `SetDefaultMovementMode` 필요
- 등록되지 않은 컴포넌트에 `TickComponent` 호출 시 assert
- 스크립트 인자의 `\u`는 유니코드 이스케이프로 읽힌다

## 도구와 모듈
- 명령: Python API
- 모듈: AIGSFoundation

## 시험 예
`Framework/Unreal/AIGSFoundation`
