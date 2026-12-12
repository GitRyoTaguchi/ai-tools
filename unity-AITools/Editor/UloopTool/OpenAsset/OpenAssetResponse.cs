using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.OpenAsset
{
    /// <summary> open-assetツールの実行結果 </summary>
    public class OpenAssetResponse : UnityCliLoopToolResponse
    {
        public string Message { get; set; }

        /// <summary> 選択したGameObjectの階層パス。アセット自体を選択したとき、GameObjectが見つからなかったときは空 </summary>
        public string SelectedPath { get; set; } = "";

        /// <summary> 空のレスポンスを作る </summary>
        public OpenAssetResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public OpenAssetResponse(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }
}
