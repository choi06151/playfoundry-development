---
name: inventory-equipment
description: 아이템, 장착 슬롯, 시너지, 제작, 드롭. 아이템·장비·부품이 있는 게임.
---

## 목적
아이템, 장착 슬롯, 시너지, 제작, 드롭.

## 적용 조건
아이템·장비·부품이 있는 게임.

## 필요한 입력
아이템·슬롯·시너지 데이터

## 실행 절차
1. `ItemCatalog`를 데이터로 만든다
2. `Bag`과 `Loadout`
3. 드롭은 `LootTable`(천장 가능)

## 구현 방법
능력치는 `StatSheet`에 source별로 넣고 해제 시 제거한다.

## 검증
- 장착/해제 후 능력치 원복
- 저장에서 사라진 아이템 처리

## 실패 사례
- def가 삭제된 저장 데이터는 `Loadout.Load`가 돌려주는 목록으로 처리

## 도구와 모듈
- 명령: test run
- 모듈: inventory, foundation

## 시험 예
`Framework/Unity/com.aigamestudio.inventory/Tests`
