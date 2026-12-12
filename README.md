# ai-tools

AI 関連の自作ツール・設定をまとめたリポジトリ。AI 関連のスクリプトや設定を追加する場合はここに集約する。

## ツール一覧

### Unity Editor ツール（パッケージ `com.gitryotaguchi.ai-tools`）

導入方法は [unity-AITools の README](unity-AITools/README.md) を参照。

| ツール | できること |
| --- | --- |
| [uLoop カスタムツール](unity-AITools/Editor/UloopTool/README.md) | Prefab・シーン・アニメーションを AI が CLI から調べて編集する |
| [プロファイラー録画](unity-AITools/Editor/Profiling/README.md) | 重いフレームの前後を自動で保存し、AI に原因を調べさせる |
| [AIBridge](unity-AITools/Editor/AIBridge/README.md) | Unity の Editor ツールから Claude を呼び出す |

### Claude Code・VSCode

| ツール | できること |
| --- | --- |
| [Claude Code の共通設定](claude/README.md) | ルール、スキル、サブエージェント、通知などを `~/.claude` へ配置する |
| [Claude Config Viewer](vscode-extensions/claude-config-viewer/README.md) | VSCode でコンテキスト使用量と Claude の設定一覧を表示する |
| [Issue / PR ランチャー](vscode-extensions/github-issue-launcher/README.md) | VSCode でリポジトリの Issue・PR を確認し、Issue から作業先を選んで Claude Code の対応セッションを起動する |

## 取得

Windows + PowerShell が前提。配置先は `d:\Document\unitygame` で統一している。

```powershell
New-Item -ItemType Directory -Force -Path d:\Document\unitygame
cd d:\Document\unitygame
git clone <このリポジトリのURL> ai-tools
```

clone 先のパスはどこでも構わない（スクリプトは自身の位置からリポジトリのルートを解決する）。
D ドライブが無い PC では `%USERPROFILE%\Document\unitygame` などに読み替える。

Unity のパッケージだけを使う場合は、clone は不要。

## 構成

```
ai-tools/
├── claude/               # ~/.claude へ配置する共通設定
├── scripts/              # インストール・アンインストールのスクリプト
├── unity-AITools/        # Unity パッケージ
└── vscode-extensions/    # VSCode 拡張
```

認証情報（`~/.claude/.credentials.json`）と会話ログは、このリポジトリに含めない。
