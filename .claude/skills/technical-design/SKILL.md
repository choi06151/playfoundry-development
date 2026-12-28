---
name: technical-design
description: 기획 명세를 구현 계획으로 바꾼다. Design Studio 명세를 받았을 때.
---

## 목적
기획 명세를 구현 계획으로 바꾼다.

## 적용 조건
Design Studio 명세를 받았을 때.

## 필요한 입력
game_spec.json

## 실행 절차
1. `devstudio design import`
2. `devstudio design technical <spec> <project>`
3. `devstudio plan generate`
4. 모듈 검색 후 없는 것만 새로 작성

## 구현 방법
기획 규칙을 임의로 바꾸지 않는다. 결정이 필요하면 보고한다.

## 검증
- 모든 시스템에 인수 조건과 시험

## 실패 사례
- 명세에 없는 규칙을 지어내는 것

## 도구와 모듈
- 명령: design, plan, framework search
- 모듈: 전체

## 시험 예
`Tests/specs/laser_idle/game_spec.json`
