using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.Animations;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> AnimatorControllerの作成・編集と、ClipのControllerへのサブアセット化を行うuloopカスタムツール </summary>
    [UnityCliLoopTool]
    public class EditAnimControllerTool : UnityCliLoopTool<EditAnimControllerSchema, EditAnimControllerResponse>
    {
        public override string ToolName => "edit-anim-controller";

        /// <summary> 非同期処理は不要なので、同期処理の結果をそのままTaskで返す </summary>
        protected override Task<EditAnimControllerResponse> ExecuteAsync(EditAnimControllerSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(parameters));
        }

        /// <summary> 操作を順に実行し、全て成功したときだけまとめて保存する </summary>
        private static EditAnimControllerResponse Execute(EditAnimControllerSchema parameters)
        {
            var operations = AnimOperationLoader.Load<ControllerOperation>(parameters.Operations, parameters.OperationsFile, out var loadError);
            if (operations == null)
            {
                return new EditAnimControllerResponse(false, loadError);
            }
            foreach (var operation in operations.Where(operation => string.IsNullOrEmpty(operation.ControllerPath)))
            {
                operation.ControllerPath = parameters.ControllerPath;
            }

            var result = AnimBatchRunner.Run(operations, Apply, Validate);
            return new EditAnimControllerResponse(result);
        }

        /// <summary> Actionに応じた編集を実行する </summary>
        private static OperationResult Apply(ControllerOperation operation, AnimBatchSession session)
        {
            switch (operation.Action)
            {
                case ControllerAction.Create:
                    return Create(operation, session);
                case ControllerAction.CreateClip:
                    return ClipAssetEditor.CreateSubClip(session, operation.ControllerPath, operation.Clip, operation.FrameRate, operation.Loop);
                case ControllerAction.EmbedClip:
                    return EmbedClips(operation, session);
                case ControllerAction.ExtractClip:
                    return ClipAssetEditor.ExtractClip(session, operation.ControllerPath, operation.Clip, operation.OutputPath, operation.Overwrite);
                case ControllerAction.RemoveClip:
                    return ClipAssetEditor.RemoveSubClip(session, operation.ControllerPath, operation.Clip);
            }

            var controller = session.LoadController(operation.ControllerPath, out var error);
            if (controller == null)
            {
                return OperationResult.Fail(error);
            }

            session.MarkModified(operation.ControllerPath);
            switch (operation.Action)
            {
                case ControllerAction.AddParameter:
                    return ParameterEditor.Add(controller, operation);
                case ControllerAction.RemoveParameter:
                    return ParameterEditor.Remove(controller, operation);
                case ControllerAction.SetParameter:
                    return ParameterEditor.Set(controller, operation);
                case ControllerAction.AddLayer:
                    return LayerEditor.Add(controller, operation);
                case ControllerAction.RemoveLayer:
                    return LayerEditor.Remove(controller, operation);
                case ControllerAction.SetLayer:
                    return LayerEditor.Set(controller, operation);
                case ControllerAction.AddState:
                    return StateEditor.Add(controller, operation, session);
                case ControllerAction.RemoveState:
                    return StateEditor.Remove(controller, operation);
                case ControllerAction.SetState:
                    return StateEditor.Set(controller, operation, session);
                case ControllerAction.SetDefaultState:
                    return StateEditor.SetDefault(controller, operation);
                case ControllerAction.AddSubStateMachine:
                    return StateEditor.AddSubStateMachine(controller, operation);
                case ControllerAction.AddBlendTree:
                    return StateEditor.AddBlendTree(controller, operation, session);
                case ControllerAction.AddTransition:
                    return TransitionEditor.Add(controller, operation);
                case ControllerAction.AddAnyStateTransition:
                    operation.From = ControllerLocator.AnyState;
                    return TransitionEditor.Add(controller, operation);
                case ControllerAction.AddEntryTransition:
                    operation.From = ControllerLocator.Entry;
                    return TransitionEditor.Add(controller, operation);
                case ControllerAction.RemoveTransition:
                    return TransitionEditor.Remove(controller, operation);
                case ControllerAction.SetTransition:
                    return TransitionEditor.Set(controller, operation);
                default:
                    return OperationResult.Fail($"未対応の操作です: {operation.Action}");
            }
        }

        /// <summary> AnimatorControllerを新規作成する。既存ならOverwrite=trueのときだけ作り直す </summary>
        private static OperationResult Create(ControllerOperation operation, AnimBatchSession session)
        {
            if (!AnimBatchSession.IsValidPath(operation.ControllerPath, ".controller", out var error))
            {
                return OperationResult.Fail(error);
            }
            var exists = File.Exists(operation.ControllerPath);
            if (exists && !operation.Overwrite)
            {
                return OperationResult.Fail($"既にあります: {operation.ControllerPath}（Overwrite=true で作り直し）");
            }

            session.Track(operation.ControllerPath);
            AnimBatchSession.EnsureParentFolder(operation.ControllerPath);
            if (exists)
            {
                session.DeleteForOverwrite(operation.ControllerPath);
            }
            var controller = AnimatorController.CreateAnimatorControllerAtPath(operation.ControllerPath);
            session.RestoreMeta(operation.ControllerPath);
            session.RegisterController(operation.ControllerPath, AssetDatabase.LoadAssetAtPath<AnimatorController>(operation.ControllerPath) ?? controller);
            return OperationResult.Ok($"{operation.ControllerPath} を作成しました");
        }

        /// <summary> Source / Sources / SourceDirectory の.animをすべて取り込む </summary>
        private static OperationResult EmbedClips(ControllerOperation operation, AnimBatchSession session)
        {
            var sources = new List<string>();
            if (!string.IsNullOrEmpty(operation.Source))
            {
                sources.Add(operation.Source);
            }
            if (operation.Sources != null)
            {
                sources.AddRange(operation.Sources);
            }
            if (!string.IsNullOrEmpty(operation.SourceDirectory))
            {
                sources.AddRange(AssetDatabase.FindAssets("t:AnimationClip", new[] { operation.SourceDirectory.TrimEnd('/') })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(path => path.EndsWith(".anim") && Path.GetDirectoryName(path).Replace('\\', '/') == operation.SourceDirectory.TrimEnd('/')));
            }
            if (sources.Count == 0)
            {
                return OperationResult.Fail("Source / Sources / SourceDirectory のいずれかで取り込む.animを指定してください");
            }

            // NewNameは1件だけ取り込むときの名前なので、複数のときは使わない
            var newName = sources.Count == 1 ? operation.NewName : null;
            var messages = new List<string>();
            foreach (var source in sources.Distinct())
            {
                var result = ClipAssetEditor.EmbedClip(session, operation.ControllerPath, source, newName, operation.KeepSource, operation.ForceDelete);
                if (!result.Success)
                {
                    return result;
                }
                messages.Add(result.Message);
            }
            return OperationResult.Ok(string.Join(" / ", messages));
        }

        /// <summary> 保存したControllerの不備（Motion未設定、存在しないパラメータを参照する条件）を警告にする </summary>
        private static List<string> Validate(AnimBatchSession session)
        {
            return ControllerValidator.Validate(session.LoadedControllers);
        }
    }
}
