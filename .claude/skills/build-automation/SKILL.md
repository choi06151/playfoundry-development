---
name: build-automation
description: 플랫폼 빌드와 실행 확인. 배포 가능한 산출물이 필요할 때.
---

## 목적
플랫폼 빌드와 실행 확인.

## 적용 조건
배포 가능한 산출물이 필요할 때.

## 필요한 입력
프로젝트, 플랫폼

## 실행 절차
1. `devstudio build <project> --platform windows|webgl|android`
2. `devstudio engine run`으로 실행·화면 확인

## 구현 방법
IL2CPP 코드 제거에 대비해 `link.xml`로 JSON 대상 타입을 보존한다.

## 검증
- 빌드 결과 존재, 실행 후 화면 캡처

## 실패 사례
- iOS는 macOS/Xcode가 없어 Blocked
- 외부 배포는 하지 않는다

## 도구와 모듈
- 명령: build, engine run
- 모듈: tools

## 시험 예
`devstudio build`
