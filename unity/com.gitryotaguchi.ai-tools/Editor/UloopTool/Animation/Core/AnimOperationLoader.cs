using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Operations / OperationsFile のJSONを操作の配列にする </summary>
    public static class AnimOperationLoader
    {
        /// <summary> どちらも空、または解析できなければnullとerrorを返す。OperationsFileはプロジェクトルートからの相対パス </summary>
        public static List<TOperation> Load<TOperation>(string operationsJson, string operationsFile, out string error)
        {
            error = null;
            var json = operationsJson;
            if (!string.IsNullOrEmpty(operationsFile))
            {
                var filePath = Path.Combine(Path.GetDirectoryName(Application.dataPath), operationsFile);
                if (!File.Exists(filePath))
                {
                    error = $"操作ファイルが見つかりません: {operationsFile}";
                    return null;
                }
                json = File.ReadAllText(filePath);
            }

            if (string.IsNullOrEmpty(json))
            {
                error = "Operations または OperationsFile に操作の配列(JSON)を指定してください";
                return null;
            }

            List<TOperation> operations;
            try
            {
                operations = JsonConvert.DeserializeObject<List<TOperation>>(json, new StringEnumConverter());
            }
            catch (JsonException exception)
            {
                error = $"操作のJSONを解析できません: {exception.Message}";
                return null;
            }
            if (operations == null || operations.Count == 0)
            {
                error = "操作が1件もありません";
                return null;
            }
            return operations;
        }
    }
}
