# Issue / PR ランチャー

VSCode で開いているリポジトリの Issue・PR を一覧・確認し、Issue から Claude Code の対応セッションを起動する拡張。

[← リポジトリの README](../../README.md) / [インストール](#インストール) / [仕様（Issue #7）](https://github.com/GitRyoTaguchi/ai-tools/issues/7)

## できること

- ワークスペースに開いている GitHub のリポジトリすべての、Issue / PR の一覧（ラベル・担当・CI・レビュー状態・未解決コメント数）と、メイン / worktree の空き状況
- 詳細表示（本文・コメント・CI チェック・レビュー・インラインレビューコメント。コメントのファイル名からローカルの該当行へ飛べる）
- Issue の「対応」: 作業先ワークスペースを選ぶ → 作業ブランチを作る → プロンプト入りの Claude Code セッションを開く
- PR の「対応」: レビュー指摘に対応 / レビューする / CI 失敗を直す（CI 失敗時のみ）
- ブラウザで開く / URL をコピー / フィルタ / 定期更新

Issue・PR の作成や編集、コメント投稿、worktree の作成・削除はしない（gh や Claude に任せる）。

## 画面

ビューは AI Tools マネージャー（`gitryotaguchi.ai-tools-manager`）のコンテナ `aiTools` の中に「Issue / PR」として出る。

```
Issue / PR                     3 リポジトリ                  [フィルタ] [更新]
├─ ▼ owner/game-project        Issue 1 · PR 0
│   ├─ Issue 1
│   │   └─ #9 コードレビューの厳密化…   enhancement · 2026/12/12 08:36   [対応] [ブラウザ]
│   ├─ PR 0
│   └─ ワークスペース 2
│       ├─ メイン       develop · 変更あり(1) · 使用中
│       └─ Worktree1   worktree/Worktree1 · クリーン · 空き       [新しいウィンドウで開く]
├─ ▶ owner/unity-core          Issue 0 · PR 0
└─ ▶ owner/ai-tools            Issue 2 · PR 1
```

- 行をクリックすると詳細が開く。右クリックで「URL をコピー」など
- 見出しの横に、リポジトリ名（複数ならリポジトリ数）と、既定から変えているフィルタが出る

### 複数のリポジトリ

マルチルートのワークスペースでは、開いているフォルダのうち GitHub のリポジトリをすべて、リポジトリごとの節に出す。

- 同じリポジトリのフォルダ（メインと worktree を両方開いている場合など）は 1 つにまとめる。
  gh と git は、メインの worktree のフォルダが開かれていればそこで、無ければワークスペースで先に出てくるフォルダで実行する
- Git ではない・GitHub ではないフォルダは出さない（理由は出力パネルの「Issue / PR ランチャー」に書く）
- リポジトリが 1 つだけのときは、リポジトリの節を省いて Issue / PR / ワークスペースを直接出す
- 最初のリポジトリだけ開いた状態で出し、以降の開閉は VSCode が覚える
- 1 つのリポジトリで取得に失敗しても、ほかのリポジトリは表示する（失敗したリポジトリの節にエラーを出す）
- 「対応」や詳細の表示は、その項目のリポジトリのフォルダとワークスペースを使う
- フィルタは全リポジトリ共通。同時に取得するのは 4 リポジトリまで
- 出したくないリポジトリは、ビューの「…」→「表示するリポジトリを選択」で外す（設定 `hiddenRepositories` に書かれる）

## 「対応」の流れ（Issue）

1. **作業先の選択**: メイン＋worktree の一覧から選ぶ。空いているものが先頭で、先頭の空きに「推奨」が付く
   - 空き = 未コミット変更なし ＋ 動作中の Claude セッションなし ＋ 待機ブランチ（既定 `worktree/*`）にいる
   - 動作中のセッションがあるワークスペースを選ぶと確認が出る
2. **作業ブランチの準備**: ブランチ名（既定 `feature/issue-{number}-{slug}`）を確認・編集する
   - 同名ブランチがあれば `git switch`（再開扱い）、無ければ `git fetch origin <base>` → `git switch --no-track -c <ブランチ> origin/<base>`
   - 作業先に未コミット変更がある場合はブランチを作らず、今のブランチのまま起動するか確認する
3. **セッションの起動**: プロンプトを入れた Claude Code のチャットタブを開く。**送信はユーザーが Enter を押す**
   - 作業先が今のウィンドウのフォルダなら、そのまま開く
   - 別の worktree なら、そのフォルダを VSCode のウィンドウで開き、開いた側のウィンドウで起動する（下記「別ウィンドウへの受け渡し」）

既定のプロンプトは先頭が `/plan` なのでプランモードで始まる。Issue 本文はプロンプトに埋め込まず、Claude に `gh issue view` で読ませる。
プロンプトには「ワークスペースとブランチはユーザーが選択済み」と書いてあるので、グローバル CLAUDE.md の「実装前にワークスペースを確認する」ルールと二重に確認されない。

## 「対応」の流れ（PR）

| 操作 | 出る条件 | プロンプト（既定） |
| --- | --- | --- |
| レビュー指摘に対応 | 作成者が対象内 | `gh pr view` と `gh api .../pulls/{n}/comments` で指摘を確認し、方針を一覧にしてから修正 |
| レビューする | 常に | `/review PR #{n} ({url})` |
| CI 失敗を直す | 作成者が対象内 かつ CI が失敗 | `gh pr checks` / `gh run view --log-failed` で原因を調べてから修正 |

作業先は、PR の head ブランチを checkout 中のワークスペース。無ければワークスペースを選ばせて `gh pr checkout` する（未コミット変更があれば中止）。

## 別ウィンドウへの受け渡し

Claude Code のチャットタブ（`vscode://anthropic.claude-code/open?prompt=...`）は**フォーカス中のウィンドウのフォルダ**でしか開けない。
そのため作業先が別のフォルダのときは次のように受け渡す。

1. 起動要求（フォルダ・プロンプト・時刻）を拡張の globalStorage 配下の `pending-launches.json` に書く
2. `vscode.openFolder`（新しいウィンドウ）でそのフォルダを開く
3. 開いた側のウィンドウでこの拡張が起動時（既に開いていたウィンドウならフォーカス取得時）に要求を拾い、チャットタブを開く

要求は 5 分で期限切れになる。仕様案では globalState を使う想定だったが、他のウィンドウで書いた値が即座に見える保証が無いのでファイルにした。

## 設定

有効/無効以外は `githubIssueLauncher.*`。

| 設定 | 既定値 | 説明 |
| --- | --- | --- |
| `aiTools.tools.githubIssueLauncher.enabled` | `true` | 拡張を有効にする。`false` にするとビューを隠し、一覧の定期更新と別ウィンドウからの起動要求の受け取りも止める。AI Tools のツール管理ビューから切り替えられる |
| `hiddenRepositories` | `[]` | 一覧に出さないリポジトリ（`owner/name`）。「表示するリポジトリを選択」で書き換わる（ワークスペースを開いていればワークスペースの設定に書く） |
| `launchMode` | `chatTab` | `chatTab`: チャットタブをプロンプト入力済みで開く（送信は手動）/ `terminal`: 統合ターミナルで `claude` CLI を起動（プロンプトは即送信される） |
| `terminalCommand` | `claude` | `terminal` のときに起動する CLI。PATH に無ければフルパス |
| `terminalArgs` | `["--permission-mode", "plan"]` | `terminal` のときの引数（末尾にプロンプトが付く）。即送信されるので既定はプランモード |
| `promptTemplate.issue` | 上記のとおり | Issue の「対応」のプロンプト |
| `promptTemplate.pullRequestFix` / `pullRequestReview` / `pullRequestCiFix` | 上記のとおり | PR の各操作のプロンプト |
| `branchTemplate` | `feature/issue-{number}-{slug}` | 作業ブランチ名。`{slug}` はタイトルの英数字のみ（無ければ番号だけになる） |
| `baseBranch` | （空） | 作業ブランチの作成元。空ならリモートの既定ブランチ。リポジトリごとにワークスペース設定で変える |
| `idleBranchPatterns` | `["worktree/*"]` | 空きとみなす待機ブランチの glob（`*` は `/` 以外、`**` は `/` を含む） |
| `refreshIntervalMinutes` | `5` | ビュー表示中の自動更新間隔（分）。0 で無効 |
| `allowedAuthorAssociations` | `["OWNER", "MEMBER", "COLLABORATOR"]` | 「対応」を出す作成者の種別（GitHub の `authorAssociation`） |

プロンプトのテンプレートで使えるプレースホルダ: `{repo}`（owner/name）`{number}` `{title}` `{url}` `{branch}` `{workspace}`（名前とパス）。

## フィルタ

ビュー見出しのフィルタボタンから変える。ワークスペースごとに保存される。

- 状態（Open / Closed / すべて）… Issue・PR 共通
- Issue の担当（全員 / 自分 / 未割り当て）
- PR の範囲（すべて / 自分の PR / レビュー依頼されたもの）、Draft を含めるか
- ラベル（カンマ区切り）、検索文字列（GitHub の検索構文をそのまま書ける）… Issue・PR 共通

一覧は Issue・PR それぞれ更新日の新しい順に 50 件まで。超えた分は見出しに「表示数/総数」で出る。

## セキュリティ

公開リポジトリでは、第三者が書いた Issue・コメントがそのまま Claude への指示として流れ込む（プロンプトインジェクション）おそれがある。

- Issue 本文やコメントはプロンプトに埋め込まない
- チャットタブ方式は自動送信されない。ターミナル方式は即送信されるので、既定でプランモードで起動する
- 「対応」（PR のレビュー指摘対応・CI 修正も）は `allowedAuthorAssociations` の作成者だけに出す。「レビューする」は誰の PR にも出す（既定のプロンプトには PR タイトルを入れていない）
- 詳細の Webview は GitHub がサニタイズした `bodyHTML` を表示し、CSP で自前のスクリプト以外を禁止している

## 動作の仕組み

- **データ取得**: `gh api graphql`。`gh issue list --json` には作成者の種別（`authorAssociation`）が無いため GraphQL にした。
  Issue と PR の一覧は 1 回の呼び出しでまとめて取る。インラインのレビューコメントは `reviewThreads` から取る（解決済みかどうかも分かる）
- **リポジトリの特定**: ワークスペースの各フォルダで `gh repo view` と `git worktree list --porcelain`（同じリポジトリをまとめ、メインの worktree を探すため）。
  結果はフォルダごとに覚え、ワークスペースのフォルダが変わったときだけ調べ直す
- **ワークスペース一覧**: `git worktree list --porcelain` と、各ワークスペースの `git status --porcelain`
- **動作中のセッション**: `~/.claude/sessions/<pid>.json` の `cwd`（プロセスが生きているものだけ）。入れ子の worktree は最も深く一致するものに数える。
  Claude Code の内部仕様なので、読めなければ「セッション不明」と表示し、空き判定には使わない

## 既知の制約・未検証の点

- **別ウィンドウへの受け渡しは手で確かめていない**: 特に、作業先を**既に別のウィンドウで開いている**場合に `vscode.openFolder` がそのウィンドウを前面に出すか。
  VSCode は同じフォルダを開いているウィンドウがあればそれを前面に出す作りのはずだが、前面に出なかった場合は、そのウィンドウをクリックしてフォーカスすれば起動する（5 分以内）
- **チャットタブを開くときの確認ダイアログ**: `vscode://` の URI を拡張から開くと、VSCode が「拡張機能にこの URI を開くことを許可しますか？」と確認することがある。
  出た場合は「今後確認しない」にチェックを入れる
- **ターミナル方式**: シェルを経由せず `claude` を直接起動する（改行や引用符をエスケープせずに渡すため）。`claude` が終了するとターミナルも閉じる。
  ターミナルから起動したセッションに VSCode の差分表示などの IDE 連携が効くかは未検証
- **セッションの判定**: セッションの `cwd` は起動時のフォルダなので、セッションの途中で `cd` した先は判定できない
- **ワークスペースに開いていないリポジトリ**は出せない（フォルダを追加すれば出る）
- AI Tools マネージャーが入っていないと、`extensionDependencies` のためこの拡張は有効にならない
- macOS / Linux では未検証

## インストール

[AI Tools マネージャー](../ai-tools-manager/README.md#インストール)を入れてから、サイドバーの「ツール管理」で
Issue / PR ランチャーの「インストール」ボタンを押す。更新・アンインストール・有効/無効の切り替えも同じビューから行う。

この拡張は `extensionDependencies` でマネージャーに依存しているため、マネージャーが無いと有効にならない。

### 開発中

リポジトリを直接編集しながら使う場合は、シンボリックリンクで入れる（`npx` 不要）。

```bash
node scripts/install-extension.js --name github-issue-launcher --link
```

編集後は VSCode で Developer: Reload Window。外すときは `node scripts/uninstall-extension.js --name github-issue-launcher`。

### 前提

- [gh CLI](https://cli.github.com/) がインストール済みで、`gh auth login` 済みであること
- git が PATH にあること
- Claude Code の VSCode 拡張（`anthropic.claude-code`）。`launchMode` が `terminal` のときは `claude` CLI
- VSIX の作成に Node.js（`npx`）が必要（マネージャーの前提と同じ）。拡張自体はビルド工程なしの素の JavaScript

## 手で確かめる手順

1. ツール管理ビューからインストールし、必要なら Reload Window。マネージャーのサイドバーに「Issue / PR」が出て、Issue・PR・ワークスペースが並ぶこと。ツール管理ビューで無効にするとビューが消えること
2. Issue 行をクリック → 詳細が開き、本文・コメントが読めること。PR ならインラインコメントのファイル名で該当行が開くこと
3. **今のウィンドウ**のフォルダを作業先にして Issue の「対応」→ ブランチが作られ、チャットタブがプロンプト入力済みで開くこと（自動送信されないこと）
4. **別の worktree（どのウィンドウでも開いていない）**を作業先にして「対応」→ 新しいウィンドウが開き、そこでチャットタブが開くこと
5. **別の worktree（既に別ウィンドウで開いている）**を作業先にして「対応」→ そのウィンドウが前面に出てチャットタブが開くこと。前面に出なければ、そのウィンドウをクリックしたときに開くこと
6. `launchMode` を `terminal` にして 3 を繰り返し、ターミナルで `claude` がプランモードで起動すること
