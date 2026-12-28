---
name: debugging
description: 컴파일 오류·시험 실패 진단. 빌드나 시험이 실패할 때.
---

## 목적
컴파일 오류·시험 실패 진단.

## 적용 조건
빌드나 시험이 실패할 때.

## 필요한 입력
로그

## 실행 절차
1. `devstudio errors <project>`
2. `devstudio engine logs`
3. `devstudio knowledge troubleshoot <증상>`
4. 원인을 고치고 같은 시험을 다시 실행

## 구현 방법
수정 시도에는 종료 조건을 둔다. 두 번 실패하면 technical-director가 다시 본다.

## 검증
- 원래 실패가 재현되지 않음

## 실패 사례
- 로그의 첫 오류가 아닌 뒤의 연쇄 오류를 쫓는 것

## 도구와 모듈
- 명령: errors, knowledge
- 모듈: tools

## 시험 예
`Tests/python/test_agents.py`
