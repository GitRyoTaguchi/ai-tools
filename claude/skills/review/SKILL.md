---
name: review
description: コードレビューを単体で実行する。「/review」「レビューして」「差分をチェックして」と言われたときに使う。規約ファイルから静的解析とAIレビュー観点を用意し、code-reviewerサブエージェントに委譲して、結果を報告するだけで、コードの修正は行わない。対象は引数で指定でき、省略時は現在の git diff。
---

# 単体レビュー

静的解析を回してから `code-reviewer` サブエージェントでレビューし、結果をユーザーに報告する。**このスキルではコードを修正しない。**

機械的に判定できる規約は静的解析（自作アナライザ `AIT*`・Microsoft.Unity.Analyzers など）で判定し、AI は静的解析で判定できない観点と、静的解析が挙げた候補の採否だけを見る。
規約の正本は規約ファイル（共通規約は ai-tools パッケージの `CodeRules/common.coderules.json`、プロジェクト規約は `.ai-tools/code-rules.json`）。

## 対象の決め方

引数（`$ARGUMENTS`）に応じてレビュー対象を決める。

| 引数 | 対象 |
|---|---|
| なし | `git diff` と `git status`（未コミットの変更。無ければ直近コミット） |
| ファイル／フォルダのパス | そのパス配下 |
| ブランチ名・コミット範囲 | `git diff <引数>` |

静的解析は、対象のうち変更のある `.cs` ファイルだけに当てる（既存の違反は、そのファイルを触ったときに直す）。

## スクリプト

`~/.claude/skills/review/scripts/` にある。Windows PowerShell 5.1 で動く。Git Bash からは次のように呼ぶ。

```bash
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ~/.claude/skills/review/scripts/<スクリプト名>.ps1 -ProjectRoot "<プロジェクト直下>" -OutDir "<出力先>" ...
```

出力先（`-OutDir`）は、レビューのたびに新しい一時フォルダ（スクラッチパッドなど）を指定する。2つのスクリプトに同じフォルダを渡す。

| スクリプト | 役割 | 終了コード |
|---|---|---|
| `resolve-code-rules.ps1 -Check` | 共通規約とプロジェクト規約をマージし、AI レビュー観点 `review-points.md` と対応表 `rule-map.json` を出力する。`.editorconfig` の管理ブロックが古いかも調べる（`-Check` 付きでは書き換えない） | 0: 成功 / 1: `.editorconfig` が古い / 2: プロジェクト規約が無い / 3: 規約ファイルの誤りなどで解決できない |
| `run-static-analysis.ps1 -Files <a.cs>,<b.cs>` | Unity が生成した csproj を `dotnet build` し、SARIF から対象ファイルの診断をルール別にまとめて `static-analysis.md` / `.json` を出力する。`-Files` を省くと git の差分（`-Base <ブランチ>` で基点を指定）から決める | 0: 解析できた / 4: 解析できない |

## 手順

1. **対象を決める**: 上表で決め、変更のある `.cs` ファイルの一覧を作る。変更も対象も見つからない場合は、ユーザーに対象を確認して終了する。
2. **規約を解決する**: `resolve-code-rules.ps1 -Check` を実行する。
   - 1（`.editorconfig` が古い）: ユーザーに「`-Check` を外して実行すると更新される」と知らせ、そのまま続ける（自動では書き換えない）。
   - 2（プロジェクト規約が無い）・3（解決できない）: 3なら出力されたメッセージをユーザーに伝える。どちらも手順3を飛ばし、手順4で観点を渡さずにレビューする（従来どおり `coding` スキルを基準にする）。
3. **静的解析を実行する**: 対象の `.cs` があれば `run-static-analysis.ps1 -Files ...` を実行する。
   - 「csproj に含まれていない」と出たファイルは、Unity で csproj を再生成（Unity にフォーカスを戻す、または `uloop compile`）してから再実行する。
   - 4（解析できない）: `uloop compile` を実行し、`uloop get-logs` で対象ファイルの警告・エラーを集めて、それを静的解析の結果として扱う（Unity の Console には重大度 suggestion の候補が出ないので、候補は「取得できなかった」と伝える）。
4. **AI レビュー**: Agent ツールで `subagent_type: "code-reviewer"` を起動する。プロンプトには次を含める。
   - レビュー対象（パス、または実行すべき git コマンド）
   - 実装の意図が分かっていれば1〜2行の背景
   - `review-points.md` と `static-analysis.md` のパス（手順2・3を飛ばした場合は「観点・静的解析なし」）
   - 「ファイルの編集はしない。統一フォーマット（0. 静的解析の結果 から始まる）で報告する」
5. **報告**: サブエージェントの報告をそのままユーザーに提示する。要約で削らない。
   末尾に「修正すべき点」の件数を1行で添え、「修正も行う場合は `/implement-with-review` か、指示をください」と案内する。

## 注意

- 未使用コードの指摘があっても、削除はユーザーの確認を取るまで行わない（規約 `UNUSED-03`）。
- `dotnet build` は Unity の外でのビルドなので、Unity の状態（コンパイル中かどうか）に左右されない。ただし、ファイルを追加した直後は csproj が古いことがある。
