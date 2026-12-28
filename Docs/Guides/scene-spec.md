# 씬 명세 (`Specs/*.scene.json`)

최상위: `scene_name`, `path`, `layers`, `prefabs[]`, `objects[]`.
객체: `id`(고정), `name`, `tag`, `layer`, `position`, `scale`, `sprite`(`square`,`circle` 또는 에셋 경로), `color`, `order`, `primitive`, `prefab`, `components{타입:{필드:값}}`, `children[]`.
참조는 `"@id"` 또는 `"@id:Component"`, 그 외 문자열 필드는 에셋 경로. 예: `StarterKits/Roguelite/Specs/roguelite.scene.json`.
조립은 멱등이며 없는 필드·에셋·레이어는 오류다.
