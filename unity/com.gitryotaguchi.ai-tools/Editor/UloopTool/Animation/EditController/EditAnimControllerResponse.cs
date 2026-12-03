namespace AITools.Editor.Uloop.Animation
{
    /// <summary> edit-anim-controllerツールの実行結果 </summary>
    public class EditAnimControllerResponse : AnimEditResponse
    {
        /// <summary> 空のレスポンスを作る </summary>
        public EditAnimControllerResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public EditAnimControllerResponse(bool success, string message) : base(success, message)
        {
        }

        /// <summary> バッチの実行結果から作る </summary>
        public EditAnimControllerResponse(AnimBatchResult result) : base(result)
        {
        }
    }
}
