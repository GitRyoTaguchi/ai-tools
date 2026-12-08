using System.Collections.Generic;
using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.ImportPrefab
{
    /// <summary> import-prefabツールの実行結果 </summary>
    public class ImportPrefabResponse : UnityCliLoopToolResponse
    {
        public string Message { get; set; }

        /// <summary> 作成したPrefabのアセットパス </summary>
        public string OutputPath { get; set; }

        public List<string> Errors { get; set; }

        /// <summary> 空のレスポンスを作る </summary>
        public ImportPrefabResponse()
        {
        }

        /// <summary> 成否とメッセージを指定して作る </summary>
        public ImportPrefabResponse(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }
}
