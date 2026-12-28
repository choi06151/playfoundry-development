---
name: network-architecture
description: Netcode for GameObjects 기반 선택적 멀티플레이. 온라인 멀티플레이 요구가 있을 때만.
---

## 목적
Netcode for GameObjects 기반 선택적 멀티플레이.

## 적용 조건
온라인 멀티플레이 요구가 있을 때만.

## 필요한 입력
인원, 호스트 방식, 동기화 대상

## 실행 절차
1. 서버 권위를 기본으로 한다
2. `NetSession`으로 호스트/서버/클라이언트 시작
3. 이동 `PredictedMover`, 체력 `NetHealth`, 진행 `NetMatch`
4. 실제 연결 PlayMode 시험

## 구현 방법
클라이언트 입력은 검증하고 속도를 제한한다. 싱글플레이 프로젝트에는 설치하지 않는다. 인터넷 중계·NAT 통과·로비 서비스는 포함하지 않는다.

## 검증
- 호스트와 클라이언트 위치 일치
- 버전 불일치 거절, 재접속 시 같은 자리

## 실패 사례
- 서버 코드와 클라이언트 코드의 `Step`이 다르면 계속 보정된다

## 도구와 모듈
- 명령: test run
- 모듈: net

## 시험 예
`Framework/Unity/com.aigamestudio.net/Tests/Runtime/NetPlayTests.cs`
