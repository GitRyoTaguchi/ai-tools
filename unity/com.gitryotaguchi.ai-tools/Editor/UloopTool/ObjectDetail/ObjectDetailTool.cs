using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using AITools.Editor.ObjectEdit;

namespace AITools.Editor.ObjectDetail
{
    /// <summary> GameObjectのSerialize値を配列・独自クラス・SerializeReferenceまで含めてすべて取得するuloopカスタムツール </summary>
    [UnityCliLoopTool]
    public class ObjectDetailTool : UnityCliLoopTool<ObjectDetailSchema, ObjectDetailResponse>
    {
        private const string OutputDirectory = "ObjectDetailResults";

        public override string ToolName => "object-detail";

        /// <summary> 非同期処理は不要なので、同期処理の結果をそのままTaskで返す </summary>
        protected override Task<ObjectDetailResponse> ExecuteAsync(ObjectDetailSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(parameters));
        }

        /// <summary> 対象のSerialize値をJSONにして、ファイルまたはレスポンスで返す </summary>
        private static ObjectDetailResponse Execute(ObjectDetailSchema parameters)
        {
            using var session = EditSessionFactory.Open(parameters.AssetPath, false, out var openError);
            if (session == null)
            {
                return new ObjectDetailResponse(false, openError);
            }

            var target = session.Find(parameters.ObjectPath);
            if (target == null)
            {
                return new ObjectDetailResponse(false, $"オブジェクトが見つかりません: {parameters.ObjectPath}");
            }
            if (!string.IsNullOrEmpty(parameters.ComponentType) && ComponentLocator.Find(target, parameters.ComponentType, out var componentError) == null)
            {
                return new ObjectDetailResponse(false, componentError);
            }

            var options = new SnapshotOptions
            {
                // 調べる用途なのでネストPrefabの中身も展開し、オーバーライド箇所に印を付ける
                ExpandNested = true,
                OmitDefaults = false,
                IncludeChildren = parameters.IncludeChildren,
                MaxDepth = parameters.MaxDepth,
                ComponentKey = parameters.ComponentType,
                PropertyPath = parameters.PropertyPath,
            };
            var scopeRoot = session.Root != null ? session.Root.transform : null;
            using var builder = new SnapshotBuilder(scopeRoot, options);
            var node = builder.Build(target);
            node.Path = scopeRoot != null
                ? ObjectPathUtility.GetRelativePath(target.transform, scopeRoot)
                : ObjectPathUtility.GetScenePath(target.transform);

            var token = SnapshotJson.ToToken(node);
            if (builder.Warnings.Count > 0)
            {
                token["warnings"] = SnapshotJson.ToToken(builder.Warnings);
            }
            var json = SnapshotJson.Format(token);

            var response = new ObjectDetailResponse(true, $"{target.name} の情報を取得しました")
            {
                NodeCount = builder.NodeCount,
                ComponentCount = builder.ComponentCount,
            };
            // OutputPathの指定はファイル保存の意思表示なので、Outputより優先する
            if (!string.IsNullOrEmpty(parameters.OutputPath))
            {
                response.OutputPath = OutputFileWriter.TryWriteTo(parameters.OutputPath, json, out var writeError);
                if (response.OutputPath == null)
                {
                    return new ObjectDetailResponse(false, writeError);
                }
            }
            else if (parameters.Output == ObjectDetailOutputMode.Inline)
            {
                response.Content = json;
            }
            else
            {
                response.OutputPath = OutputFileWriter.Write(OutputDirectory, target.name, json);
            }
            return response;
        }
    }
}
