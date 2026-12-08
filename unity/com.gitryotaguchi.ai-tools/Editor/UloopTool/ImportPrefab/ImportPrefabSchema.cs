using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.ImportPrefab
{
    /// <summary> import-prefabツールのパラメータ </summary>
    public class ImportPrefabSchema : UnityCliLoopToolSchema
    {
        /// <summary> export-prefabが出力した形式のJSONファイル（プロジェクトルートからの相対パスも可） </summary>
        public string InputPath { get; set; } = "";

        /// <summary> 作成するPrefabのアセットパス（Assets/…/X.prefab） </summary>
        public string OutputPath { get; set; } = "";

        /// <summary> 既存のPrefabを上書きするか </summary>
        public bool Overwrite { get; set; } = false;
    }
}
