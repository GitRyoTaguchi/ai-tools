using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.ExportPrefab
{
    /// <summary> export-prefabツールのパラメータ </summary>
    public class ExportPrefabSchema : UnityCliLoopToolSchema
    {
        /// <summary> 出力するPrefabのアセットパス </summary>
        public string PrefabPath { get; set; } = "";

        /// <summary> 出力するJSONファイルのパス（プロジェクトルートからの相対パス、または絶対パス）。空なら既定の出力先に日時付きで保存する </summary>
        public string OutputPath { get; set; } = "";

        /// <summary> ネストPrefabの中身も展開して出す（読む用途のみ。import-prefabには使えない） </summary>
        public bool ExpandNested { get; set; } = false;

        /// <summary> コンポーネント追加直後の値と同じプロパティを省く </summary>
        public bool OmitDefaults { get; set; } = true;
    }
}
