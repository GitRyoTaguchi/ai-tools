---
name: uloop-edit-object
toolName: edit-object
description: "Edit Prefab assets or scene GameObjects: set serialized properties (including arrays/custom classes via JSON), add/remove components, toggle active, rename, add/duplicate/reparent/delete objects, revert nested-prefab overrides. Supports applying many edits in one call (batch). Use instead of execute-dynamic-code for routine Prefab/object edits. Use object-detail first to look up paths and values."
---

# uloop edit-object

Prefabアセット、またはロード済みシーン上のGameObjectを編集する。シーンとPrefabで同じ操作ができる。

- Prefab: 編集後に自動で保存される
- シーン: `--save-scene` を付けない限り保存されない（Dirtyになるだけ）
- 複数の編集は **バッチ（`--operations-file`）で1回にまとめる**。1件でも失敗したら何も保存しない

現在の値やパスを調べるときは `uloop object-detail` を使う。Prefab全体の構造を見るときは `uloop export-prefab` を使う。

## 対象の指定

`--asset-path` でPrefabアセットを、`--object-path` でその中のオブジェクトを指す（バッチでは各操作の `assetPath` / `objectPath`）。

| 対象 | asset-path | object-path |
| --- | --- | --- |
| Prefabのルート | `Assets/Prefabs/Hud.prefab` | 省略 |
| Prefab内のオブジェクト | `Assets/Prefabs/Hud.prefab` | `Header/Title` |
| シーン上のオブジェクト | 省略 | `Canvas/Panel/Button` |

同名の兄弟の2つ目以降は `Item[1]`。

## パラメータ（単発）

| 名前 | 内容 |
| --- | --- |
| `--action` | `SetProperty` / `AddComponent` / `RemoveComponent` / `SetActive` / `Rename` / `AddChild` / `DeleteObject` / `Reparent` / `Duplicate` / `RevertOverride` |
| `--asset-path` | Prefabのアセットパス。省略するとシーン上のオブジェクトが対象 |
| `--object-path` | 階層パス。Prefabでは省略でルート |
| `--component-type` | 型名（例 `Image`）。同じ型が複数あるときの2つ目以降は `Image#1`。SetPropertyで省略するとGameObject自体（`m_Name`, `m_IsActive`, `m_Layer` 等）が対象 |
| `--property-path` | SerializedPropertyのパス（例 `m_Color`、配列要素は `m_Items.Array.data[0].m_Name`） |
| `--value` | 設定値（下記） |
| `--parent-path` | Reparentの移動先。`--asset-path` と同じアセット内の階層パス。シーンで空ならシーンのルートへ |
| `--sibling-index` | Reparent後の並び順。省略すると末尾 |
| `--operations` | バッチ実行する操作の配列（JSON文字列）。指定すると単発のパラメータは無視される |
| `--operations-file` | バッチ実行する操作の配列を書いたJSONファイル（プロジェクトルートからの相対パス）。引用符のエスケープが不要なのでこちらを推奨 |
| `--save-scene` | シーン対象の編集後に保存する（フラグ） |

## バッチ実行

操作の配列をJSONで渡す。キーは単発のパラメータと同じ（`action` / `assetPath` / `objectPath` / `componentType` / `propertyPath` / `value` / `parentPath` / `siblingIndex`）。上から順に実行される。

```json
[
  { "action": "AddChild", "assetPath": "Assets/Prefabs/Hud.prefab", "objectPath": "Header", "value": "Badge" },
  { "action": "AddComponent", "assetPath": "Assets/Prefabs/Hud.prefab", "objectPath": "Header/Badge", "componentType": "Image" },
  { "action": "SetProperty", "assetPath": "Assets/Prefabs/Hud.prefab", "objectPath": "Header/Badge", "componentType": "Image", "propertyPath": "m_Color", "value": "#FF0000" },
  { "action": "SetProperty", "assetPath": "Assets/Prefabs/Hud.prefab", "objectPath": "Title", "componentType": "TextMeshProUGUI", "propertyPath": "m_text", "value": "[NEW] Title" }
]
```

