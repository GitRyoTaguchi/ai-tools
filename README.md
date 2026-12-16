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
| [コード規約と静的解析](unity-AITools/CodeRules/README.md) | 規約ファイルから自作 Roslyn アナライザの設定と AI レビュー観点を作り、Unity・VSCode・`/review` で同じ規約を判定する |

### Claude Code

| ツール | できること |
| --- | --- |
| [Claude Code の共通設定](claude/README.md) | ルール、スキル、サブエージェント、通知などを `~/.claude` へ配置する |

### VSCode 拡張

自作の VSCode 拡張は、アクティビティバーの「AI Tools」1 つにまとめて表示する。
最初に [AI Tools マネージャー](vscode-extensions/ai-tools-manager/README.md#インストール)だけをスクリプトで入れ、
ほかの拡張はマネージャーのサイドバーからインストール・更新する（Node.js が必要）。

```bash
node scripts/install-extension.js
```

| ツール | できること |
| --- | --- |
| [AI Tools](vscode-extensions/ai-tools-manager/README.md) | 自作拡張のインストール・更新・アンインストールと表示の有効/無効をまとめて管理する |
| [Claude Config Viewer](vscode-extensions/claude-config-viewer/README.md) | VSCode でコンテキスト使用量と Claude の設定一覧を表示する |
| [Issue / PR ランチャー](vscode-extensions/github-issue-launcher/README.md) | VSCode でリポジトリの Issue・PR を確認し、Issue から作業先を選んで Claude Code の対応セッションを起動する |
| [Unity Asset Usages](vscode-extensions/unity-asset-usages/README.md) | C# スクリプトを使っている Prefab・シーン・アセットを VSCode に表示し、Unity で開く |

新しい拡張を作るときは [自作拡張の作り方](vscode-extensions/ai-tools-manager/README.md#自作拡張の作り方) に従う。

## 動作環境

- Windows・Mac（Linux でも動くように書いているが、確かめていない）
- Node.js 24 以上（CI で確認しているバージョン）。管理スクリプトと VSCode 拡張の VSIX 作成に使う
- .NET SDK（静的解析とアナライザのビルドを使う場合だけ）

管理スクリプト（`scripts/`・`claude/` の `.js`・`analyzers/build.js`）は Node.js の標準モジュールだけで書いている。
OS ごとの違い（エディタの CLI と拡張ディレクトリの場所、通知の方法、シンボリックリンク、`.cmd` の起動など）はスクリプトの中で吸収する（[scripts/lib/platform.js](scripts/lib/platform.js)）。

## 取得

配置先は `d:\Document\unitygame` で統一している（Windows の場合）。

```bash
mkdir -p /d/Document/unitygame
cd /d/Document/unitygame
git clone <このリポジトリのURL> ai-tools
```

clone 先のパスはどこでも構わない（スクリプトは自身の位置からリポジトリのルートを解決する）。
D ドライブが無い PC や Mac では `~/Document/unitygame` などに読み替える。

Unity のパッケージだけを使う場合は、clone は不要。

## 構成

```
ai-tools/
├── analyzers/            # 自作 Roslyn アナライザのソースとテスト
├── claude/               # ~/.claude へ配置する共通設定
├── scripts/              # インストール・アンインストールのスクリプト（Node.js）
├── tests/                # 管理スクリプトのテスト（node:test）
├── unity-AITools/        # Unity パッケージ
└── vscode-extensions/    # VSCode 拡張（ai-tools-manager がほかの拡張をまとめる）
```

認証情報（`~/.claude/.credentials.json`）と会話ログは、このリポジトリに含めない。

## 管理スクリプトのテスト

```bash
node --test tests/*.test.js
```

`dotnet` があれば、静的解析（`dotnet build` + SARIF）のテストも実行する（無ければ飛ばす）。
GitHub Actions（[.github/workflows/cross-platform-tests.yml](.github/workflows/cross-platform-tests.yml)）で、Windows と Mac の両方でテストとアナライザのビルドを回せる。自動では動かないので、スクリプト・規約・アナライザを変えたときに Actions タブの「管理スクリプトとアナライザのテスト（Windows / Mac）」から「Run workflow」で手動実行する。
