# 개발자 안내

## 작업 흐름
`project` → `framework search/install` → `scene assemble` → `compile` → `review` → `test run` → `build` → `engine run` → `profile`.
`devstudio <그룹> --help`로 명령을 확인한다. 같은 작업이 REST·MCP·Core에서도 같은 이름과 입력이다(`src/devstudio/ops.py`).

## 기획에서 시제품까지
`devstudio design import` → `design technical` → `plan generate` → `prototype build`. 에이전트 실행은 로그인한 Claude 계정의 사용량이 들며 `[budget]` 한도에서 멈추고 상태를 저장한다(`job resume`).

## 안전 규칙
- Studio 밖의 프로젝트는 `--allow-external` 없이 수정하지 않는다. 먼저 Git 상태를 확인한다.
- 스토어 배포와 외부 업로드는 하지 않는다.
- 시험을 지우거나 기준을 낮춰 통과시키지 않는다.

## 재사용 지식
완성 코드를 `framework register` → `validate`(별도 프로젝트) → `promote` 순으로 올린다. 검증 전 지식은 candidate이며 에이전트에게 제공하지 않는다. 모델 가중치 학습은 하지 않는다.

## Studio Core 등록 (사용자가 직접)
`devstudio core manifest` 후 Core에서 `gamestudio studio register --manifest <이 폴더>\STUDIO_MANIFEST.json --root <이 폴더>`. Core의 `config/studios.yaml`은 이 Studio가 고치지 않았다.
