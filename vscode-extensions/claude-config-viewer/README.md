# Claude Config Viewer

Claude Code を VSCode で使うための個人用拡張。[AI Tools マネージャー](../ai-tools-manager/README.md)のサイドバーに入る。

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
- 使用率は Claude Code 本体のゲージと同じ基準で計算する（後述）
- 使用率が閾値を超えると背景色が変化（既定: 50% で警告色、90% でエラー色）
- エディタ領域でアクティブな Claude タブのセッションに自動で切り替わる
- クリックするとセッションの選択・手動更新・トランスクリプトを開く操作ができる

VSCode の Claude Code 拡張には `/context` 相当のモーダルはあるが常時表示のインジケータが無く、
`~/.claude/settings.json` の `statusLine` は CLI (TUI) 専用で VSCode 側では描画されない。
それを補うのがこの機能。

### 2. Claude 設定のツリー表示

アクティビティバーの「AI Tools」の中の「スキル / エージェント / ルール」ビューに、以下をツリー表示する。クリックでファイルを開ける。

- スキル（`skills/*/SKILL.md`）
- サブエージェント（`agents/*.md`）
- コマンド（`commands/*.md`）
- ルール（`CLAUDE.md` / `CLAUDE.local.md` / `.claude/CLAUDE.md`）

ユーザースコープ（`~/.claude`）とワークスペーススコープ（`<project>/.claude`）の両方を表示する。

## 設定

| 設定 | 既定値 | 説明 |
| --- | --- | --- |
| `aiTools.tools.claudeConfigViewer.enabled` | `true` | 拡張全体の有効/無効。`false` でツリービューを隠し、ツリーの更新とステータスバーも止める。AI Tools のツール管理ビューから切り替えられる |

以下はすべて `claudeConfigViewer.contextUsage.*`。

| 設定 | 既定値 | 説明 |
| --- | --- | --- |
| `enabled` | `true` | ステータスバー表示の有効/無効 |
| `contextWindowSizeByModel` | Opus / Sonnet / Haiku 5.5 が `400000` | モデル ID ごとのウィンドウサイズ。そのモデルで `/context` を実行して表示される上限値を指定する |
| `contextWindowSize` | `200000` | 上の指定が無いモデルに使うウィンドウサイズ |
| `pollIntervalMs` | `3000` | トランスクリプトを確認する間隔（ミリ秒）。ウィンドウ非フォーカス時は自動で 4 倍に伸びる |
| `warnThreshold` | `50` | この使用率(%)を超えると警告色 |
| `errorThreshold` | `90` | この使用率(%)を超えるとエラー色 |
| `includeOutputTokens` | `true` | 直近の応答の output トークンを使用量に加算する |
| `includeTerminalSessions` | `false` | ターミナルから起動した `claude` セッションも表示対象にする |

## 動作の仕組み

Claude Code がローカルに書き出すファイルを読んでいる。拡張本体の API は使っていない。

1. `~/.claude/sessions/<pid>.json` から `sessionId` / `cwd` / `entrypoint` を取得し、
   現在のワークスペースに紐づく生存中のセッションを絞り込む（`process.kill(pid, 0)` で生存確認）
2. `~/.claude/projects/*/<sessionId>.jsonl` を探す
   （プロジェクトフォルダ名の変換規則に依存しないよう総当たりで探索し、結果をキャッシュする）
3. ファイル末尾から直近の assistant メッセージを探し、`message.usage` を集計する

```
使用量 = input_tokens + cache_creation_input_tokens + cache_read_input_tokens + output_tokens
100%   = ウィンドウサイズ - 20,000（応答予約） - 13,000（autocompact バッファ）
```

Claude Code 本体（VSCode 拡張の webview）のゲージと同じ式。400k ウィンドウなら 367k が 100% になる。
ウィンドウサイズはモデル自体の上限（1M など）ではなく、`/context` が表示する autocompact の基準値。
`includeOutputTokens` を `false` にすると `output_tokens` を加算しない。

### 表示するセッションの選び方

