using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> Prefabアセットやシーン上のGameObjectを編集するuloopカスタムツール </summary>
    [UnityCliLoopTool]
    public class ObjectEditTool : UnityCliLoopTool<ObjectEditSchema, ObjectEditResponse>
    {
        public override string ToolName => "edit-object";

        /// <summary> 非同期処理は不要なので、同期処理の結果をそのままTaskで返す </summary>
        protected override Task<ObjectEditResponse> ExecuteAsync(ObjectEditSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(parameters));
        }

        /// <summary> 操作を順に実行し、全て成功したときだけまとめて保存する </summary>
        private static ObjectEditResponse Execute(ObjectEditSchema parameters)
        {
            var operations = LoadOperations(parameters, out var loadError);
            if (operations == null)
            {
                return new ObjectEditResponse(false, loadError);
            }

            // アセットごとに1つのセッションを使い回し、全操作が成功したときだけまとめて保存する
            var sessions = new Dictionary<string, IEditSession>();
            var results = new List<string>();
            var lastMessage = "";
            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            try
            {
                for (var index = 0; index < operations.Count; index++)
                {
                    var result = Apply(operations[index], parameters.SaveScene, sessions);
                    if (!result.Success)
                    {
                        // シーンはその場で書き換わっているので、Undoで元に戻す
                        if (sessions.ContainsKey(""))
                        {
                            Undo.RevertAllDownToGroup(undoGroup);
                        }
                        return new ObjectEditResponse(false, $"[{index}] {result.Message}（何も保存していません）") { Results = results };
                    }
                    lastMessage = result.Message;
                    results.Add($"[{index}] {result.Message}");
                }

                foreach (var session in sessions.Values)
                {
                    var commitError = session.Commit();
                    if (commitError != null)
                    {
                        return new ObjectEditResponse(false, commitError) { Results = results };
                    }
                }
                return new ObjectEditResponse(true, results.Count == 1 ? lastMessage : $"{results.Count}件の操作を実行しました") { Results = results };
            }
            finally
            {
                foreach (var session in sessions.Values)
                {
                    session.Dispose();
                }
            }
        }

        /// <summary> Operations / OperationsFile があればバッチ、なければ単発のパラメータを1件の操作にする </summary>
        private static List<EditOperation> LoadOperations(ObjectEditSchema parameters, out string error)
        {
            error = null;
            var json = parameters.Operations;
            if (!string.IsNullOrEmpty(parameters.OperationsFile))
            {
                var filePath = Path.Combine(Path.GetDirectoryName(Application.dataPath), parameters.OperationsFile);
                if (!File.Exists(filePath))
                {
                    error = $"操作ファイルが見つかりません: {parameters.OperationsFile}";
                    return null;
                }
                json = File.ReadAllText(filePath);
            }

            if (string.IsNullOrEmpty(json))
            {
                return new List<EditOperation>
                {
                    new EditOperation
                    {
                        Action = parameters.Action,
                        AssetPath = parameters.AssetPath,
                        ObjectPath = parameters.ObjectPath,
                        ComponentType = parameters.ComponentType,
                        PropertyPath = parameters.PropertyPath,
                        Value = ParseSingleValue(parameters.Value),
                        ParentPath = parameters.ParentPath,
                        SiblingIndex = parameters.SiblingIndex,
                    },
                };
            }

            List<EditOperation> operations;
            try
            {
                operations = JsonConvert.DeserializeObject<List<EditOperation>>(json, new StringEnumConverter());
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

        /// <summary> 「{」「[」で始まる文字列でもJSONとして解析できなければ、「[WARN] x」のような文字列として扱う </summary>
        private static JToken ParseSingleValue(string value)
        {
            var trimmed = value.TrimStart();
            if (trimmed.StartsWith("{") || trimmed.StartsWith("["))
            {
                try
                {
                    return JToken.Parse(value);
                }
                catch (JsonReaderException)
                {
                    return new JValue(value);
                }
            }
            return new JValue(value);
        }

        /// <summary> 対象アセットのセッションを（開いていなければ開いて）使い、対象オブジェクトに操作を実行する </summary>
        private static OperationResult Apply(EditOperation operation, bool saveScene, Dictionary<string, IEditSession> sessions)
        {
            if (!sessions.TryGetValue(operation.AssetPath, out var session))
            {
                session = EditSessionFactory.Open(operation.AssetPath, saveScene, out var openError);
                if (session == null)
                {
                    return OperationResult.Fail(openError);
                }
                sessions[operation.AssetPath] = session;
            }

            var target = session.Find(operation.ObjectPath);
            if (target == null)
            {
                return OperationResult.Fail($"オブジェクトが見つかりません: {operation.ObjectPath}");
            }
            return Apply(operation, session, target);
        }

        /// <summary> Actionに応じた編集操作を対象に対して実行する </summary>
        private static OperationResult Apply(EditOperation operation, IEditSession session, GameObject target)
        {
            switch (operation.Action)
            {
                case ObjectEditAction.SetProperty:
                {
                    var component = FindComponentOrGameObject(operation, target, out var error);
                    return component != null ? ObjectOperations.SetProperty(component, operation.PropertyPath, operation.Value, session) : OperationResult.Fail(error);
                }
                case ObjectEditAction.AddComponent:
                {
                    var type = ComponentLocator.ResolveType(operation.ComponentType);
                    if (type == null)
                    {
                        return OperationResult.Fail($"コンポーネント型が見つかりません: {operation.ComponentType}");
                    }
                    var added = ObjectOperations.AddComponent(target, type);
                    return added != null ? OperationResult.Ok($"{type.Name} を追加しました") : OperationResult.Fail($"{type.Name} を追加できません");
                }
                case ObjectEditAction.RemoveComponent:
                {
                    var component = ComponentLocator.Find(target, operation.ComponentType, out var error);
                    return component != null ? ObjectOperations.RemoveComponent(component) : OperationResult.Fail(error);
                }
                case ObjectEditAction.SetActive:
                    return bool.TryParse(operation.ValueText, out var active)
                        ? ObjectOperations.SetActive(target, active)
                        : OperationResult.Fail("Value には true / false を指定してください");
                case ObjectEditAction.Rename:
                    return ObjectOperations.Rename(target, operation.ValueText);
                case ObjectEditAction.AddChild:
                    return ObjectOperations.AddChild(target, operation.ValueText);
                case ObjectEditAction.DeleteObject:
                    return session.CanDelete(target) ? ObjectOperations.Delete(target) : OperationResult.Fail("Prefabのルートは削除できません");
                case ObjectEditAction.Reparent:
                    return Reparent(operation, session, target);
                case ObjectEditAction.Duplicate:
                    return target == session.Root ? OperationResult.Fail("Prefabのルートは複製できません") : ObjectOperations.Duplicate(target);
                case ObjectEditAction.RevertOverride:
                    return ObjectOperations.RevertOverride(target, operation.ComponentType, operation.PropertyPath);
                default:
                    return OperationResult.Fail($"未対応の操作です: {operation.Action}");
            }
        }

        /// <summary> 親を変更する。Prefabのルートは移動できない </summary>
        private static OperationResult Reparent(EditOperation operation, IEditSession session, GameObject target)
        {
            if (target == session.Root)
            {
                return OperationResult.Fail("Prefabのルートは移動できません");
            }

            var parent = session.Find(operation.ParentPath);
            // シーンで親パスが空のときだけルートへの移動として扱う
            if (parent == null && !(session.Root == null && string.IsNullOrEmpty(operation.ParentPath)))
            {
                return OperationResult.Fail($"親オブジェクトが見つかりません: {operation.ParentPath}");
            }
            return ObjectOperations.Reparent(target, parent != null ? parent.transform : null, operation.SiblingIndex);
        }

        /// <summary> ComponentTypeが空ならGameObject自体（m_Name, m_IsActive等）を対象にする </summary>
        private static Object FindComponentOrGameObject(EditOperation operation, GameObject target, out string error)
        {
            error = null;
            return string.IsNullOrEmpty(operation.ComponentType) ? target : ComponentLocator.Find(target, operation.ComponentType, out error);
        }
    }
}
