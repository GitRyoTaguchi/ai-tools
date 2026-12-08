using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> anim-detailツールの実行結果 </summary>
    public class AnimDetailResponse : UnityCliLoopToolResponse
    {
        public string Message { get; set; }

        /// <summary> ファイルに保存したときの出力先（プロジェクトルートからの相対パス） </summary>
        public string OutputPath { get; set; }

        /// <summary> Output=Inline のときのJSON </summary>
        public string Content { get; set; }

        /// <summary> 空のレスポンスを作る </summary>
        public AnimDetailResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public AnimDetailResponse(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }
}