- 異なるPrefabやシーンの操作を混ぜてもよい。アセットごとに1回だけ開き、**全操作が成功したときだけまとめて保存する**
- 1件でも失敗したら、その時点で中止して何も保存しない（シーンはUndoで元に戻す）。レスポンスの `Results` に成功した操作が `[番号] 内容` で並び、`Message` に失敗した操作の番号が入る
- 前の操作の結果は次の操作から見える（`AddChild` で作った子をすぐ指せる）

## Value の書式

バッチでは `value` のJSONの型で形式が決まる。

- JSON文字列: 文字列形式（下記）。文字列型のプロパティには、そのまま代入される（`"[WARN] x"` や `"{0}"` も可）
- 数値 / bool: 文字列形式と同じ扱い
- 配列 / オブジェクト: JSON形式（下記）

単発の `--value` は、`{` か `[` で始まりJSONとして解析できる場合だけJSON形式、それ以外は文字列形式になる。

文字列形式:
- 数値 / bool / 文字列: そのまま
- Enum: 名前または数値
- Vector2/3/4, Rect: `1,2,3` / Quaternion: オイラー角 `0,90,0`
- Color: `#RRGGBB[AA]` または `r,g,b[,a]`
- 参照: `asset:Assets/...` / `ref:<編集対象内の階層パス>` / `null`（GameObjectを指定しても、フィールドがコンポーネント型ならそのコンポーネントを代入する）

JSON形式: object-detail の出力と同じ形式で、配列・独自クラス・SerializeReferenceもまとめて設定できる。
- 配列: `["a","b"]`、クラス: `{"m_Left":10,"m_Right":10}`
- Vector/Color/Quaternion: `[x,y,z]` / `[r,g,b,a]` / `[x,y,z,w]`
- 参照: `{"asset":"Assets/x.png"}`、`{"ref":"Panel/Icon","component":"Image"}`
- SerializeReference: `{"$type":"Assembly-CSharp MyGame.AttackBattleEffect", ...フィールド}`

各Actionでの意味:
- `AddChild`: `asset:<Prefabパス>` ならPrefabを生成し、それ以外は空のGameObjectの名前になる（UI配下ではRectTransformが付く）
- `Rename`: 新しい名前 / `SetActive`: `true` / `false`

## ネストPrefabについて

- Prefabインスタンスの内部では、親の変更と複製はできない。どちらもインスタンスのルートに対してなら行える
- インスタンス内での削除・追加・値変更は、オーバーライドとして記録される
- `RevertOverride` は指定した範囲のオーバーライドを戻す
  - `--component-type` と `--property-path` を両方指定: そのプロパティだけ
  - `--component-type` のみ: コンポーネント全体（追加・削除の取り消しを含む）
  - どちらも省略: GameObject。追加されたオブジェクトなら、その追加を取り消す

## 例

```bash
# プロパティ変更
uloop edit-object --action SetProperty --asset-path Assets/Prefabs/Hud.prefab --object-path Title --component-type Image --property-path m_Color --value "#FF0000"
# 配列をJSONで丸ごと設定
uloop edit-object --action SetProperty --asset-path Assets/Prefabs/Hud.prefab --object-path Title --component-type TextMeshProUGUI --property-path m_ActiveFontFeatures --value '["kern","liga"]'
# Prefab内の別オブジェクトを参照させる（ルート上のHudViewのフィールド）
uloop edit-object --action SetProperty --asset-path Assets/Prefabs/Hud.prefab --component-type HudView --property-path titleText --value ref:Header/Title
# 親を変更して先頭に並べる
uloop edit-object --action Reparent --asset-path Assets/Prefabs/Hud.prefab --object-path Footer/Icon --parent-path Header --sibling-index 0
# シーン上のオブジェクトを非表示にして保存
uloop edit-object --action SetActive --object-path Canvas/Panel --value false --save-scene
# 複数の編集をまとめて実行
uloop edit-object --operations-file ops.json
```
