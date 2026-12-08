---
name: uloop-object-detail
toolName: object-detail
description: "Get every serialized value of a GameObject in a Prefab or scene, including arrays, custom [Serializable] classes, SerializeReference and object references, plus nested-prefab override marks. Use when find-game-objects omits values, or before edit-object to look up property paths. Writes JSON to a file by default."
---

# uloop object-detail

GameObjectのコンポーネントが持つSerialize値を、すべての階層まで辿って取得する。配列、独自クラス、SerializeReference、参照も含む。Prefabとシーンのどちらでも使える。

結果の返し方は、**対象の大きさを見て呼び出し側（AI）が選ぶ**。

- 小さい対象（`--component-type` で1コンポーネントに絞る、子のいない単一オブジェクトなど）: `--output Inline` でレスポンスの `Content` に直接載せる。Readの手間が省ける
- 大きい対象（`--include-children` で階層ごと、ルート全体、コンポーネントが多いなど）: 既定のファイル保存を使う。レスポンスには `OutputPath` だけが入るので、**必要な範囲だけReadすること**
- 保存先を指定したいときは `--output-path`（`--output` に関わらずファイルへ保存される）。省略時の保存先は `.uloop/outputs/ObjectDetailResults/`（新しい20件だけ残り、古いものは自動で削除される）。`--output-path` で指定したファイルは自動削除されない

## パラメータ

| 名前 | 内容 |
| --- | --- |
| `--asset-path` | Prefabのアセットパス。省略するとシーン上のオブジェクトが対象 |
| `--object-path` | 階層パス。同名の兄弟の2つ目以降は `Item[1]`。Prefabでは省略でルート |
| `--component-type` | 指定したコンポーネントだけ出す（例 `Image`, `Image#1`） |
| `--property-path` | 指定したプロパティだけ出す（`--component-type` と併用） |
| `--include-children` | 子オブジェクトも出力する（フラグ） |
| `--max-depth` | 子を辿る深さの上限（既定は無制限） |
| `--output` | `File`（既定）/ `Inline`。対象の大きさで使い分ける（上記） |
| `--output-path` | 出力するJSONファイルのパス（プロジェクトルートからの相対パス、または絶対パス）。指定すると `--output` に関わらずファイルへ保存する。省略すると既定の出力先に日時付きで保存する。既存のファイルは上書きする |

## 出力形式

```json
{
 "path":"Root/Panel",
 "name":"Panel", "active":false, "tag":"Player", "layer":"UI",
 "prefab":{"asset":"Assets/Prefabs/Card.prefab","guid":"..."},
 "components":[
  {"type":"Image", "key":"Image#1", "overriddenProps":["m_Color"], "added":true,
   "props":{"m_Color":[1,1,1,1], "m_Sprite":{"asset":"Assets/x.png","guid":"...","fileId":21300000,"name":"x"}}}
 ],
 "children":[ ... ]
}
```

- `active` / `tag` / `layer` は既定値（true / Untagged / Default）のときは省略される
- `prefab`: そのオブジェクトがネストPrefab（またはVariantのルート）のインスタンスのときの元Prefab
- `overriddenProps`: Prefabインスタンス内で、オーバーライドされているプロパティ
- `added`: Prefabインスタンスに追加されたオブジェクト・コンポーネント
- `key`: 同じ型が複数あるときの2つ目以降のキー。edit-objectの `--component-type` にそのまま使える
- 値の書式:
  - Vector/Color/Rect/Quaternion は数値配列、Enumは名前
  - SerializeReference は `{"$type":"アセンブリ 型名", ...}`
  - 参照: アセットは `{"asset":..}`、Prefab内は `{"ref":"ルートからのパス","component":..}`、シーン内は `{"scene":"パス","component":..}`
- props のキー（`m_Color` 等）は、edit-object の `--property-path` にそのまま使える

## 例

```bash
# Prefabのルートの全コンポーネントを取得
uloop object-detail --asset-path Assets/Prefabs/Hud.prefab
# 特定コンポーネントの値をその場で確認
uloop object-detail --asset-path Assets/Prefabs/Hud.prefab --object-path Title --component-type Image --output Inline
# シーン上のオブジェクトを子2階層まで
uloop object-detail --object-path Canvas/Panel --include-children --max-depth 2
# 出力先を指定する
uloop object-detail --asset-path Assets/Prefabs/Hud.prefab --include-children --output-path Docs/ObjectDetail/Hud.json
```
