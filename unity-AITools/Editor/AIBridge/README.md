# AIBridge

Unity の Editor ツールから AI を呼び出すための窓口。文章の生成や、決まった形のデータの生成に使う。

[← パッケージの README](../../README.md)

## 前提

その PC に Claude Code CLI が導入され、ログイン済みであること。呼び出した分は Claude の利用量に含まれる。

Unity から `claude` が見つからない場合は、フルパスを指定する。

```csharp
ClaudeCliProvider.ExecutablePath = @"C:\path\to\claude.exe";
```

## 使い方

Editor 用のコードから呼ぶ。asmdef を分けている場合は `AITools.Editor.AIBridge` を参照に追加する。

```csharp
using AITools.Editor.AIBridge;

var response = await AIClient.RequestAsync(new AIRequest
{
    SystemPrompt = "カードゲームの説明文を書く",
    UserPrompt = "炎の剣の説明を 1 文で",
});

if (response.IsSuccess)
{
    Debug.Log(response.Content);
}
else
{
    Debug.LogError(response.ErrorMessage);
}
```

型を指定して受け取る場合は、`JsonSchema` を指定して `RequestAsync<T>` を使う。結果は `response.Value` に入る。

## 指定できる項目

| `AIRequest` | 内容 |
| --- | --- |
| `SystemPrompt` | AI の役割やルール |
| `UserPrompt` | 依頼の本文 |
| `JsonSchema` | 返答の形。空ならテキストで返る |
| `Model` | `AIClient.GetAvailableModels()` の値。空なら既定のモデル |
| `TimeoutSeconds` | 待つ時間の上限（既定 120 秒） |

AI にはファイル操作などのツールを渡さないので、返るのは文章かデータだけ。失敗は例外ではなく `IsSuccess` と `ErrorMessage` で返る。

## 実行先の差し替え

`IAIProvider` を実装して `AIClient.Provider` に設定すると、別の AI やテスト用の代わりに切り替えられる。
