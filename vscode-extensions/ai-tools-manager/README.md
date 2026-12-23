# AI Tools（自作拡張のマネージャー）

このリポジトリの自作 VSCode 拡張をまとめて管理する拡張。

[← リポジトリの README](../../README.md) / [インストール](#インストール) / [ビューの配置](#ビューの配置を変える) / [自作拡張の作り方](#自作拡張の作り方)

## 機能

アクティビティバーには「AI Tools」のアイコンを 1 つだけ出し、自作拡張のビューはすべてその中に並べる。

![ツール管理ビュー](../../docs/images/ai-tools-manager/cards-dark.png)

（Webview の描画を VSCode の Dark Modern の配色で表示したもの。周りのサイドバーは説明用の模式図）

### ツール管理ビュー

リポジトリの `vscode-extensions/*/package.json` のうち、[`aiTools` フィールド](#aitools-フィールド)を持つ拡張を
カードにして、`order` の順に 1 つのグリッドへ並べる。カテゴリはカードの名前の上に小さく出す。
幅に合わせて列の数が変わる（下はサイドバーを広げたとき）。

![サイドバーを広げたとき](../../docs/images/ai-tools-manager/cards-wide.png)

| 状態 | 表示 | 条件 |
| --- | --- | --- |
| 未インストール | 灰色の点 | インストールされていない |
| 最新 | 緑の点 | インストール済みのバージョン ≧ リポジトリのバージョン |
| 更新あり | 青い点 | リポジトリのバージョンの方が新しい |
| リポジトリに無い | 黄色の点 | インストール済みだが、リポジトリから消えた |
| 再読み込み待ち | 青い点 | インストール・更新・アンインストールした後、まだウィンドウを再読み込みしていない |

非表示（無効）の拡張は、カードのアイコンと名前が薄くなる。

- **カードをクリック**（またはフォーカスして Enter）すると、その拡張のビューを開く。
  ビューを別の場所へ移していても、今の場所で開く。開けないとき（未インストール・無効・ビューが無い）は
  クリックできず、理由をホバーに出す。ビューの `when` 句に設定（`config.*`）以外の条件があるとき
  （例: Unity アセット参照は Unity プロジェクトを開いているときだけ）は、条件を満たさないと開かない
- **カードのボタン**: インストール / 更新 / 目のアイコン（ビューの表示・非表示。開いた目が表示中、斜線の入った目が非表示）
- **カードをドラッグ**すると一覧の上に移動先の枠が出て、ドロップした場所へビューを移す（[ビューの配置を変える](#ビューの配置を変える)）
- **カードの「⋯」（または右クリック）**: ビューの場所を変える / アンインストール / README を開く /
  リポジトリのフォルダを開く / VSCode の拡張ページを開く
- ビューのタイトルのボタン: すべて更新 / 再読み込み。「…」メニューにリポジトリの場所の選択・旧バージョンの削除・ログ・
  ビューの配置の初期化・配置の変え方の案内
- 更新があると、ツール管理ビューに件数のバッジが付く（ツール管理ビューを一度開いた後から。起動時の通知はそれとは別に出る）
- マネージャー自身は一覧からアンインストールできない（VSCode の拡張ビューから行う）
- コマンドパレットの「AI Tools: ツールのビューを開く」でも、ツールを選んでビューを開ける

### ビューの配置を変える

自作拡張のビューは、最初はすべて「AI Tools」の中に並ぶ。移した配置は VSCode が覚えておく。

ツール管理のカードをドラッグすると、一覧の上に移動先の枠が出る。

![カードをドラッグしているところ](../../docs/images/ai-tools-manager/cards-drag.png)

| 移動先の枠 | ドロップしたときの動作 |
| --- | --- |
| AI Tools | AI Tools の中へ戻す |
| エクスプローラー | エクスプローラーの中へ移す |
| 新しいアイコン・その他 | VSCode の「ビューの移動」の選択画面を開く。アクティビティバーの新しいアイコン・パネル・セカンダリサイドバーなどを選ぶ |

- AI Tools とエクスプローラーへは、VSCode の内部コマンド `vscode.moveViews`（公開 API ではない）で直接移す。
  将来の VSCode でこのコマンドが無くなった場合は、選択画面に切り替える
- 新しいアイコンとして独立させるコマンドは VSCode に無いため、選択画面を経由する
- ドラッグできるのは、ビューを開けるカードだけ（未インストール・無効・マネージャー自身は動かせない）
- カードを Webview の外（アクティビティバーなど）へドロップすることはできない（Webview の中のドラッグを VSCode の画面が受け取らないため）

VSCode の標準の操作でも配置を変えられる。

| やりたいこと | 操作 |
| --- | --- |
| AI Tools の中で並べ替える・分割の大きさを変える | ビューのタイトルを上下にドラッグする。境目をドラッグして大きさを変える |
| よく使うツールをアクティビティバー（Explorer などが並ぶ縦の欄）に独立させる | ビューのタイトルをアクティビティバーへドラッグする。またはカードの「⋯」→「ビューの場所を変える」で、サイドバーの新しい項目（New Side Bar Entry）を選ぶ |
| エクスプローラーやパネル（ターミナルの並び）に入れる | ビューのタイトルを移したい場所へドラッグする。またはカードの「⋯」→「ビューの場所を変える」で移動先を選ぶ |
| AI Tools の中へ戻す | ビューのタイトルを AI Tools のアイコンへドラッグする。またはカードの「⋯」→「ビューの場所を変える」で「AI Tools」を選ぶ |
| 使わないツールを隠す | カードの目のアイコンを押す（ビューが消え、拡張側の処理も止まる）。もう一度押すと表示に戻る |
| 元に戻す | ツール管理ビューの「…」→「ビューの配置を初期化」。**VSCode のすべてのビュー（自作拡張以外も含む）が既定の場所に戻る** |

「ビューの場所を変える」（カードの「⋯」）と「新しいアイコン・その他」は、VSCode の「ビューの移動」（`workbench.action.moveFocusedView`）にビュー ID を渡して呼ぶ。
カード一覧の下の案内は閉じられる。もう一度出すときは、ツール管理ビューの「…」→「配置の変え方の案内を表示」。

### インストール・更新・アンインストール

1. 拡張のフォルダで `npx @vscode/vsce package` を実行して VSIX を一時フォルダに作る
2. VSCode の組み込みコマンド `workbench.extensions.installExtension` に VSIX を渡して入れる
3. 必要ならウィンドウの再読み込みを案内する。一時フォルダの VSIX は消す

アンインストールは `workbench.extensions.uninstallExtension` を使う。どちらも VSCode の正規の手順なので、
いま開いているエディタ（VSCode / Cursor / Windsurf）にそのまま入り、拡張ビューにも普通に表示される。

「すべて更新」は 1 つずつ順に入れ、最後に 1 回だけ再読み込みを案内する。マネージャー自身は最後に更新する。
ログは出力パネルの「AI Tools」に出る。

### 有効/無効

拡張ごとの設定（例: `aiTools.tools.claudeConfigViewer.enabled`）を切り替える。
無効にするとビューの `when` 句でビューが隠れ、拡張側もその設定を見てステータスバーなどの処理を止める。

VSCode の拡張そのものを無効にする API は無いため、それが必要な場合はカードの「⋯」→「VSCode の拡張ページを開く」から行う。

### 更新の検知

- 起動時に更新があれば、「すべて更新」ボタンつきの通知を 1 回出す
- リポジトリの `vscode-extensions/*/package.json` を監視し、変わったら一覧を更新する。
  ワークスペースの外のフォルダは監視が届かないことがあるため、ウィンドウにフォーカスが戻ったときにも読み直す
- 比べるのはローカルのリポジトリだけ。`git pull` は自分で行う

### 旧バージョン（publisher が `local`）の片付け

以前はスクリプトで拡張フォルダへコピーしていて、publisher が `local` だった
（例: `local.claude-config-viewer`）。新しい拡張（`gitryotaguchi.*`）と同時に入っていると
ビューやコマンドの ID が重複するため、起動時に見つけたら削除するか尋ねる。
インストール時に旧バージョンが残っていれば、確認のうえ先に削除する。

## インストール

[リポジトリを取得](../../README.md#取得)してから、そのルートで実行する。

```bash
node scripts/install-extension.js
```

VSIX を作って `code --install-extension` で入れる。終わったら VSCode で Ctrl+Shift+P → "Developer: Reload Window"。
以降、ほかの自作拡張の追加・更新はツール管理ビューから行う。

初回の起動時に ai-tools リポジトリの場所を尋ねられる（開いているワークスペースがリポジトリならそれが候補になる）。
あとから変えるときは、ツール管理ビューの「…」→「リポジトリの場所を選択」か、設定 `aiTools.repositoryPath` を直接書き換える。

### 前提

- Windows または Mac
- Node.js 24 以上（`npx`）。スクリプトの実行と VSIX の作成に使う。VSCode の起動後に Node.js を入れた場合は、VSCode を再起動して PATH を読み直させる
- VSCode の CLI。PATH の `code` が Cursor を指していることがあるため、スクリプトは既定のインストール先を優先して使う
  - Windows: `%LOCALAPPDATA%\Programs\Microsoft VS Code\bin\code.cmd` → `%ProgramFiles%\Microsoft VS Code\bin\code.cmd` → PATH の `code`
  - Mac: `/Applications/Visual Studio Code.app/Contents/Resources/app/bin/code` → `~/Applications/` の同じ場所 → PATH の `code`
- 拡張ディレクトリは OS を問わず `~/.vscode/extensions`（Cursor は `~/.cursor/extensions`、Windsurf は `~/.windsurf/extensions`）

### VSCode 以外のエディタ

```bash
node scripts/install-extension.js --editor cursor
node scripts/install-extension.js --editor windsurf
```

`cursor` / `windsurf` の CLI が PATH に入っている必要がある。

### 開発中の拡張

VSIX を作らずに拡張ディレクトリへシンボリックリンクを張る `--link` も使える（`npx` 不要）。
Windows で開発者モードが無効かつ管理者でない場合は、権限の要らないジャンクションで張る。リポジトリを編集すれば Reload Window だけで反映される。

```bash
node scripts/install-extension.js --link
node scripts/install-extension.js --name claude-config-viewer --link
```

`--extensions-dir <フォルダ>` で張り先の拡張ディレクトリを変えられる（動作確認用）。

リンクで入れた拡張も、ツール管理ビューには「インストール済み」として出る。
リンクを外すときは `node scripts/uninstall-extension.js --name <フォルダ名>` を使う（リンクだけを外し、リポジトリのフォルダは消さない）。

拡張開発ホスト（拡張のフォルダを開いて F5）でも動かせる。その場合はマネージャーも同じホストに入っている必要がある
（自作拡張は `extensionDependencies` でマネージャーに依存しているため）。

## 設定

| 設定 | 既定値 | 説明 |
| --- | --- | --- |
| `aiTools.repositoryPath` | `""` | ai-tools リポジトリのルート（`vscode-extensions/` を含むフォルダ）。PC ごとに違うので同期しない（`machine` スコープ） |

## 自作拡張の作り方

新しい自作拡張は、最初からマネージャーのサイドバーに入る形で作る。マネージャー側の変更は要らない。

### 決まりごと

1. フォルダは `vscode-extensions/<name>/`。素の JavaScript でビルド工程なしを基本にする
2. `publisher` は `gitryotaguchi`
3. `extensionDependencies` に `gitryotaguchi.ai-tools-manager` を書く（マネージャーが先に有効になる）
4. 自分の `viewsContainers` は持たず、`contributes.views` のキーをマネージャーのコンテナ ID `aiTools` にする
5. 独自フィールド [`aiTools`](#aitools-フィールド) を書く。これがあるとツール管理ビューの一覧に出る
6. 有効/無効の設定 `aiTools.tools.<拡張名の camelCase>.enabled`（boolean、既定 `true`）を自分の
   `contributes.configuration` で宣言し、`aiTools.enabledSetting` にそのキーを書く
   （設定を宣言していないと `when` 句も `aiTools.enable` / `disable` も効かない）
7. ビューの `when` に `config.<その設定キー>` を書く。無効のときは拡張側でも処理（ステータスバー・ポーリング・
   ファイル監視からの更新など）を止める。`vscode.workspace.onDidChangeConfiguration` で切り替える
8. ビュー ID・コマンド ID・設定キーは拡張ごとの接頭辞を付けて、ほかの拡張と重ならないようにする
9. `.vscodeignore` を置く（VSIX に入れないファイルを指定する。vsce の警告も消える）
10. `version` を上げると、ツール管理ビューに「更新あり」が出る
11. リポジトリ直下の README のツール一覧に追記する

### `aiTools` フィールド

| キー | 型 | 必須 | 説明 |
| --- | --- | --- | --- |
| `category` | string | 任意 | 分類。一覧の並び替え（`order` が同じとき）とホバーの表示に使う。既定は `その他` |
| `order` | number | 任意 | 一覧の並び順。小さいほど上。既定は `1000`。マネージャーが `0`、Claude Config Viewer が `10`。新しい拡張は 10 刻みで空いている番号を使う |
| `enabledSetting` | string | 任意 | 有効/無効の設定キー。省略すると有効/無効の切り替えボタンを出さない |
| `icon` | string | 任意 | カードに出すアイコンの、拡張のフォルダからの相対パス。既定は `media/icon.svg`。SVG はテーマの文字色で塗る（`currentColor` の線画にする）。PNG / JPEG はそのまま出す。64 KB まで。無ければ表示名の頭文字を出す |
| `focusView` | string | 任意 | カードを押したときに開くビューの ID。既定は `contributes.views` の最初のビュー |

フィールドがオブジェクトであれば管理対象になる（中身が空の `{}` でもよい）。

### package.json の例

```jsonc
{
  "name": "github-issue-launcher",
  "displayName": "GitHub Issue Launcher",
  "description": "…",
  "version": "0.1.0",
  "publisher": "gitryotaguchi",
  "engines": { "vscode": "^1.80.0" },
  "main": "./extension.js",
  "activationEvents": ["onStartupFinished"],
  "extensionDependencies": ["gitryotaguchi.ai-tools-manager"],
  "aiTools": {
    "category": "GitHub",
    "order": 20,
    "enabledSetting": "aiTools.tools.githubIssueLauncher.enabled"
  },
  "contributes": {
    "views": {
      "aiTools": [
        {
          "id": "githubIssueLauncher.issues",
          "name": "PR / Issue",
          "icon": "media/icon.svg",
          "when": "config.aiTools.tools.githubIssueLauncher.enabled"
        }
      ]
    },
    "configuration": {
      "title": "GitHub Issue Launcher",
      "properties": {
        "aiTools.tools.githubIssueLauncher.enabled": {
          "type": "boolean",
          "default": true,
          "description": "GitHub Issue Launcher を有効にする。AI Tools のツール管理ビューから切り替えられる"
        }
      }
    }
  }
}
```

ビューの `icon` は、ユーザーがビューをアクティビティバーなど別の場所へ移したときに使われる。カードのアイコンと同じ
`media/icon.svg` を指定しておく。

### extension.js での有効/無効の扱い

```js
const ENABLED_SETTING = 'aiTools.tools.githubIssueLauncher.enabled';

/** 拡張が有効かを返す */
function isEnabled() {
    return vscode.workspace.getConfiguration().get(ENABLED_SETTING, true) !== false;
}

// activate の中
context.subscriptions.push(vscode.workspace.onDidChangeConfiguration(event => {
    if (event.affectsConfiguration(ENABLED_SETTING)) { /* 処理を止める・再開する */ }
}));
```

実例は [Claude Config Viewer](../claude-config-viewer/) の `enabledSetting.js` を参照。

### VSIX が作れるか確かめる

マネージャーと同じ引数で、拡張のフォルダで実行する。

```bash
npx --yes @vscode/vsce package --skip-license --allow-missing-repository --no-rewrite-relative-links --out /tmp/test.vsix
```

引数は [`lib/vsixBuilder.js`](lib/vsixBuilder.js) にあり、マネージャーと `scripts/install-extension.js` が共有している。

## 動作の確認状況

実装時に、VSCode 1.149 の本体のコード（`workbench.desktop.main.js`）と VSCode 1.148 の `code` CLI（Windows）で次を確かめた。

| 項目 | 結果 |
| --- | --- |
| 別の拡張のコンテナにビューを入れる | できる。`contributes.views` のキーは `workbench.view.extension.<コンテナ ID>` に解決され、コンテナを持つ拡張が後から登録されてもビューが移される。コンテナが無いときは警告が出てビューはエクスプローラーに入る |
| ビューの `when` での `config.*` | 使える。コンテキストキーの `config.` 接頭辞は設定値をそのまま返し、設定が変わると再評価される |
| `workbench.extensions.installExtension` に VSIX の Uri を渡す | 受け付ける（引数は拡張 ID か Uri） |
| 手作業でコピーした旧拡張の `uninstallExtension` | VSCode が `extensions.json` に登録済みのものは消せる（隔離した拡張フォルダで `code --uninstall-extension` により確認。コマンドと同じ処理を通る）。手元の `local.claude-config-viewer` は登録済みだった |
| マネージャーが無い状態で依存する拡張の VSIX を入れる | `code --install-extension` では失敗せずに入った（VSCode 1.148）。ただしマネージャーが無いと有効化されないので、マネージャーを先に入れる |
| VSIX の作成 | `npx @vscode/vsce package`（上の引数）でマネージャーと Claude Config Viewer の両方が作れる |

次は実際の画面では確かめていない。

- サイドバーでの見た目（ビューの並び順、バッジ、ボタンのアイコン）
- カード一覧の見た目（明るいテーマ・暗いテーマでの色、幅を変えたときの列数、SVG アイコンの塗り）
- 「ビューの場所を変える」で出る VSCode の移動先の候補と、移した後にカードから開けること
- カードのドラッグ＆ドロップと、`vscode.moveViews` での移動（VSCode 1.151 の本体のコードでコマンドの存在と引数 `{ viewIds, destinationId }` は確認済み）
- 拡張機能ホストからの `installExtension` / `uninstallExtension` の実行と、再読み込みの要否の判定
- Cursor / Windsurf での動作
- `extensions.json` に登録されていない手作業のコピーは `uninstallExtension` で消せない。その場合は
  `node scripts/uninstall-extension.js --publisher local` でフォルダを消す

## 既知の制約

- VSIX の作成に Node.js が必要。拡張機能ホストの PATH は VSCode の起動時のものなので、Node.js を入れた後は VSCode を再起動する
- 初回の VSIX 作成は `@vscode/vsce` のダウンロードで数十秒かかることがある
- 新しく入れた拡張は再読み込みなしで動くことがあるが、更新とアンインストールは再読み込みまで古いものが動き続ける
- ツール管理ビューは Webview のため、一度開くまで作られない。更新ありのバッジはツール管理ビューを開いた後から付く（起動時の通知は開かなくても出る）
- ビューの `when` 句のうち、設定（`config.*`）以外の条件は拡張から判定できない。条件を満たさないビューはカードを押しても開かない
- macOS / Linux では未検証（スクリプトは Windows 用）
