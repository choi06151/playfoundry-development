---
name: character-controller
description: 2D 플랫포머와 3인칭 캐릭터 이동·카메라·입력. 플레이어 이동, 점프, 대쉬, 카메라가 필요할 때.
---

## 목적
2D 플랫포머와 3인칭 캐릭터 이동·카메라·입력.

## 적용 조건
플레이어 이동, 점프, 대쉬, 카메라가 필요할 때.

## 필요한 입력
이동 수치(속도, 점프 높이, 대쉬 거리)

## 실행 절차
1. `PlayerInputSource`로만 입력을 읽는다
2. 2D는 `PlatformerBody2D`, 3D는 `ThirdPersonBody`
3. `CameraRig` 모드를 고른다

## 구현 방법
접지는 `isGrounded`를 그대로 믿지 않고 coyote time을 둔다. 수직 이동은 이전·새 속도의 평균으로 적분해 프레임률과 무관하게 한다.

## 검증
- 점프 높이가 설정값과 일치 (20fps와 고프레임 모두)
- 서 있는 동안 매 프레임 접지

## 실패 사례
- 고프레임에서 점프 입력이 사라짐 → 접지 유예 누락
- 프레임률에 따라 점프 높이가 다름 → 명시적 오일러 적분

## 도구와 모듈
- 명령: test run
- 모듈: gameplay

## 시험 예
`StarterKits/Action3D/Assets/Game/Tests/PlayMode/ArenaPlayTests.cs`
