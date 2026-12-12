# Unity Asset Usages

C# スクリプトを使っている Unity のアセット（Prefab・シーン・ScriptableObject・AnimatorController）を VSCode に表示し、
起動中の Unity Editor でその場所を開く拡張。Rider の「Unity アセットでの使用箇所」に当たる。

[← リポジトリの README](../../README.md) / [インストール](#インストール)

## 機能

### CodeLens

スクリプトのクラス宣言（ファイル名と同じ名前のクラス）の上に、使っているアセットの数を出す。

```
Unity: Prefab 3 / シーン 1 / アセット 2
public class EnemyView : MonoBehaviour
```

- 数は「直接使っているアセットのファイル数」。ネスト Prefab 経由の使用は数えない（一覧で区別して出す）
- 使用 0 件のスクリプトには出さない（設定 `unityAssetUsages.codeLens.showZero` で「使用なし」と出せる）
- インデックス作成中は `Unity: インデックス作成中…`
- クリックするとクイックピックで一覧を出す

### クイックピック

コマンド「Unity アセット参照: このスクリプトの使用箇所を表示」でも開ける。

- 1 行 = 1 使用箇所。アセットのパスと、GameObject の階層パス（例 `Root/Panel/Button`）を出す
- ネスト Prefab 経由なら `ネスト: Base.prefab 経由` と添える
- Enter で Unity で開く。行のボタンで「YAML をテキストで開く（該当行へ）」「パスをコピー」
- 入力でアセットパス・GameObject のパスの両方を絞り込める

### ビュー「Unity アセット参照」

AI Tools のサイドバーに置く。アクティブなエディタの `.cs` に追従して、使用箇所をツリーで出す。

```
EnemyView.cs                 3 件
├─ Prefab
│  └─ Prefabs/Enemy.prefab
│     ├─ Enemy/Body
│     └─ Enemy/Body/Weapon
├─ シーン
│  └─ Scenes/Main.unity
│     └─ Stage/Spawner/Enemy   ネスト: Enemy.prefab
└─ アセット
   └─ Data/EnemyTable.asset
```

- ノードのクリックで Unity で開く。右クリックで「YAML を開く」「パスをコピー」
- タイトルバーのボタンでインデックスを再構築する

### Unity で開く

uLoop のカスタムコマンド [`open-asset`](../../unity-AITools/Editor/UloopTool/OpenAsset/Skill/SKILL.md)（unity-AITools に同梱）を
`uloop open-asset --project-path <プロジェクト>` で呼ぶ。

| アセット | Unity での動作 |
| --- | --- |
| Prefab | プレハブモードで開き、GameObject を選択して Hierarchy でハイライトする |
| シーン | シーンを開き（未保存のシーンがあれば Unity の保存確認が出る）、GameObject を選択する |
| それ以外 | Project ウィンドウで選択して示す |

開いたあと `uloop focus-window` で Unity を前面に出す（シーンは保存確認のダイアログが見えるよう、開く前に前面に出す）。

Unity が起動していない・コンパイル中・Busy などで開けないときは、通知に「YAML を開く」「エクスプローラーで表示」のボタンを出す。
`uloop` が見つからない、または `open-asset` が無い（unity-AITools が古い）ときは、導入手順へのリンクも出す。

エクスプローラーやエディタのタブで `.prefab` などを右クリックしたときの「選択中のアセットを Unity で開く」もある
（Unity 推奨の `.vscode/settings.json` は `files.exclude` でこれらのファイルを隠しているので、出てくるのは隠していない場合だけ）。

## 前提

- Unity のアセットがテキスト形式（`Project Settings > Editor > Asset Serialization = Force Text`）であること。
  バイナリのファイルは読まずに件数を通知する
- 「Unity で開く」には、Unity プロジェクトに [unity-AITools](../../unity-AITools/README.md) が入っていて、`uloop` コマンドが使えること。
  `uloop` が PATH に無い場合は設定 `unityAssetUsages.uloopPath` にフルパスを書く。
  `open-asset` を追加した版の unity-AITools に更新したあとは、`uloop sync` でコマンド一覧を読み直す
- 一覧の表示だけなら Unity も uloop も要らない

## 設定

| 設定 | 既定値 | 説明 |
| --- | --- | --- |
| `aiTools.tools.unityAssetUsages.enabled` | `true` | 拡張の有効/無効。`false` にするとビューを隠し、インデックス作成・ファイル監視・CodeLens も止める。AI Tools のツール管理ビューから切り替えられる |
| `unityAssetUsages.codeLens.enabled` | `true` | CodeLens を出す |
| `unityAssetUsages.codeLens.showZero` | `false` | 使用 0 件のスクリプトにも「Unity: 使用なし」と出す |
| `unityAssetUsages.scanFolders` | `["Assets", "Packages"]` | 走査するフォルダ（プロジェクトルート直下のフォルダ名） |
| `unityAssetUsages.fileExtensions` | `[".prefab", ".unity", ".asset", ".controller", ".anim", ".playable"]` | 走査する拡張子 |
| `unityAssetUsages.excludeFolders` | `["Library", "Temp", "Logs", "obj"]` | 走査しないフォルダ名。`.` で始まるフォルダと `~` で終わるフォルダは常に除外する |
| `unityAssetUsages.uloopPath` | `"uloop"` | uloop CLI の実行ファイル |

## 動作の仕組み

### 参照の見つけ方

スクリプトとアセットは、`.cs.meta` の `guid` と、アセットの YAML の `m_Script` で結ばれている。
YAML パーサーは使わず、行単位の軽量スキャナで必要な行だけ拾う（`src/yamlScanner.js`）。

1. `--- !u!<クラスID> &<fileID>[ stripped]` でブロックを区切る
2. ブロックごとに次の行だけ記録する
   - GameObject: `m_Name`、`m_Component` の先頭（Transform）
   - Transform / RectTransform: `m_GameObject`、`m_Father`
   - MonoBehaviour: `m_GameObject`、`m_Script` の guid
   - PrefabInstance: `m_SourcePrefab`、`m_TransformParent`、`m_Modifications` の `m_Name` の上書き、`m_RemovedComponents`
   - stripped ブロック: `m_CorrespondingSourceObject`、`m_PrefabInstance`
3. GameObject の階層パスは、表示するときに `m_Father` をたどって組み立てる

ネスト Prefab の扱い:

- ネストした Prefab の中身は外側の YAML には書かれないので、元の Prefab の使用箇所を外側の階層に付け替えて
  「ネスト経由」として出す（Prefab バリアントも同じ）。`m_RemovedComponents` で消されたコンポーネントは出さない
- stripped ブロック（外側から元 Prefab のオブジェクトを参照するための短いブロック）の `m_Script` は、二重に数えないよう使用箇所にしない
- ネスト先に後から足したコンポーネントは、外側のアセットの直接の使用として出す
- ネスト先の GameObject 名は、`m_Modifications` の `m_Name` の上書き、なければ元 Prefab から引く
- ネスト先の fileID は Unity と同じ規則（元の fileID と PrefabInstance の fileID の XOR）で外側の fileID に直し、Unity で開くときに渡す

### インデックス

- ワークスペースのフォルダ（とその直下）から、`Assets/` と `ProjectSettings/ProjectVersion.txt` があるフォルダを Unity プロジェクトとして探す。
  プロジェクトごとに別のインデックスを持つ
- ファイルは Node の `fs` で列挙する（`vscode.workspace.findFiles` は `files.exclude` に従うため、Unity 推奨の設定では 1 件も見つからない）
- 初回やまとめて読むときは `worker_threads` で読む（同時に 8 ファイルまで）。進捗はステータスバーに出る
- 結果は拡張のワークスペース用保存領域に JSON で保存する。起動時はファイルと `.meta` の更新日時・サイズを比べて、変わったものだけ読み直す
- `*.prefab` などと `.meta` の変更を監視し、500ms まとめてから読み直す。200 件を超える変更（ブランチの切り替えなど）は全体の差分確認に切り替える
- Windows のファイル監視は取りこぼすことがあるので、ウィンドウにフォーカスが戻ったときにも差分確認する（10 秒に 1 回まで）
- 50MB を超えるファイルは全体を読まずに行単位のストリームで読む
- CodeLens はインデックスを引くだけで、アセットのファイルは読まない

### 確認用スクリプト

VSCode なしで Unity プロジェクトを走査し、検出結果と処理時間を表示できる（VSIX には入らない）。

```powershell
node vscode-extensions\unity-asset-usages\test\scanProject.js <Unity プロジェクトのルート> [スクリプト(.cs)のパス ...]
```

## 既知の制約

- 対象はスクリプトを使っているアセットまで。UnityEvent に登録されたメソッド・アニメーションイベント・シリアライズフィールドの値は扱わない
- コード内の参照（`GetComponent<T>()` など）、`Resources.Load` や Addressables のアドレスなど文字列での参照は扱わない
- バイナリシリアライズのアセットは読めない
- ネスト先で削除した GameObject（`m_RemovedGameObjects`）の中の使用箇所は、ネスト経由の一覧に残る
- FBX などテキストで読めないモデルのインスタンスの中の GameObject は、名前が `(不明)` になることがある
- 階層パスは同名の兄弟を区別しない。Unity で開くときは fileID で探すので、通常は問題にならない
- macOS / Linux では未検証

## インストール

AI Tools のサイドバーの「ツール管理」ビューで Unity Asset Usages の「インストール」を押す。
この拡張は [AI Tools マネージャー](../ai-tools-manager/README.md) に依存しているので、マネージャーを先に入れておく。

開発中にリポジトリを直接読み込ませたいときは、シンボリックリンクで入れる（Node.js 不要。Windows の開発者モード、または管理者権限が必要）。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1 -Name unity-asset-usages -Link
```

VSIX が作れるかは、拡張のフォルダで次を実行して確かめる。

```powershell
npx --yes @vscode/vsce package --skip-license --allow-missing-repository --no-rewrite-relative-links --out $env:TEMP\test.vsix
```
