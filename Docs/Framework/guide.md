# Framework 안내

| 모듈 | 내용 |
|---|---|
| foundation | 상태 머신, 이벤트, 쿨다운, 풀, 시드 난수, 가중치 표, 능력치, ServiceHost |
| progression | 큰 수, 재화·강화·스테이지·오프라인·환생 (Design Studio 공식과 일치 시험) |
| combat | 체력·피해·상태·스킬·보스 패턴·투사체·슬로모션 |
| gameplay | 2D 플랫포머, 3인칭 이동, 카메라, 입력, 상호작용 |
| inventory | 아이템·가방·장착·시너지·제작·드롭 |
| persistence | 버전·백업·원자적 저장 |
| ai | Utility 선택, 시야, 추적, 웨이브, 난이도 |
| goals | 업적·퀘스트·목표 (에이전트가 만든 코드를 학습 절차로 승격) |
| runs | 로그라이트 런, 방 선택, 증강 드래프트, 생성 퀘스트 |
| feedback | 화면 플래시, 머티리얼 펄스, VFX 풀, 궤적 미리보기 |
| net | Netcode 세션·승인·재접속, 예측 이동, 서버 체력, 매치 흐름, 지연 보상용 기록 |
| tools | Editor 자동화: 씬 조립, 빌드, 에셋·레벨 통합, 측정 |

설치: `devstudio framework install`. 의존성은 자동으로 따라온다. 검증: `devstudio framework verify`.
`feedback`은 Dissolve/Outline 셰이더, Post Process 제어를 제공하지 않는다. 카메라 충격은 `gameplay`의 `CameraRig.Shake`, 슬로모션은 `combat`의 `TimeControl`이다.
`net`은 인터넷 중계, 로비 검색, 충돌을 포함한 물리 예측을 제공하지 않는다.
