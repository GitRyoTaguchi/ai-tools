namespace AITools.Editor.Uloop.Animation
{
    /// <summary> edit-anim-clipツールの実行結果 </summary>
    public class EditAnimClipResponse : AnimEditResponse
    {
        /// <summary> 空のレスポンスを作る </summary>
        public EditAnimClipResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public EditAnimClipResponse(bool success, string message) : base(success, message)
        {
        }

        /// <summary> バッチの実行結果から作る </summary>
        public EditAnimClipResponse(AnimBatchResult result) : base(result)
        {
        }
    }
}
