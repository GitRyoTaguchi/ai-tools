---
name: profiler-read
description: "Editorのプロファイラー録画ウィンドウ(Tools/AITools/プロファイラー録画)が保存したインシデントのサマリJSONを読んで、パフォーマンスの原因を調べる。「Profilerのデータを見て」「重い原因を調べて」と言われたときに使う。計測そのものは人間がEditorで行うので、このスキルは読み取り専用。"
---

# Profilerの計測データを読む

計測は人間がEditorのウィンドウ（`Tools/AITools/プロファイラー録画`。Unityパッケージ `com.gitryotaguchi.ai-tools` が必要）で行う。AIは出力先に保存されたファイルを**直接読むだけ**で、CLIコマンドやツールは使わない。

## ファイルの場所

出力先（既定 `ProfilerCaptures/`、ウィンドウで変更可）に次の構成で保存される。

- `index.json`: 全セッションとインシデントの一覧（`sessions[].incidents[]` に `id` / `triggerFrame` / `worstMs` / `summaryFile` / `dataFile` / `savedAt`）。新しいものは末尾側にある
- `session_<日時>_<ラベル>/incident_<ID>_f<フレーム>_<ms>ms.json`: インシデントのサマリ（これを読む）
- 同名の `.data`: Profilerウィンドウで開くための生データ。**AIは読まない**（100MB超）。`dataFile` が空なら保存されていない
- `.png` / `.bc7` / `.highlights`: Unityが `.data` と一緒に作る付随ファイル。無視してよい

最新のデータを見るときは `index.json` の最後のセッションを確認する。同じ `id` のセッションが重複して並ぶことがあるので、`incidents` が空でないものを見る。

## サマリJSONの読み方

大きいので、Pythonなどで必要な項目だけ取り出して読むこと（全文をReadしない）。

- `thresholdMs` / `deepProfile` / `excludeEditorTime`: 計測条件。`deepProfile` がtrueなら全体が重く出るので、絶対値ではなく相対で見る
- `frames[]`: 範囲内の全フレーム。`ms` は検知に使った時間（`excludeEditorTime` がtrueならEditor(`EditorLoop`)を除いたRuntime側の時間。閾値を超えたフレームだけ補正される）、`rawMs` はEditorを含む全体の時間
- `worstFrames[].topSamples[]`: 重いフレームの上位サンプル。`path` は呼び出し階層、`selfMs` は子を除いた時間、`totalMs` は子を含む時間、`calls` は回数、`gcAllocBytes` はGC.Alloc量
- `markerAggregate[]`: 閾値超過フレームを通したマーカー別の合計self時間（`totalSelfMs` / `worstSelfMs` / `worstFrame` / `frameCount`）。毎フレーム重い処理の特定に使う
- `counters.gcAllocTotalBytes`: 分析対象フレームのGC.Alloc合計
- `warnings`: 検知前のフレームがバッファに足りなかった場合など

## 調べ方の手順

1. `frames` の `ms` の中央値と最大を出し、「常に重い」のか「単発のスパイク」なのかを分ける
2. `markerAggregate` と `worstFrames[].topSamples` で、`selfMs` が大きいものを探す
3. 自分のコード（`Assembly-CSharp` などプロジェクト側のアセンブリ）と、エンジン内部（URP、UI、物理など）を分けて原因を整理し、該当するスクリプトを読んで裏取りする

## 判断の注意

- `EditorLoop` が支配的なら、ゲームではなくEditor起因（ウィンドウ再描画、AssetDatabase、Profilerの保存処理など）。実機では出ないので、ゲーム側の問題と混同しない
- `Gfx.WaitForPresent*` / `WaitForLastPresentation` は描画待ち（vsyncやGPU待ち）で、ゲームコードの重さではない
- Deep Profile有効時は計測負荷でフレームが2〜3倍重くなる。細かい呼び出しが大量にあるだけのサンプルは、無効にして計測し直さないと実際の重さは分からない
- 該当フレーム数が少ない（`analyzedFrameCount` が小さい）ときは、集計の信頼性が低いことを伝える
- 証拠が弱い場合は、断定せず「候補」として報告する
