---
name: uloop-edit-anim-clip
toolName: edit-anim-clip
description: "Create and edit AnimationClip assets (standalone .anim or sub-assets of an AnimatorController): clip settings, property curves (keys, interpolation, Transform position/rotation/scale shorthand), sprite frame animation, animation events, duplicate/remove. Batch operations are all-or-nothing. Use anim-detail to inspect clips and valid curve properties, play-anim to preview."
---

# uloop edit-anim-clip

AnimationClipの作成・編集を行う。対象は独立した `.anim`、またはControllerのサブアセットのClip。

- 操作は **`--operations-file`（JSON配列）でバッチ実行する**のを基本とする。1件でも失敗したら**何も保存せず**、メモリ上の変更も破棄する
- PlayMode中は編集できない
- Clipの現状は `uloop anim-detail`、動きの確認は `uloop play-anim` で行う

## 編集するClipの指定

| 対象 | 指定 |
| --- | --- |
| 独立した `.anim` | `clipPath` |
| Controllerのサブアセット | `controllerPath` + `clip`（サブアセット名） |

操作に指定がなければ、コマンドの `--clip-path` / `--controller-path` / `--clip` が使われる。

## パラメータ

| 名前 | 内容 |
| --- | --- |
| `--operations-file` | 操作の配列を書いたJSONファイル（プロジェクトルートからの相対パス）。推奨 |
| `--operations` | 同じJSONを文字列で渡す |
| `--clip-path` / `--controller-path` / `--clip` | 操作に指定がないときの既定の対象 |

## 操作（action）

| action | 主なキー | 内容 |
| --- | --- | --- |
| `Create` | `clipPath`（または `controllerPath` + `clip`）, `frameRate`, `loop`, `overwrite` | 新規作成。`controllerPath` + `clip` ならサブアセットとして作る |
| `SetSettings` | `frameRate`, `loop`, `loopPose`, `wrapMode`, `mirror`, `cycleOffset` | Clipの設定 |
| `SetCurve` | `path`, `componentType`, `property`, `keys` | カーブをキー配列で**丸ごと設定** |
| `AddKey` | 上と `key` / `keys` | 既存のカーブにキーを追加（同時刻は置き換え） |
| `SetKey` | `keyIndex` または `keyTime`, `key` | 指したキーを置き換え |
| `RemoveKey` | `keyIndex` または `keyTime` | キー削除（空になったカーブは削除） |
| `RemoveCurve` | `path`, `componentType`, `property` | カーブ削除 |
| `ClearCurves` | - | カーブ（スプライト含む）をすべて削除 |
| `SetSpriteFrames` | `sprites` / `spritesFrom`, `frameRate`, `path`, `componentType`, `property` | スプライトのフレーム列を設定 |
| `SetEvents` / `AddEvent` / `RemoveEvent` | `events` / `event`, `eventIndex` | AnimationEvent |
| `Duplicate` | `destinationPath` または `destinationController` + `newName`, `overwrite` | 複製（独立⇄サブアセットどちらへも可） |
| `Remove` | `forceDelete` | 削除。他から参照されていれば失敗（`forceDelete` で強制） |

## カーブの指定

`path`（Animatorからの子オブジェクト相対パス。ルートは空）、`componentType`（`Transform` / `SpriteRenderer` / `Image` / `GameObject` など）、`property`（例 `m_LocalPosition.x`、`m_Color.a`、`m_IsActive`）で指す。

使えるプロパティ名がわからないときは、`uloop anim-detail --bindings-root <シーンの階層パス or Prefabのアセットパス> [--bindings-target 相対パス] [--bindings-component-type SpriteRenderer]` で一覧を出す。

```json
{ "action": "SetCurve", "clipPath": "Assets/Anim/Fade.anim", "path": "Body", "componentType": "SpriteRenderer", "property": "m_Color.a",
  "keys": [ { "time": 0, "value": 1 }, { "time": 0.5, "value": 0, "interpolation": "Linear" } ] }
```

- キー: `time`（秒）, `value`（数値。bool は true/false）, `interpolation`（`Smooth`（既定）/`Linear`/`Constant`/`Free`）。`Free` のときだけ `inTangent` / `outTangent` を使う
- **Transformの略記**: `componentType` が `Transform`（省略可）のとき、`property` に `position` / `rotation`（オイラー角）/ `scale` を指定でき、`value` は `[x, y, z]`。x/y/zの3本のカーブが作られる。`position.x` のように軸まで書けば1本だけ（`value` は数値）

```json
{ "action": "SetCurve", "clipPath": "Assets/Anim/Move.anim", "property": "position",
  "keys": [ { "time": 0, "value": [0,0,0] }, { "time": 1, "value": [2,0,0] } ] }
```

## スプライトアニメ

- `sprites`: `["asset:Assets/Sprites/Idle.png#Idle_0", "asset:Assets/Sprites/Idle.png#Idle_1"]`（`#名前` はスプライトシート内の名前）
- `spritesFrom`: `{ "asset": "Assets/Sprites/Hero.png", "pattern": "^Hero_(1|2|3)$" }`（シート内のスプライトを、末尾の番号順に並べて使う。`pattern` は正規表現で省略可）
- 各フレームの時間は `番号 / frameRate`。`frameRate` を指定すればClipのFrameRateも更新される
- `componentType` の既定は `SpriteRenderer`、`property` の既定は `m_Sprite`（UIの `Image` なら `"componentType": "Image"`）

## イベント

`{ "time": 0.5, "functionName": "OnHit", "intParameter": 0, "floatParameter": 0, "stringParameter": "", "objectParameter": "Assets/x.asset" }`。`RemoveEvent` は `eventIndex`、または `event`（`functionName` と `time`）で指す。

## 例

```json
[
  { "action": "SetSpriteFrames", "controllerPath": "Assets/Anim/Slime.controller", "clip": "Idle", "frameRate": 12,
    "spritesFrom": { "asset": "Assets/Sprites/Slime.png", "pattern": "^Slime_Idle_" } },
  { "action": "SetSettings", "controllerPath": "Assets/Anim/Slime.controller", "clip": "Idle", "loop": true },
  { "action": "AddEvent", "controllerPath": "Assets/Anim/Slime.controller", "clip": "Attack", "event": { "time": 0.4, "functionName": "OnHit" } }
]
```

```bash
uloop edit-anim-clip --operations-file ops.json
```

## 出力

```json
{ "Success": true, "Message": "3件の操作を実行しました", "Results": ["[0] ...", "[1] ..."], "Warnings": [] }
```

失敗時は `Message` に失敗した操作の番号と理由が入り、何も保存されない。
