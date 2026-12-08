using System.Collections.Generic;
using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> play-animツールの実行結果 </summary>
    public class PlayAnimResponse : UnityCliLoopToolResponse
    {
        public string Message { get; set; }

        /// <summary> 保存したスクリーンショットのパス（プロジェクトルートからの相対パス） </summary>
        public List<string> Images { get; set; }

        /// <summary> Statusなどの結果JSON </summary>
        public string Content { get; set; }

        /// <summary> 空のレスポンスを作る </summary>
        public PlayAnimResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public PlayAnimResponse(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }
}
