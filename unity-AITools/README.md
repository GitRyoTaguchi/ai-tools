# unity-AITools

AI と連携する Unity Editor ツールのパッケージ（`com.gitryotaguchi.ai-tools`）。すべて Editor 専用で、ビルドには含まれない。

[← リポジトリの README](../README.md)

## ツール一覧

| ツール | できること | 追加で必要なもの |
| --- | --- | --- |
| [uLoop カスタムツール](Editor/UloopTool/README.md) | Prefab・シーン・アニメーションを CLI から調べて編集する | `uloop` CLI |
| [プロファイラー録画](Editor/Profiling/README.md) | 重いフレームの前後を保存する | なし |
| [AIBridge](Editor/AIBridge/README.md) | Editor ツールから Claude を呼び出す | Claude Code CLI |
| [コード規約と静的解析](CodeRules/README.md) | 規約ファイルに沿った Roslyn アナライザの診断をコンパイル時に出す | プロジェクト規約 `.ai-tools/code-rules.json` |

## 導入

1. `Packages/manifest.json` に追加する（非公開リポジトリなので Git の認証が必要）。

   ```json
   {
     "scopedRegistries": [
       {
         "name": "OpenUPM",
         "url": "https://package.openupm.com",
         "scopes": ["io.github.hatayama.uloopmcp"]
       }
     ],
     "dependencies": {
       "com.gitryotaguchi.ai-tools": "https://github.com/GitRyoTaguchi/ai-tools.git?path=/unity-AITools"
     }
   }
   ```

   依存している [unity-cli-loop](https://github.com/hatayama/unity-cli-loop)（`io.github.hatayama.uloopmcp`）は OpenUPM から自動で入る。
   `scopedRegistries` が無いと解決に失敗する。ただし、すでに unity-cli-loop を Git の URL で直接指定しているプロジェクトでは不要。

2. その PC に `uloop` コマンドが無ければ、`Window > Unity CLI Loop > Settings` の **Install CLI** を押す（PC ごとに 1 回）。
3. `uloop skills install --claude` でスキルをプロジェクトへ配置する。
4. プロジェクトの `.gitignore` に `/ProfilerCaptures/` を追加する。
5. コード規約の静的解析を使う場合は、[コード規約と静的解析](CodeRules/README.md#プロジェクトへの導入) の手順でプロジェクト規約を作る。

## このパッケージを編集する場合

利用側の `manifest.json` の参照を、一時的に `file:<ai-tools の絶対パス>/unity-AITools` に切り替える。
ファイルを追加したときは、Unity が作る `.meta` も一緒にコミットする（無いと Git 参照で無視される）。
