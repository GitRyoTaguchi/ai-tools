---
name: uloop-import-prefab
toolName: import-prefab
description: "Build a Prefab asset from export-prefab JSON (hierarchy, components, values, nested prefabs with overrides, variants). Use to clone/restore a Prefab, or to create a new Prefab by writing/editing the JSON instead of many edit-object calls."
---

# uloop import-prefab

`uloop export-prefab` の形式のJSONから、Prefabアセットを組み立てる。ネストPrefab（オーバーライドを含む）やVariantも再現する。

使いどころ:
- 既存のPrefabをexportしてJSONを書き換え、別のPrefabとして作る
- 新しいPrefabをJSONで一から書いて作る（edit-objectを何十回も呼ぶより速い）

JSONに未知のキー（打ち間違いなど）があると、黙って無視せずエラーにして何も作らない。

## パラメータ

| 名前 | 内容 |
| --- | --- |
| `--input-path` | JSONファイルのパス（プロジェクトルートからの相対パスでも可） |
| `--output-path` | 作るPrefabのアセットパス（`Assets/…/X.prefab`）。フォルダが無ければ作る |
| `--overwrite` | 既存のPrefabを上書きする（フラグ） |

## 注意

- エラーが1つでもあれば保存しない。レスポンスの `Errors` を見て、JSONを直して再実行する
- `props` に書かなかったプロパティは、コンポーネントを追加した直後の初期値になる
- `--expand-nested` で出力したJSONは使えない
- `ref` 参照は「作るPrefabのルートからのパス」で書く。Prefab内の名前は改名後のものを使う
- 新しくJSONを書くときの最小形:

```json
{
 "root":{
  "name":"NewPanel",
  "components":[{"type":"RectTransform","props":{"m_SizeDelta":[400,200]}},{"type":"CanvasRenderer"},{"type":"Image"}],
  "children":[
   {"name":"Card","prefab":{"asset":"Assets/Prefabs/BattleSkillCard.prefab"}}
  ]
 }
}
```

## 例

```bash
# 複製
uloop import-prefab --input-path .uloop/outputs/PrefabSnapshots/Hud_2026-01-01_00-00-00-000.json --output-path Assets/Prefabs/HudCopy.prefab
# 上書き
uloop import-prefab --input-path Temp/hud.json --output-path Assets/Prefabs/Hud.prefab --overwrite
```