1. ステータスバーのクリックでピン留めしたセッション
2. エディタ領域でアクティブな Claude タブ（viewType `claudeVSCodePanel`）のラベルとセッション名
   （`sessions/<pid>.json` の `name`）を照合したセッション。照合は完全一致が基本で、25 文字を超える名前は
   本体が「先頭 24 文字 + …」に省略するため、その形のラベルに限り前方一致で照合する。
   Claude 以外のタブに移っても直前の Claude タブのセッションを表示し続ける。照合できない Claude タブに移ったら解除する
3. 上記で決まらなければ、トランスクリプトの更新が最も新しいセッション

タブの切り替えは `tabGroups.onDidChangeTabs` で検知し、取得済みのセッション一覧で照合し直す。
表示対象が変わったときだけ再描画するので、タブ操作のたびにファイルを読み直すことはない。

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

- **サイドバーのチャット**: サイドバー（Webview View）で開いたチャットはタブではないため判別できず、
  更新が最も新しいセッションに追従する。固定したい場合はステータスバーをクリックしてピン留めする。
  また、一度 Claude タブで表示したセッションは、そのセッションが終了するまでサイドバーのチャットより優先される
- **名前の無いセッション**: タブが「Claude Code」のままのセッションは照合できない
- **チャット欄への表示**: 他の拡張の webview には描画できない。チャット欄に常に出したい場合は
  VSCode 設定の `claudeCode.contextUsageThreshold` を `0` にすると Claude Code 本体のゲージが常時表示される
- **`/context` との差**: `/context` はカテゴリ別の内訳の合計、この拡張は直近リクエストの実トークン数を
  表示するため、数 % のズレが出る
- **コンテキストウィンドウのサイズ**: トランスクリプトに記録されていないため `contextWindowSizeByModel` の指定を使う。
  新しいモデルや、`/autocompact` でしきい値を変えた場合は設定を合わせる
- macOS / Linux では未検証

## インストール

[AI Tools マネージャー](../ai-tools-manager/README.md#インストール)を入れてから、サイドバーの「ツール管理」で
Claude Config Viewer の「インストール」ボタンを押す。更新・アンインストールも同じビューから行う。

この拡張は `extensionDependencies` でマネージャーに依存しているため、マネージャーが無いと有効にならない。

### 前提

- Claude Code CLI がインストール済みで、一度は実行していること
  - 拡張は `~/.claude/sessions` と `~/.claude/projects` を読むため、これらが無いとコンテキスト表示は出ない（ツリー表示は動く）
- VSIX の作成に Node.js（`npx`）が必要（マネージャーの前提と同じ）

### 開発中

リポジトリを直接編集しながら使う場合は、シンボリックリンクで入れる（`npx` 不要）。

```bash
node scripts/install-extension.js --name claude-config-viewer --link
```

編集後は VSCode で Developer: Reload Window。外すときは `node scripts/uninstall-extension.js`。

### 0.1.x（publisher が `local`）からの移行

0.1.x は publisher が `local` で、`%USERPROFILE%\.vscode\extensions\local.claude-config-viewer-0.1.0` に
コピーで入れていた。新しい版（`gitryotaguchi.claude-config-viewer`）と同時に入っているとビューとコマンドが重複する。

- マネージャーが起動時に旧版を見つけて削除するか尋ねる。マネージャーからインストールするときも先に削除する
- それで消えない場合（VSCode に登録されていないコピーなど）は、スクリプトでフォルダを消す

```bash
node scripts/uninstall-extension.js --publisher local
```

設定キー（`claudeConfigViewer.contextUsage.*`）は変えていないので、ユーザー設定はそのまま使える。

## 注意点

- Marketplace には公開していない。拡張の同期（Settings Sync）で他の PC に入るとは限らないので、PC ごとにマネージャーから入れる
- `~/.claude/sessions/*.json` と `~/.claude/projects/**/*.jsonl` は Claude Code の内部仕様であり、将来フォーマットが変わる可能性がある。変わった場合はコンテキスト使用量の表示が消えるだけで、VSCode の動作には影響しないようにしてある
