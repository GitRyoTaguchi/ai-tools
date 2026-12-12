---
name: uloop-open-asset
toolName: open-asset
description: "Open an asset in the running Unity Editor and select a GameObject in it: Prefabs open in Prefab Mode, scenes are opened (Unity asks to save modified scenes first), other assets are selected and pinged in the Project window. Use to show the user a specific object in Unity, e.g. a usage found in a .prefab/.unity YAML."
---

# uloop open-asset

起動中の Unity Editor でアセットを開き、その中の GameObject を選択する。人に Unity 上の場所を見せるためのコマンドで、アセットは編集しない。

| アセット | 動作 |
| --- | --- |
| Prefab（`.prefab`） | プレハブモードで開き、GameObject を選択して Hierarchy でハイライトし、シーンビューで映す |
| シーン（`.unity`） | まだ開いていなければ開く（未保存のシーンがあれば Unity の保存確認ダイアログが出る）。GameObject を選択して映す |
| それ以外（ScriptableObject の `.asset`、`.controller` など） | Project ウィンドウで選択して示す。`--file-id` がサブアセット（StateMachineBehaviour など）を指していればそれを選択する |

- PlayMode 中は開かずにエラーを返す（シーンの切り替えで状態を壊さないため）
- GameObject が見つからなくても、アセットを開いた時点で成功を返す（`SelectedPath` が空になる）
- Unity のウィンドウは前面に出さない。人に見せるときは続けて `uloop focus-window` を実行する

## パラメータ

| 名前 | 内容 |
| --- | --- |
| `--asset-path` | 開くアセットのパス（必須。例 `Assets/Prefabs/Hud.prefab`） |
| `--file-id` | 選択する GameObject またはコンポーネントの、アセットの YAML 上の fileID（`--- !u!1 &<fileID>` の数字）。19 桁になることがあるので文字列で渡す。ネスト Prefab の中のオブジェクトは、外側の YAML 上の fileID（元の fileID と PrefabInstance の fileID の組み合わせ）でも見つかる |
| `--object-path` | `--file-id` で見つからないときに使う階層パス。Prefab ではルートからの相対パス（先頭にルート名が付いていてもよい）、シーンではルートオブジェクトからのパス。同名の兄弟の 2 つ目以降は `Item[1]` |

## 出力

```json
{"Success":true, "Message":"Assets/Prefabs/Hud.prefab を開いて Title を選択しました", "SelectedPath":"Panel/Title"}
```

- `SelectedPath`: 選択した GameObject の階層パス（Prefab ではルートからの相対パス、シーンではルートからのパス）。アセット自体を選択したとき・見つからなかったときは空

## 例

```bash
# Prefab の中の GameObject を fileID で選択する
uloop open-asset --asset-path Assets/Prefabs/Hud.prefab --file-id 5051885654027091394
# シーンを開いて階層パスで選択し、Unity を前面に出す
uloop open-asset --asset-path Assets/Scenes/Main.unity --object-path Canvas/Panel/Button
uloop focus-window
# ScriptableObject を Project ウィンドウで示す
uloop open-asset --asset-path Assets/Data/EnemyTable.asset
```
