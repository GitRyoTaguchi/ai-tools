using System.Collections.Generic;
using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> アニメーション編集ツール共通の実行結果 </summary>
    public class AnimEditResponse : UnityCliLoopToolResponse
    {
        public string Message { get; set; }

        /// <summary> 実行した操作ごとの結果。「[番号] 内容」の形式 </summary>
        public List<string> Results { get; set; }

        /// <summary> 保存はしたが確認してほしい点（Motion未設定のステート、存在しないパラメータを参照する条件など） </summary>
        public List<string> Warnings { get; set; }

        /// <summary> 空のレスポンスを作る </summary>
        public AnimEditResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public AnimEditResponse(bool success, string message)
        {
            Success = success;
            Message = message;
        }

        /// <summary> バッチの実行結果から作る </summary>
        public AnimEditResponse(AnimBatchResult result)
        {
            Success = result.Success;
            Message = result.Message;
            Results = result.Results;
            Warnings = result.Warnings;
        }
    }
}
