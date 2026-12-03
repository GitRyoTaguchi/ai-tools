namespace AITools.Editor.AIBridge
{
    /// <summary> AIへの依頼内容。UnityからAIへ渡す情報はすべてここに載せる </summary>
    public class AIRequest
    {
        /// <summary> AIの役割や守るべきルール </summary>
        public string SystemPrompt;

        /// <summary> 依頼本文。Unity側のデータ(カード情報など)もここへ文字列で埋め込む </summary>
        public string UserPrompt;

        /// <summary> 返答の形を縛るJSON Schema。空ならテキストで返る </summary>
        public string JsonSchema;

        /// <summary> モデル名。空ならプロバイダの既定。IAIProvider.GetAvailableModelsの値を指定する </summary>
        public string Model;

        public int TimeoutSeconds = 120;
    }

    /// <summary> AIからの返答。失敗は例外にせずここへ集約し、呼び出し側が表示を決められるようにする </summary>
    public class AIResponse
    {
        public bool IsSuccess;

        /// <summary> JsonSchema指定時は構造化されたJSON文字列、未指定時は返答テキスト </summary>
        public string Content;

        public string ErrorMessage;

        /// <summary> 成功の応答を生成する </summary>
        public static AIResponse Success(string content)
        {
            return new AIResponse { IsSuccess = true, Content = content };
        }

        /// <summary> 失敗の応答を生成する </summary>
        public static AIResponse Failure(string errorMessage)
        {
            return new AIResponse { IsSuccess = false, ErrorMessage = errorMessage };
        }
    }

    /// <summary> 型付きの返答。JsonSchema付きの依頼をDeserializeした結果を持つ </summary>
    public class AIResponse<T>
    {
        public bool IsSuccess;

        public T Value;

        public string ErrorMessage;
    }
}
