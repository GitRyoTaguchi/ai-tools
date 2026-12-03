---
name: uloop-export-prefab
toolName: export-prefab
description: "Export a Prefab as compact JSON (hierarchy, components, non-default values, nested prefab links and their overrides) to a file. Use instead of reading .prefab YAML when you need to understand a Prefab's structure, or as input for import-prefab to rebuild/clone it."
---

# uloop export-prefab

Prefabを、階層・コンポーネント・値・ネストPrefab・オーバーライドだけのJSONにしてファイルへ出力する。.prefabのYAMLより大幅に小さく（目安は1/3〜1/4）、ノイズもない。**Prefabの構造を知りたいときは .prefab を直接Readせずにこれを使う**。

出力先は既定では `.uloop/outputs/PrefabSnapshots/<Prefab名>_<日時>.json`（新しい20件だけ残り、古いものは自動で削除される）。`--output-path` を指定すると、そのファイルへ保存する（自動削除の対象にならない）。保存先はレスポンスの `OutputPath`。必要な範囲だけReadする。出力は `import-prefab` で同じPrefabに戻せる。

## パラメータ

| 名前 | 内容 |
| --- | --- |
| `--prefab-path` | 対象のPrefabアセットパス（必須） |
| `--output-path` | 出力するJSONファイルのパス（プロジェクトルートからの相対パス、または絶対パス）。省略すると既定の出力先に日時付きで保存する。既存のファイルは上書きする |
| `--expand-nested` | ネストPrefabの中身も展開して出す（フラグ）。読むためだけの形式で、import-prefabには使えない |
| `--omit-defaults` | コンポーネントを追加した直後の値と同じプロパティを省く（既定でオン） |

## 出力形式

```json
{
 "source":"Assets/Prefabs/Hud.prefab",
 "root":{
  "name":"Hud",
  "components":[
   {"type":"RectTransform","props":{"m_AnchorMin":[0,0],"m_AnchorMax":[1,1]}},
   {"type":"CanvasRenderer"},
   {"type":"HudView","props":{"title":{"ref":"Header/Title","component":"TextMeshProUGUI"}}}
  ],
  "children":[
   {"name":"Header", "active":false, "components":[...], "children":[...]},
   {
    "name":"Card",
    "prefab":{"asset":"Assets/Prefabs/Card.prefab","guid":"..."},
    "overrides":{
     "properties":[
      {"target":"","path":"m_Name","value":"Card","isDefault":true},
      {"target":"Icon","component":"Image","path":"m_Color","value":[1,0,0,1]}
     ],
     "addedComponents":[{"target":"Icon","component":{"type":"Outline"}}],
     "removedComponents":[{"target":"Frame","component":"Image"}],
     "addedObjects":[{"parent":"Frame","siblingIndex":2,"node":{ ...通常のノード... }}],
     "removedObjects":["Badge"]
    }
   }
  ]
 }
}
```

- `props` に出るのは、初期値から変更されている値だけ（`--omit-defaults` が既定でオンのため）。コンポーネントに `props` が無ければ、すべて初期値
- `type` は、型名が一意ならその短い名前、重複するときは `完全名, アセンブリ名` になる
- `key`: 同じ型のコンポーネントが複数あるときの2つ目以降（`Image#1`）
- ネストPrefabのノードは、`prefab`（元Prefab）と `overrides` だけを持つ。中身を見たいときは、元Prefabを別途exportするか、`--expand-nested` を使う
- ルートに `prefab` があれば、そのPrefabはVariant
- `overrides` 内のパスは、インスタンスのルートからの相対パス。元Prefab側の名前で書かれる（改名は `m_Name` のオーバーライドとして別に出る）。`removedObjects` は元Prefab内でのパス
- `isDefault: true` は、インスタンスなら必ず付くオーバーライド（位置・名前など）
- 値の書式は `uloop-object-detail` と同じ（Vectorは数値配列、参照は `asset` / `ref`、SerializeReferenceは `$type`）

## 例

```bash
uloop export-prefab --prefab-path Assets/Prefabs/Battle/BattleScreen.prefab
uloop export-prefab --prefab-path Assets/Prefabs/MapScreen/MapScreen.prefab --expand-nested
# 出力先を指定する
uloop export-prefab --prefab-path Assets/Prefabs/Hud.prefab --output-path Docs/Snapshots/Hud.json
```
