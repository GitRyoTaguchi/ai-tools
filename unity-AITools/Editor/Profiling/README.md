# プロファイラー録画

PlayMode 中のフレーム時間を監視し、閾値より重いフレームを検知すると、その前後を自動で保存する Editor ツール。
保存した結果を AI に読ませて、重い原因を調べる。

[← パッケージの README](../../README.md)

## 使い方

1. `Tools/AITools/プロファイラー録画` を開く。
2. 閾値（FPS か ms）を設定する。既定は 30 FPS。
3. 録画ボタンを押してから Play する（Play 中に押してもよい）。
4. 重い場面を再現する。検知するたびにインシデントとして一覧に増える。
5. Claude Code に「Profiler のデータを見て」と頼む。

読み取りには、同梱の [`profiler-read` スキル](Skill/SKILL.md) を使う（`uloop skills install --claude` で配置する）。

## 主な設定

| 設定 | 内容 |
| --- | --- |
| 閾値FPS / 閾値ms | これより重いフレームを検知する |
| Editorの時間を除く | Editor 側の処理時間を引いて判定する（既定でオン） |
| Deep Profile | 呼び出しを細かく記録する。計測自体が重くなる |
| 検知前 / 検知後に残すフレーム数 | 保存する範囲 |
| 最大ファイル数 | 超えた分は古いものから削除する |
| 出力先 | プロジェクト直下の専用フォルダ。既定は `ProfilerCaptures` |
| .dataファイルを保存する | オフにすると、サマリ JSON だけを出力する |

## 出力

```
ProfilerCaptures/
├── index.json                      # セッションとインシデントの一覧
└── session_<日時>_<ラベル>/
    ├── incident_..._<ms>ms.json    # サマリ（AI が読む）
    └── incident_..._<ms>ms.data    # Profiler ウィンドウで開く生データ
```

`.data` は 100MB を超えることがあるので、`.gitignore` に `/ProfilerCaptures/` を追加しておく。
