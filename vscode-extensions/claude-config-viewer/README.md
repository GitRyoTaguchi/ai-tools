# Claude Config Viewer

Claude Code を VSCode で使うための個人用拡張。

[← リポジトリの README](../../README.md) / [インストール](#インストール)

## 機能

### 1. コンテキスト使用量のステータスバー表示

画面右下に現在のチャットのコンテキスト使用量を常時表示する。

![ステータスバーのコンテキスト使用量](docs/status-bar.png)

```
$(dashboard) ▓▓▓▓░░░░░░ 44% 88k/200k
```

- 会話が進むと自動で更新される（コマンド入力は不要）
- ホバーで内訳（input / cache read / cache creation / output）・モデル名・セッション名・最終更新時刻を表示
- 使用率が閾値を超えると背景色が変化（既定: 70% で警告色、90% でエラー色）
- クリックするとセッションの選択・手動更新・トランスクリプトを開く操作ができる

VSCode の Claude Code 拡張には `/context` 相当のモーダルはあるが常時表示のインジケータが無く、
`~/.claude/settings.json` の `statusLine` は CLI (TUI) 専用で VSCode 側では描画されない。
それを補うのがこの機能。

### 2. Claude 設定のツリー表示

アクティビティバーの「Claude 設定」から、以下をツリー表示する。クリックでファイルを開ける。

- スキル（`skills/*/SKILL.md`）
- サブエージェント（`agents/*.md`）
- コマンド（`commands/*.md`）
- ルール（`CLAUDE.md` / `CLAUDE.local.md` / `.claude/CLAUDE.md`）

ユーザースコープ（`~/.claude`）とワークスペーススコープ（`<project>/.claude`）の両方を表示する。

## 設定

すべて `claudeConfigViewer.contextUsage.*`。

| 設定 | 既定値 | 説明 |
| --- | --- | --- |
| `enabled` | `true` | ステータスバー表示の有効/無効 |
| `contextWindowSize` | `200000` | コンテキストウィンドウのトークン数。1M コンテキストのモデルを使う場合は `1000000` |
| `pollIntervalMs` | `3000` | トランスクリプトを確認する間隔（ミリ秒）。ウィンドウ非フォーカス時は自動で 4 倍に伸びる |
| `warnThreshold` | `70` | この使用率(%)を超えると警告色 |
| `errorThreshold` | `90` | この使用率(%)を超えるとエラー色 |
| `includeOutputTokens` | `false` | 直近の応答の output トークンを使用量に加算する |
| `includeTerminalSessions` | `false` | ターミナルから起動した `claude` セッションも表示対象にする |

## 動作の仕組み

Claude Code がローカルに書き出すファイルを読んでいる。拡張本体の API は使っていない。

1. `~/.claude/sessions/<pid>.json` から `sessionId` / `cwd` / `entrypoint` を取得し、
   現在のワークスペースに紐づく生存中のセッションを絞り込む（`process.kill(pid, 0)` で生存確認）
2. `~/.claude/projects/*/<sessionId>.jsonl` を探す
   （プロジェクトフォルダ名の変換規則に依存しないよう総当たりで探索し、結果をキャッシュする）
3. ファイル末尾から直近の assistant メッセージを探し、`message.usage` を集計する

```
使用量 = input_tokens + cache_creation_input_tokens + cache_read_input_tokens
```

`includeOutputTokens` が `true` のときのみ `output_tokens` を加算する。

### 実装上の注意

- **サブエージェントの除外**: `isSidechain: true` の行はサブエージェント（Explore / Plan など）の
  ものなので除外する。除外しないとサブエージェント実行中に表示値が跳ねる
- **読み取り幅の拡張**: 末尾 256KB に該当行が無い場合（巨大なツール結果が後ろに積まれている場合）は
  4MB → ファイル全体、と読み取り幅を広げる
- **更新検知**: `fs.watch` は Windows で追記を取りこぼすことがあるため、ポーリングを主・watch を補助と
  している。`mtime` が変わっていなければ再パースしない
- **パース失敗時**: Claude Code の内部フォーマットに依存しているため、読めなかった場合は例外を出さず
  ステータスバーを隠すだけに留める

## 既知の制約

- **複数チャットタブ**: 同一ウィンドウで複数のチャットタブを開いた場合、どのタブがフォーカス中かは
  拡張側から判別できない。既定はトランスクリプトの更新が最も新しいセッションに追従する。
  固定したい場合はステータスバーをクリックしてピン留めする
- **`/context` との差**: `/context` はカテゴリ別の内訳の合計、この拡張は直近リクエストの実トークン数を
  表示するため、数 % のズレが出る
- **コンテキストウィンドウのサイズ**: トランスクリプトに記録されていないため設定値を使う。
  モデルを切り替えても自動追従しない
- macOS / Linux では未検証

## インストール

[リポジトリを取得](../../README.md#取得)してから、そのルートで実行する。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1
```

実行後、VSCode で Ctrl+Shift+P → "Developer: Reload Window"。
インストール先は `%USERPROFILE%\.vscode\extensions\local.claude-config-viewer-<version>` になる。

### 前提

- Windows + PowerShell（スクリプトは Windows 前提。macOS / Linux は後述）
- VSCode（または Cursor / Windsurf）がインストール済みで、**一度は起動している**こと
  - `~/.vscode/extensions` は初回起動時に作られるため、未起動だとスクリプトがエラーになる
- Claude Code CLI がインストール済みで、一度は実行していること
  - 拡張は `~/.claude/sessions` と `~/.claude/projects` を読むため、これらが無いとコンテキスト表示は出ない（ツリー表示は動く）
- Node.js は**不要**。ビルド工程は無く、素の JavaScript をそのまま配置している

### インストール方法の選択

| 方法 | コマンド | 使いどころ |
| --- | --- | --- |
| コピー（既定） | `install-extension.ps1` | 普通に使うだけの PC。管理者権限不要 |
| シンボリックリンク | `install-extension.ps1 -Link` | 拡張を編集する PC。リポジトリを直接編集すれば再インストール不要（Windows の開発者モード有効化、または管理者権限が必要） |

### VSCode 以外のエディタ

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1 -Editor cursor
powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1 -Editor windsurf
```

### macOS / Linux の場合

スクリプトは Windows 用なので、フォルダを手でコピーする。

```bash
# <version> は package.json の version に合わせる
cp -r vscode-extensions/claude-config-viewer \
      ~/.vscode/extensions/local.claude-config-viewer-<version>
```

拡張のコードは `os.homedir()` と `path` を使っているためパス自体は OS 非依存だが、macOS / Linux での動作は未検証。

### アンインストール

```powershell
powershell -ExecutionPolicy Bypass -File scripts\uninstall-extension.ps1
```

`-Link` はリポジトリがシンボリックリンクの参照先になるため、**あとで移動しないパス**に clone すること。

## 更新のしかた

### リポジトリ側を編集した場合

```powershell
git pull
powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1   # 上書き再配置
# VSCode で Developer: Reload Window
```

`-Link` でインストールしてある場合は再インストール不要。Reload Window だけでよい。

### 拡張ディレクトリ側を直接編集してしまった場合

`~/.vscode/extensions/local.claude-config-viewer-<version>` を直接いじると、次回の
`install-extension.ps1` で消えるので、必ずリポジトリ側へ反映してからインストールし直す。

```powershell
Copy-Item "$env:USERPROFILE\.vscode\extensions\local.claude-config-viewer-<version>\*.js" `
          -Destination .\vscode-extensions\claude-config-viewer\ -Force
```

### バージョンを上げる場合

`package.json` の `version` を変更する。インストール先フォルダ名にバージョンが入るため、
`install-extension.ps1` が古いバージョンのフォルダを自動で削除してから配置する。

## 注意点

- この拡張は Marketplace 経由ではなく拡張ディレクトリへの直置きで動かしている。**VSCode の更新や拡張の同期設定によって消えることがある**ため、消えたら `install-extension.ps1` を再実行する
- `~/.claude/sessions/*.json` と `~/.claude/projects/**/*.jsonl` は Claude Code の内部仕様であり、将来フォーマットが変わる可能性がある。変わった場合はコンテキスト使用量の表示が消えるだけで、VSCode の動作には影響しないようにしてある
