using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.ExportPrefab
{
    /// <summary> export-prefabツールの実行結果 </summary>
    public class ExportPrefabResponse : UnityCliLoopToolResponse
    {
        public string Message { get; set; }

        /// <summary> 出力したJSONのパス（プロジェクトルートからの相対パス） </summary>
        public string OutputPath { get; set; }

        public int NodeCount { get; set; }
        public int ComponentCount { get; set; }
        public int OverrideCount { get; set; }
        public int WarningCount { get; set; }

        /// <summary> 空のレスポンスを作る </summary>
        public ExportPrefabResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public ExportPrefabResponse(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }
}
