using System.Collections.Generic;
using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> edit-objectツールの実行結果 </summary>
    public class ObjectEditResponse : UnityCliLoopToolResponse
    {
        public string Message { get; set; }

        /// <summary> 実行した操作ごとの結果。「[番号] 内容」の形式 </summary>
        public List<string> Results { get; set; }

        /// <summary> 空のレスポンスを作る </summary>
        public ObjectEditResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public ObjectEditResponse(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }
}
