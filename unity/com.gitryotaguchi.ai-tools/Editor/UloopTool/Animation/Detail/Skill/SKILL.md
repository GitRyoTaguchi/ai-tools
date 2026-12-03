---
name: uloop-anim-detail
toolName: anim-detail
description: "Get the structure of an AnimatorController (parameters, layers, states, transitions, sub-asset clips) or an AnimationClip (settings, curves, sprite frames, events, referrers) as JSON, or list the curve properties a GameObject can animate. Use before edit-anim-controller / edit-anim-clip."
---

# uloop anim-detail

AnimatorControllerとAnimationClipの中身をJSONで取得する。**編集の前に現状を確認する**ために使う。出力は `edit-anim-controller` / `edit-anim-clip` の入力と同じキー・書式に揃えてあるので、読んで少し直して適用できる。

結果の返し方は、**対象の大きさを見て呼び出し側（AI）が選ぶ**。

- 小さい対象（ステートの少ないController、カーブの少ないClip）: `--output Inline` でレスポンスの `Content` に直接載せる
- 大きい対象: 既定のファイル保存を使う。レスポンスの `OutputPath` から**必要な範囲だけReadすること**。保存先は `.uloop/outputs/AnimDetailResults/`（新しい20件だけ残る）。`--output-path` で指定したファイルは自動削除されない

## 何を取得するか

| 指定 | 取得内容 |
| --- | --- |
| `--controller-path` のみ | Controller: パラメータ、レイヤー（ステート・Motion・遷移・条件・位置）、サブアセットのClip一覧。`--layer` で1レイヤーに絞れる |
| `--clip-path` | 独立した `.anim`: 設定、カーブ、スプライトフレーム、イベント |
| `--controller-path` + `--clip` | サブアセットのClip（上と同じ） |
| `--bindings-root` | カーブに指定できるプロパティの一覧（`path` / `componentType` / `property`） |

## パラメータ

| 名前 | 内容 |
| --- | --- |
| `--controller-path` | AnimatorControllerのパス |
| `--clip-path` | 独立した.animのパス |
| `--clip` | サブアセットのClip名（`--controller-path` と併用） |
| `--layer` | Controllerのレイヤーを1つに絞る |
| `--include-keys` | Clipのカーブのキー（time/value）も出す（フラグ）。省略するとキー数と時間の範囲だけ |
| `--find-references` | 独立した.animを参照しているアセットの一覧（`referencedBy`）も出す（フラグ） |
| `--bindings-root` | シーン上のオブジェクトの階層パス、または Prefabのアセットパス（`Assets/` で始まる）。Animatorを持つルートを指す |
| `--bindings-target` | `--bindings-root` からの相対パス。そのオブジェクトのプロパティだけ出す |
| `--bindings-component-type` | プロパティを特定のコンポーネント型（例 `SpriteRenderer`）に絞る |
| `--output` | `File`（既定）/ `Inline` |
| `--output-path` | 出力するJSONファイルのパス。指定すると `--output` に関わらずファイルへ保存する |

## 出力の読み方

- Controllerの `motion`: `"sub:Idle"`（サブアセット）/ `"asset:Assets/x.anim"` / BlendTreeはオブジェクト
- 遷移: `from` / `to` / `conditions` / `hasExitTime` / `exitTime` / `duration` ...（`AddTransition` と同じキー）
- Clipの `curves`: `path` / `componentType` / `property` / `keyCount`。`spriteCurves`: スプライトのフレーム列（`asset:パス#名前`）
- Clipの `length` は、スプライトカーブでは最後のフレームの分まで含む

## 例

```bash
uloop anim-detail --controller-path Assets/Anim/Slime.controller --output Inline
uloop anim-detail --controller-path Assets/Anim/Slime.controller --clip Attack --include-keys --output Inline
uloop anim-detail --clip-path Assets/Anim/Idle.anim --find-references --output Inline
# このPrefabのルート直下 Body の SpriteRenderer で何がアニメーションできるか
uloop anim-detail --bindings-root Assets/Prefabs/Slime.prefab --bindings-target Body --bindings-component-type SpriteRenderer --output Inline
```
