# Claude Code の共通設定

どのプロジェクトでも使う Claude Code の設定一式。インストールすると `~/.claude` へコピーされる。

[← リポジトリの README](../README.md)

## 内容

| ファイル | 役割 |
| --- | --- |
| [`CLAUDE.md`](CLAUDE.md) | 全プロジェクト共通のルール |
| [`skills/coding`](skills/coding/SKILL.md) | コーディング規約の説明（正本は[規約ファイル](../unity-AITools/CodeRules/README.md)） |
| [`skills/review`](skills/review/SKILL.md) | `/review`。差分に静的解析をかけてからレビューし、報告する（修正はしない） |
| [`skills/review/scripts`](skills/review/scripts) | 規約ファイルの解決（`.editorconfig`・AI レビュー観点の生成）と、`dotnet build` による静的解析のスクリプト |
| [`skills/implement-with-review`](skills/implement-with-review/SKILL.md) | `/implement-with-review`。実装からレビュー、修正までを続けて行う |
| [`agents/code-reviewer.md`](agents/code-reviewer.md) | レビュー専門のサブエージェント |
| [`notify.js`](notify.js) | 完了時と入力待ちのときに OS の通知を出す（Windows: 通知領域のバルーン / Mac: `osascript` / Linux: `notify-send`） |
| [`statusline.js`](statusline.js) | CLI のステータスラインにモデル名とコンテキスト使用量を出す |
| [`settings.template.json`](settings.template.json) | `settings.json` のひな形 |

プロジェクト固有のルール（ルート名前空間など）は、ここではなく各プロジェクトの規約ファイル（`.ai-tools/code-rules.json`）か `CLAUDE.md` に書く。

## インストール

リポジトリのルートで実行する（Node.js 24 以上が必要）。

```bash
node scripts/install-claude.js
```

- 内容が異なる既存ファイルは、`~/.claude/backups/ai-tools-<日時>/` へ退避してから上書きする。
- `settings.json` は、無い場合だけひな形から作る。

既存の `settings.json` もひな形で置き換える場合は、`--overwrite-settings` を付ける。
`--target <フォルダ>` で配置先を変えられる（動作確認用。既定は `~/.claude`）。
ひな形はすべての Bash コマンドを許可する（`Bash(*)`。一部の危険なコマンドは拒否）ので、内容を確認してから使う。

### PowerShell 版から移行する場合

以前の PowerShell 版（`notify.ps1`・`statusline.ps1`）を使っていた `settings.json` は、スクリプトを入れ直しても書き換わらない。
`node scripts/install-claude.js` を実行したあと、`~/.claude/settings.json` の次の2か所をひな形に合わせて直す（または `--overwrite-settings` で置き換える）。

| 設定 | 新しいコマンド |
| --- | --- |
| `statusLine.command` | `node "<ホーム>/.claude/statusline.js"` |
| `hooks.Stop` / `hooks.Notification` の `command` | `node "<ホーム>/.claude/notify.js" --event stop`（Notification は `--event notification`） |

`~/.claude` に残った古い `.ps1` は使われなくなるので、消してよい。

## 更新

このリポジトリを正とする。`~/.claude` 側を直接編集した場合は、`claude/` へ反映する。
