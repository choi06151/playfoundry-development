---
name: performance
description: 실행 중 측정과 최적화. 프레임·할당·드로우콜이 문제일 때.
---

## 목적
실행 중 측정과 최적화.

## 적용 조건
프레임·할당·드로우콜이 문제일 때.

## 필요한 입력
프로젝트

## 실행 절차
1. `devstudio profile <project>`
2. `devstudio optimize <project>`
3. 가장 큰 항목 하나를 고치고 다시 측정

## 구현 방법
측정 없이 최적화하지 않는다.

## 검증
- p95 프레임 시간과 프레임당 GC 비교

## 실패 사례
- Editor 수치를 빌드 수치로 보고하는 것

## 도구와 모듈
- 명령: profile
- 모듈: tools, foundation

## 시험 예
`devstudio profile`
