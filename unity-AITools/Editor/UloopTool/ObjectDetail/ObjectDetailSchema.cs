using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.ObjectDetail
{
    /// <summary> 結果の返し方 </summary>
    public enum ObjectDetailOutputMode
    {
        File = 0,
        Inline = 1,
    }

    /// <summary> object-detailツールのパラメータ </summary>
    public class ObjectDetailSchema : UnityCliLoopToolSchema
    {
        /// <summary> 対象のPrefabアセットパス。空ならロード済みシーン上のオブジェクトを対象にする </summary>
        public string AssetPath { get; set; } = "";

        /// <summary> 対象オブジェクトの階層パス。Prefabでは空でルート </summary>
        public string ObjectPath { get; set; } = "";

        /// <summary> 特定のコンポーネントだけ出す（例: Image, Image#1） </summary>
        public string ComponentType { get; set; } = "";

        /// <summary> 特定のプロパティだけ出す（ComponentTypeと併用） </summary>
        public string PropertyPath { get; set; } = "";

        /// <summary> 子オブジェクトも出力するか </summary>
        public bool IncludeChildren { get; set; } = false;

        /// <summary> IncludeChildren時の深さの上限。負なら無制限 </summary>
        public int MaxDepth { get; set; } = -1;

        /// <summary> 結果をファイルに保存するか、レスポンスに直接載せるか </summary>
        public ObjectDetailOutputMode Output { get; set; } = ObjectDetailOutputMode.File;

        /// <summary> 出力するJSONファイルのパス（プロジェクトルートからの相対パス、または絶対パス）。指定するとOutputに関わらずファイルへ保存する。空なら既定の出力先に日時付きで保存する </summary>
        public string OutputPath { get; set; } = "";
    }
}
