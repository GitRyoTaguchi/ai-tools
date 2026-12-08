---
name: uloop-edit-anim-controller
toolName: edit-anim-controller
description: "Create and edit AnimatorController assets: parameters, layers, states, transitions (conditions), sub-state machines, BlendTrees, and manage AnimationClips as sub-assets of the controller (create / embed an existing .anim / extract). Batch operations are all-or-nothing. Use anim-detail first to inspect, edit-anim-clip to edit clip contents, play-anim to check the result."
---

# uloop edit-anim-controller

AnimatorController（`.controller`）の作成・編集と、AnimationClipをControllerの**サブアセット**として持たせる操作を行う。

- 操作は **`--operations-file`（JSON配列）でバッチ実行する**のを基本とする。1件でも失敗したら**何も保存せず**、メモリ上の変更も破棄する
- PlayMode中は編集できない
- 状態を調べるときは `uloop anim-detail`、Clipの中身（カーブ等）は `uloop edit-anim-clip`、動きの確認は `uloop play-anim` を使う
- 保存後、Motion未設定のステートや存在しないパラメータを参照する条件があれば、レスポンスの `Warnings` に出る

## パラメータ

| 名前 | 内容 |
| --- | --- |
| `--operations-file` | 操作の配列を書いたJSONファイル（プロジェクトルートからの相対パス）。引用符のエスケープが不要なので推奨 |
| `--operations` | 同じJSONを文字列で渡す |
| `--controller-path` | 操作に `controllerPath` がないときに使う既定のControllerパス |

## 操作（action）

キーは camelCase。使わない項目は省略する。`null`（省略）は「変更しない」を意味する。

| action | 主なキー | 内容 |
| --- | --- | --- |
| `Create` | `controllerPath`, `overwrite` | Controllerを新規作成。既存なら `overwrite: true` のときだけ作り直す |
| `AddParameter` | `name`, `type`(`Float`/`Int`/`Bool`/`Trigger`), `value` | パラメータ追加（`value` は既定値） |
| `RemoveParameter` | `name` | 削除 |
| `SetParameter` | `name`, `value`, `newName` | 既定値・名前の変更（名前を変えても遷移条件の参照は更新されない） |
| `AddLayer` / `RemoveLayer` / `SetLayer` | `name` / `layer`, `weight`, `blendingMode`(`Override`/`Additive`), `avatarMask`, `newName` | レイヤー操作 |
| `AddState` | `state`, `motion`, `speed`, `speedParameter`, `tag`, `writeDefaults`, `x`, `y`, `layer` | ステート追加。`state` に `Sub/State` と書くとサブステートマシン内に作る |
| `RemoveState` / `SetState` | `state`, （SetStateは上と同じ項目と `newName`） | 削除・変更。`motion: ""` でMotion解除 |
| `SetDefaultState` | `state`, `layer` | デフォルトステート |
| `AddSubStateMachine` | `name` | サブステートマシン追加（`A/B` で入れ子） |
| `AddBlendTree` | `state`, `blendType`, `blendParameter`, `blendParameterY`, `children` | BlendTreeをMotionに持つステートを作る（既存ステートならMotionを置き換え） |
| `AddTransition` | `from`, `to`, `conditions`, `hasExitTime`, `exitTime`, `duration`, `offset`, `hasFixedDuration`, `interruptionSource`, `orderedInterruption`, `canTransitionToSelf` | 遷移追加 |
| `AddAnyStateTransition` / `AddEntryTransition` | `to` と上と同じ | `from` が `AnyState` / `Entry` の遷移 |
| `SetTransition` / `RemoveTransition` | `from`, `to`, `index` | 同じFrom/Toが複数あるときは `index`（0始まり）で指す。`conditions` を指定すると**既存の条件を置き換える** |
| `CreateClip` | `clip`, `loop`, `frameRate` | Controllerのサブアセットとして空のClipを作る |
| `EmbedClip` | `source` / `sources` / `sourceDirectory`, `newName`, `keepSource`, `forceDelete` | 既存の `.anim` をサブアセットとして取り込む（下記） |
| `ExtractClip` | `clip`, `outputPath`, `overwrite` | サブアセットのClipを独立した `.anim` に書き出す（EmbedClipの逆） |
| `RemoveClip` | `clip` | サブアセットのClipを削除。ステートが使っていれば失敗 |

