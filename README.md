# ai-tools

AI 関連の自作ツール・設定をまとめたリポジトリ。

現在は Claude Code 用の VSCode 拡張のみ。今後 AI 関連のスクリプトや設定を追加する場合もここに集約する。

## 構成

```
ai-tools/
├── README.md                          # このファイル（移植手順を含む）
├── scripts/
│   ├── install-extension.ps1          # 拡張をエディタへインストール
│   └── uninstall-extension.ps1        # 拡張をアンインストール
└── vscode-extensions/
    └── claude-config-viewer/          # VSCode 拡張本体
        ├── README.md                  # 機能と設定の説明
        ├── package.json
        ├── extension.js               # 設定ツリービュー
        ├── contextUsage.js            # コンテキスト使用量のステータスバー表示
        └── media/icon.svg
```

## 収録している拡張

### Claude Config Viewer

Claude Code を VSCode で使うための個人用拡張。

- **コンテキスト使用量をステータスバーに常時表示**（`▓▓▓▓░░░░░░ 44% 88k/200k`）。VSCode の Claude Code 拡張には常時表示のインジケータが無いため、毎回 `/context` を打たなくても済むようにするのが主目的
- スキル / サブエージェント / コマンド / CLAUDE.md をサイドバーにツリー表示

詳細は [vscode-extensions/claude-config-viewer/README.md](vscode-extensions/claude-config-viewer/README.md) を参照。

---

## 他の PC への移植手順

### 前提

- Windows + PowerShell（スクリプトは Windows 前提。macOS / Linux は後述）
- VSCode（または Cursor / Windsurf）がインストール済みで、**一度は起動している**こと
  - `~/.vscode/extensions` は初回起動時に作られるため、未起動だとスクリプトがエラーになる
- Claude Code CLI がインストール済みで、一度は実行していること
  - 拡張は `~/.claude/sessions` と `~/.claude/projects` を読むため、これらが無いとコンテキスト表示は出ない（ツリー表示は動く）
- Node.js は**不要**。ビルド工程は無く、素の JavaScript をそのまま配置している

### 手順

```powershell
# 1. リポジトリを取得（配置先は d:\dev で統一している）
New-Item -ItemType Directory -Force -Path d:\dev
cd d:\dev
git clone <このリポジトリのURL> ai-tools
cd ai-tools

# 2. 拡張をインストール
powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1

# 3. VSCode で Ctrl+Shift+P → "Developer: Reload Window"
```

インストール先は `%USERPROFILE%\.vscode\extensions\local.claude-config-viewer-<version>` になる。

clone 先のパス自体はどこでも構わない（スクリプトは自身の位置から相対でリポジトリルートを解決する）。
D ドライブが無い PC では `%USERPROFILE%\dev` などに読み替える。ただし `-Link` を使う場合は
シンボリックリンクの参照先になるため、**あとで移動しないパス**を選ぶこと。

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

---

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

---

## 注意点

- この拡張は Marketplace 経由ではなく拡張ディレクトリへの直置きで動かしている。**VSCode の更新や拡張の同期設定によって消えることがある**ため、消えたら `install-extension.ps1` を再実行する
- `~/.claude/sessions/*.json` と `~/.claude/projects/**/*.jsonl` は Claude Code の内部仕様であり、将来フォーマットが変わる可能性がある。変わった場合はコンテキスト使用量の表示が消えるだけで、VSCode の動作には影響しないようにしてある
- 認証情報（`~/.claude/.credentials.json`）や会話ログはこのリポジトリには含めない
