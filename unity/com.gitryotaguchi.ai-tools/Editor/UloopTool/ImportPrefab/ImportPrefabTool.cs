using System.IO;
using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using Newtonsoft.Json;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.ImportPrefab
{
    /// <summary> export-prefabが出力したJSONからPrefabを再構築するuloopカスタムツール </summary>
    [UnityCliLoopTool]
    public class ImportPrefabTool : UnityCliLoopTool<ImportPrefabSchema, ImportPrefabResponse>
    {
        private const string PrefabExtension = ".prefab";

        public override string ToolName => "import-prefab";

        /// <summary> 非同期処理は不要なので、同期処理の結果をそのままTaskで返す </summary>
        protected override Task<ImportPrefabResponse> ExecuteAsync(ImportPrefabSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(parameters));
        }

        /// <summary> 入力JSONと出力先を検証し、Prefabを再構築して保存する </summary>
        private static ImportPrefabResponse Execute(ImportPrefabSchema parameters)
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath);
            var inputPath = Path.Combine(projectRoot, parameters.InputPath);
            if (!File.Exists(inputPath))
            {
                return new ImportPrefabResponse(false, $"入力ファイルが見つかりません: {parameters.InputPath}");
            }

            var outputPath = parameters.OutputPath.Replace('\\', '/');
            if (!outputPath.StartsWith("Assets/") || Path.GetExtension(outputPath) != PrefabExtension)
            {
                return new ImportPrefabResponse(false, $"OutputPath は Assets/ 以下の .prefab を指定してください: {outputPath}");
            }
            if (!parameters.Overwrite && File.Exists(Path.Combine(projectRoot, outputPath)))
            {
                return new ImportPrefabResponse(false, $"既にPrefabがあります。上書きする場合は --overwrite を指定してください: {outputPath}");
            }

            PrefabSnapshot snapshot;
            try
            {
                snapshot = SnapshotJson.FromJson<PrefabSnapshot>(File.ReadAllText(inputPath));
            }
            catch (JsonException exception)
            {
                return new ImportPrefabResponse(false, $"JSONを解析できません: {exception.Message}");
            }
            if (snapshot.Root == null)
            {
                return new ImportPrefabResponse(false, "未対応の形式です: root がありません（export-prefab の出力形式で指定してください）");
            }

            var outputDirectory = Path.Combine(projectRoot, Path.GetDirectoryName(outputPath));
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
                // 新しいフォルダはAssetDatabaseに認識させないとPrefabを保存できない
                AssetDatabase.Refresh();
            }

            var restorer = new PrefabSnapshotRestorer();
            if (!restorer.Restore(snapshot, outputPath))
            {
                return new ImportPrefabResponse(false, "Prefabを作成できませんでした（保存していません）") { Errors = restorer.Errors };
            }
            return new ImportPrefabResponse(true, $"{outputPath} を作成しました") { OutputPath = outputPath };
        }
    }
}