### 指定の書式

- **ステート**: 階層は `Sub/State`、同名の2つ目以降は `State#1`。**遷移元** `from` は `AnyState` / `Entry` / ステートのパス、**遷移先** `to` は `Exit` / ステートのパス
- **レイヤー**: `layer` にレイヤー名。省略すると0番
- **Motion** (`motion`, BlendTreeの子): `sub:Idle`（このControllerのサブアセット。`Idle` だけでも可）/ `asset:Assets/x.anim` / `asset:Assets/x.fbx#ClipName`
- **条件** (`conditions`): `{ "parameter": "Speed", "mode": "Greater", "threshold": 0.1 }`。`mode` は Float: `Greater`/`Less`、Int: `Greater`/`Less`/`Equals`/`NotEqual`、Bool/Trigger: `If`/`IfNot`

### 遷移の既定値に注意

`hasExitTime` を省略するとUnityの既定（`true`、`exitTime` 0.75、`duration` 0.25）になる。トリガーですぐ切り替えたい遷移は `"hasExitTime": false, "duration": 0` を明示すること。

## ClipをControllerのサブアセットにする

Clipを別ファイルにせず、Controllerの中にまとめる。サブアセットは Project ウィンドウでControllerを展開すると見える。

- `CreateClip`: 新規にサブアセットのClipを作る。`edit-anim-clip` では `--controller-path` と `--clip` で編集できる
- `EmbedClip`: 既存の `.anim` を取り込む。**コピーをサブアセットとして作り、このController内のステートのMotionを新しいClipへ付け替え、元の `.anim` を削除する**
  - 他のController・Prefab・シーンなどが元の `.anim` を参照している場合は、参照切れを防ぐため**中止**し、参照元を `Message` に出す（何も保存しない）
  - `keepSource: true` で元の `.anim` を残す / `forceDelete: true` で参照切れを承知して削除する
  - `sources`（配列）や `sourceDirectory`（そのフォルダ直下の `.anim` すべて）で複数をまとめて取り込める。`newName` は1件のときだけ有効
  - サブアセット名が重複するとエラー
- `ExtractClip`: 逆操作。サブアセットを独立ファイルに書き出し、参照を付け替えてサブアセットを削除する

## 例

```json
[
  { "action": "Create", "controllerPath": "Assets/Anim/Slime.controller" },
  { "action": "AddParameter", "name": "Attack", "type": "Trigger" },
  { "action": "CreateClip", "clip": "Idle", "loop": true, "frameRate": 12 },
  { "action": "CreateClip", "clip": "Attack", "frameRate": 12 },
  { "action": "AddState", "state": "Idle", "motion": "sub:Idle" },
  { "action": "AddState", "state": "Attack", "motion": "sub:Attack" },
  { "action": "SetDefaultState", "state": "Idle" },
  { "action": "AddTransition", "from": "AnyState", "to": "Attack", "hasExitTime": false, "duration": 0, "conditions": [{ "parameter": "Attack", "mode": "If" }] },
  { "action": "AddTransition", "from": "Attack", "to": "Idle", "hasExitTime": true, "exitTime": 1.0, "duration": 0 }
]
```

```bash
uloop edit-anim-controller --controller-path Assets/Anim/Slime.controller --operations-file ops.json
# 既存のClipをまとめて取り込む
uloop edit-anim-controller --operations '[{"action":"EmbedClip","controllerPath":"Assets/Anim/Hero.controller","sourceDirectory":"Assets/Anim/Hero"}]'
```

## 出力

```json
{ "Success": true, "Message": "10件の操作を実行しました", "Results": ["[0] ...", "[1] ..."], "Warnings": [] }
```

失敗時は `Message` に失敗した操作の番号と理由が入り、何も保存されない。
