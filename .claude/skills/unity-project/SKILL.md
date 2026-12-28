---
name: unity-project
description: Unity 게임 프로젝트를 만들고 분석한다. 새 게임을 시작하거나 기존 Unity 프로젝트의 구조를 파악할 때.
---

## 목적
Unity 게임 프로젝트를 만들고 분석한다.

## 적용 조건
새 게임을 시작하거나 기존 Unity 프로젝트의 구조를 파악할 때.

## 필요한 입력
프로젝트 id, 2D/3D, 필요한 모듈

## 실행 절차
1. `devstudio doctor`로 엔진과 디스크를 확인한다
2. `devstudio project create` 또는 `devstudio starterkit create`
3. `devstudio project analyze`와 `structure`로 어셈블리·씬·의존성을 읽는다

## 구현 방법
어셈블리는 게임 코드(`Game`)와 프레임워크를 분리한다. 씬은 `Specs/*.scene.json`에서 조립한다.

## 검증
- `devstudio compile <project>` 오류 0
- 분석 결과에 순환 참조 없음

## 실패 사례
- 디스크 2.5GB 미만이면 엔진 작업을 거절한다: `devstudio project clean`
- Studio가 만들지 않은 프로젝트는 `--allow-external` 없이 수정하지 않는다

## 도구와 모듈
- 명령: project, scene, compile
- 모듈: tools

## 시험 예
`Tests/python/test_interfaces.py`
