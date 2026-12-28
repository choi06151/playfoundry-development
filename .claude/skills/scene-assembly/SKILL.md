---
name: scene-assembly
description: 씬 명세(JSON)로 씬을 조립한다. 씬 객체·프리팹·컴포넌트를 추가하거나 바꿀 때.
---

## 목적
씬 명세(JSON)로 씬을 조립한다.

## 적용 조건
씬 객체·프리팹·컴포넌트를 추가하거나 바꿀 때.

## 필요한 입력
Specs/<name>.scene.json

## 실행 절차
1. 기존 명세를 읽고 id를 유지한 채 수정한다
2. `devstudio scene assemble <project>`
3. `devstudio scene structure`로 결과를 확인한다

## 구현 방법
객체 참조는 `@id:Component`. 같은 명세를 다시 조립해도 결과가 같고, 손으로 만든 객체는 남는다.

## 검증
- 조립 오류 0
- PlayMode 시험 통과

## 실패 사례
- 없는 필드·에셋·레이어를 쓰면 조립이 이름을 알려 주며 실패한다

## 도구와 모듈
- 명령: scene
- 모듈: tools

## 시험 예
`StarterKits/Action2D/Specs/action2d.scene.json`
