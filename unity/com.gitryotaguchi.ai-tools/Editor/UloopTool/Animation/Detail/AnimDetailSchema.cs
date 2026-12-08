using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> 結果の返し方 </summary>
    public enum AnimDetailOutputMode
    {
        File = 0,
        Inline = 1,
    }

    /// <summary>
    /// anim-detailツールのパラメータ。ClipPath、または ControllerPath + Clip でClipの詳細、
    /// ControllerPath だけでControllerの詳細、BindingsRoot でカーブに指定できるプロパティの一覧を返す
    /// </summary>
    public class AnimDetailSchema : UnityCliLoopToolSchema
    {
        /// <summary> 対象のAnimatorControllerのパス </summary>
        public string ControllerPath { get; set; } = "";

        /// <summary> 対象の独立した.animのパス </summary>
        public string ClipPath { get; set; } = "";

        /// <summary> Controllerのサブアセットとして持つClipの名前（ControllerPathと併用） </summary>
        public string Clip { get; set; } = "";

        /// <summary> Controllerの詳細で、このレイヤーだけ出す </summary>
        public string Layer { get; set; } = "";

        /// <summary> Clipの詳細でカーブのキーも出すか。falseならキー数と時間の範囲のみ </summary>
        public bool IncludeKeys { get; set; } = false;

        /// <summary> Clipの詳細に、そのClipを参照しているアセットの一覧を含めるか（独立した.animのみ） </summary>
        public bool FindReferences { get; set; } = false;

        /// <summary> カーブに指定できるプロパティを調べる起点。シーン上のオブジェクトの階層パス、またはPrefabのアセットパス（Animatorを持つルート） </summary>
        public string BindingsRoot { get; set; } = "";

        /// <summary> BindingsRootからの相対パス。ここから先のオブジェクトのプロパティだけ出す。省略するとBindingsRoot自身 </summary>
        public string BindingsTarget { get; set; } = "";

        /// <summary> Bindingsを特定のコンポーネント型に絞る（例: SpriteRenderer） </summary>
        public string BindingsComponentType { get; set; } = "";

        /// <summary> 結果をファイルに保存するか、レスポンスに直接載せるか </summary>
        public AnimDetailOutputMode Output { get; set; } = AnimDetailOutputMode.File;

        /// <summary> 出力するJSONファイルのパス（プロジェクトルートからの相対パス、または絶対パス）。指定するとOutputに関わらずファイルへ保存する </summary>
        public string OutputPath { get; set; } = "";
    }
}
