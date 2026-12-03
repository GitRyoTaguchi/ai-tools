---
name: uloop-play-anim
toolName: play-anim
description: "Check animations while editing: preview an AnimationClip or an AnimatorController state at given times without entering Play Mode (AnimationMode sampling, with optional PNG captures), or in Play Mode set Animator parameters / triggers, play or cross-fade states, read the current state, and wait for a state. Does not modify assets."
---

# uloop play-anim

アニメーションが意図通り動くかを、編集中に確認する。アセットは変更しない。

| 確認方法 | Action | PlayMode |
| --- | --- | --- |
| ポーズの確認（速い。遷移は確認できない） | `Sample` / `SampleSequence` / `StateSample` / `Stop` | **使わない**（PlayMode中は不可） |
| Animatorを実際に動かす（遷移・条件も確認できる） | `SetBool` / `SetInt` / `SetFloat` / `SetTrigger` / `ResetTrigger` / `Play` / `CrossFade` / `Status` / `WaitState` | **必須**（`uloop control-play-mode` で Play しておく） |

## パラメータ

| 名前 | 内容 |
| --- | --- |
| `--action` | 上の表のとおり |
| `--object-path` | 対象のシーン上のオブジェクトの階層パス（Animatorを持つオブジェクト。子のAnimatorも探す） |
| `--clip-path` / `--controller-path` + `--clip` | Sample / SampleSequence で再生するClip |
| `--controller-path` + `--state` (+ `--layer`) | StateSample: そのステートのMotion(Clip)を再生する。BlendTreeは不可 |
| `--time` / `--normalized-time` | 反映する時刻（秒）/ 0〜1の正規化時刻（こちらを優先）。Play・CrossFadeでは開始位置 |
| `--times` | SampleSequenceで撮る時刻（秒、カンマ区切り）。省略すると 0〜長さ を `--frames` 枚に等分 |
| `--capture` | Sample / StateSample でも画像を保存する（フラグ。SampleSequenceは常に保存） |
| `--camera-path` / `--width` / `--height` | 画像を撮るカメラ（省略するとMainCamera、なければ最初のカメラ）と大きさ（既定512×512） |
| `--name` / `--value` | パラメータ名と値（SetBool: `true`/`false`、SetInt/SetFloat: 数値）。SetTrigger / ResetTrigger は `--name` のみ |
| `--state` / `--layer` | Play / CrossFade / WaitState のステート名とレイヤー名（省略すると0番） |
| `--duration` | CrossFadeのフェード時間（秒、既定0.25） |
| `--wait-for` | WaitState: `Enter`（そのステートに入るまで、既定）/ `Finish`（再生が終わるまで） |
| `--timeout-seconds` | WaitStateの待機上限（既定10秒） |

## Editモードでポーズを確認する

`AnimationMode` でClipをサンプリングして、シーン上のオブジェクトにポーズを反映する。**反映したポーズは `Stop` を呼ぶまで残る**ので、確認が終わったら必ず `Stop` で元に戻す。

```bash
# 0.5秒時点のポーズ
uloop play-anim --action Sample --object-path Slime --controller-path Assets/Anim/Slime.controller --clip Attack --time 0.5
# 等間隔に5枚撮る（連番PNGを .uloop/outputs/AnimPlayResults/ に保存。レスポンスの Images に出る）
uloop play-anim --action SampleSequence --object-path Slime --clip-path Assets/Anim/Slash.anim --frames 5
# ステートの中間
uloop play-anim --action StateSample --object-path Slime --controller-path Assets/Anim/Slime.controller --state Idle --normalized-time 0.5 --capture
uloop play-anim --action Stop
```

- 画像はカメラ描画（RenderTexture）で撮る。Screen Space - Overlay のUIは写らない。そのときは `uloop screenshot` を併用する
- 画像の保存先は新しい60枚だけ残り、古いものは自動で削除される
- 保存した画像は Read で見て確認する

## PlayModeで実際に動かして確認する

```bash
uloop control-play-mode --action Play
uloop play-anim --action SetTrigger --object-path Slime --name Attack
uloop play-anim --action WaitState --object-path Slime --state Attack --wait-for Enter
uloop play-anim --action Status --object-path Slime
uloop control-play-mode --action Stop
```

- `Status` は、レイヤーごとの現在ステート・normalizedTime・遷移中か（次のステート）と、全パラメータの値をJSONで返す。`SetTrigger` 直後は遷移が次のフレームで始まるため、`WaitState` か少し待ってから `Status` を見る
- `WaitState --wait-for Finish` は、非ループのステートが最後まで再生されるのを待つ。**Loopするステートは終わらない**（タイムアウトになる）
- `Play` / `CrossFade` / `WaitState` の `--state` は、ステート名（サブステートマシン内はレイヤー名からのフルパスで `Layer.Sub.State`）
- 見た目は `uloop screenshot` や `uloop record-video` と組み合わせて確認する

## 出力

```json
{ "Success": true, "Message": "...", "Images": ["..."], "Content": "<StatusなどのJSON>" }
```
