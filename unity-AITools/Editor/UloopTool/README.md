# uLoop カスタムツール

[uLoop](https://github.com/hatayama/unity-cli-loop) に追加するコマンド群。AI（や人）がターミナルから、起動中の Unity Editor の Prefab・シーン・アニメーションを調べて編集する。
`.prefab` などの YAML を直接読み書きせずに済むようにするのが目的。

[← パッケージの README](../../README.md)

## コマンド一覧

名前を押すと、パラメータと出力形式の詳しい説明（AI が読むスキル定義）が開く。

### Prefab・シーン

| コマンド | 役割 |
| --- | --- |
| [`object-detail`](ObjectDetail/Skill/SKILL.md) | GameObject のシリアライズされた値をすべて取得する |
| [`edit-object`](ObjectEdit/Skill/SKILL.md) | 値の変更、コンポーネントや子の追加・削除を行う |
| [`export-prefab`](ExportPrefab/Skill/SKILL.md) | Prefab の構造をコンパクトな JSON に出力する |
| [`import-prefab`](ImportPrefab/Skill/SKILL.md) | JSON から Prefab を組み立てる |
| [`open-asset`](OpenAsset/Skill/SKILL.md) | アセットを開き、その中の GameObject を選択する（Prefab はプレハブモード、シーンはシーンとして開く） |

### アニメーション

https://github.com/user-attachments/assets/e80a6309-27bb-4fc7-820d-7959dc218b93

| コマンド | 役割 |
| --- | --- |
| [`anim-detail`](Animation/Detail/Skill/SKILL.md) | AnimatorController と AnimationClip の中身を取得する |
| [`edit-anim-clip`](Animation/EditClip/Skill/SKILL.md) | Clip のカーブ、スプライト、イベントを編集する |
| [`edit-anim-controller`](Animation/EditController/Skill/SKILL.md) | パラメータ、ステート、遷移を編集する |
| [`play-anim`](Animation/Play/Skill/SKILL.md) | ポーズや遷移を再生して確認する |

## 使い方

1. [パッケージを導入](../../README.md#導入)して、`uloop skills install --claude` を実行する。
2. Unity Editor でプロジェクトを開いておく。
3. AI に頼むか、プロジェクトのルートでコマンドを実行する。

```bash
# Prefab の構造を調べる
uloop export-prefab --prefab-path Assets/Prefabs/Hud.prefab
# 値を確認する
uloop object-detail --asset-path Assets/Prefabs/Hud.prefab --object-path Title --component-type Image --output Inline
# 値を変更する
uloop edit-object --action SetProperty --asset-path Assets/Prefabs/Hud.prefab --object-path Title --component-type Image --property-path m_Color --value "#FF0000"
```

編集系のコマンドは、複数の操作を JSON ファイルにまとめて渡せる（`--operations-file`）。1 件でも失敗したら何も保存しない。
