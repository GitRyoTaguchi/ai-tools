using System.IO;
using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using AITools.Editor.ObjectEdit;

namespace AITools.Editor.ExportPrefab
{
    /// <summary> Prefabを「階層・コンポーネント・値・ネストPrefab・オーバーライド」だけのJSONにしてファイル出力するuloopカスタムツール </summary>
    [UnityCliLoopTool]
    public class ExportPrefabTool : UnityCliLoopTool<ExportPrefabSchema, ExportPrefabResponse>
    {
        private const string OutputDirectory = "PrefabSnapshots";

        public override string ToolName => "export-prefab";

        /// <summary> 非同期処理は不要なので、同期処理の結果をそのままTaskで返す </summary>
        protected override Task<ExportPrefabResponse> ExecuteAsync(ExportPrefabSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(parameters));
        }

        /// <summary> Prefabをスナップショットにして、JSONファイルへ出力する </summary>
        private static ExportPrefabResponse Execute(ExportPrefabSchema parameters)
        {
            if (string.IsNullOrEmpty(parameters.PrefabPath))
            {
                return new ExportPrefabResponse(false, "PrefabPath を指定してください");
            }

            using var session = EditSessionFactory.Open(parameters.PrefabPath, false, out var openError);
            if (session == null)
            {
                return new ExportPrefabResponse(false, openError);
            }

            var options = new SnapshotOptions
            {
                ExpandNested = parameters.ExpandNested,
                OmitDefaults = parameters.OmitDefaults,
            };
            using var builder = new SnapshotBuilder(session.Root.transform, options);
            var snapshot = new PrefabSnapshot
            {
                Source = parameters.PrefabPath,
                Root = builder.Build(session.Root),
                Warnings = builder.Warnings.Count > 0 ? builder.Warnings : null,
            };

            var json = SnapshotJson.Format(SnapshotJson.ToToken(snapshot));
            var outputPath = WriteOutput(parameters, json, out var writeError);
            if (outputPath == null)
            {
                return new ExportPrefabResponse(false, writeError);
            }
            return new ExportPrefabResponse(true, $"{parameters.PrefabPath} を出力しました")
            {
                OutputPath = outputPath,
                NodeCount = builder.NodeCount,
                ComponentCount = builder.ComponentCount,
                OverrideCount = builder.OverrideCount,
                WarningCount = builder.Warnings.Count,
            };
        }

        /// <summary> OutputPathがあればそのファイルへ、なければ既定の出力先へ保存する。保存できなければnullとerrorを返す </summary>
        private static string WriteOutput(ExportPrefabSchema parameters, string json, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(parameters.OutputPath))
            {
                return OutputFileWriter.Write(OutputDirectory, Path.GetFileNameWithoutExtension(parameters.PrefabPath), json);
            }
            return OutputFileWriter.TryWriteTo(parameters.OutputPath, json, out error);
        }
    }
}
