using System.IO;
using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> AnimationClipの作成・編集（カーブ・スプライト・イベント・設定）を行うuloopカスタムツール </summary>
    [UnityCliLoopTool]
    public class EditAnimClipTool : UnityCliLoopTool<EditAnimClipSchema, EditAnimClipResponse>
    {
        public override string ToolName => "edit-anim-clip";

        /// <summary> 非同期処理は不要なので、同期処理の結果をそのままTaskで返す </summary>
        protected override Task<EditAnimClipResponse> ExecuteAsync(EditAnimClipSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(parameters));
        }

        /// <summary> 操作を順に実行し、全て成功したときだけまとめて保存する </summary>
        private static EditAnimClipResponse Execute(EditAnimClipSchema parameters)
        {
            var operations = AnimOperationLoader.Load<ClipOperation>(parameters.Operations, parameters.OperationsFile, out var loadError);
            if (operations == null)
            {
                return new EditAnimClipResponse(false, loadError);
            }
            foreach (var operation in operations)
            {
                if (string.IsNullOrEmpty(operation.ClipPath) && string.IsNullOrEmpty(operation.ControllerPath) && string.IsNullOrEmpty(operation.Clip))
                {
                    operation.ClipPath = parameters.ClipPath;
                    operation.ControllerPath = parameters.ControllerPath;
                    operation.Clip = parameters.Clip;
                }
            }

            return new EditAnimClipResponse(AnimBatchRunner.Run(operations, Apply));
        }

        /// <summary> Actionに応じた編集を実行する </summary>
        private static OperationResult Apply(ClipOperation operation, AnimBatchSession session)
        {
            switch (operation.Action)
            {
                case ClipAction.Create:
                    return Create(operation, session);
                case ClipAction.Remove:
                    return string.IsNullOrEmpty(operation.ClipPath)
                        ? ClipAssetEditor.RemoveSubClip(session, operation.ControllerPath, operation.Clip)
                        : ClipAssetEditor.RemoveIndependentClip(session, operation.ClipPath, operation.ForceDelete);
            }

            var clip = session.ResolveClip(operation.ClipPath, operation.ControllerPath, operation.Clip, out var ownerPath, out var error);
            if (clip == null)
            {
                return OperationResult.Fail(error);
            }
            // Duplicateは複製元を読むだけなので、複製元は保存対象にしない
            if (operation.Action != ClipAction.Duplicate)
            {
                session.MarkModified(ownerPath);
            }

            switch (operation.Action)
            {
                case ClipAction.SetSettings:
                    return SpriteAndEventEditor.SetSettings(clip, operation);
                case ClipAction.SetCurve:
                    return CurveEditor.SetCurve(clip, operation);
                case ClipAction.AddKey:
                    return CurveEditor.AddKey(clip, operation);
                case ClipAction.SetKey:
                    return CurveEditor.SetKey(clip, operation);
                case ClipAction.RemoveKey:
                    return CurveEditor.RemoveKey(clip, operation);
                case ClipAction.RemoveCurve:
                    return CurveEditor.RemoveCurve(clip, operation);
                case ClipAction.ClearCurves:
                    return CurveEditor.ClearCurves(clip);
                case ClipAction.SetSpriteFrames:
                    return SpriteAndEventEditor.SetSpriteFrames(clip, operation);
                case ClipAction.SetEvents:
                    return SpriteAndEventEditor.SetEvents(clip, operation);
                case ClipAction.AddEvent:
                    return SpriteAndEventEditor.AddEvent(clip, operation);
                case ClipAction.RemoveEvent:
                    return SpriteAndEventEditor.RemoveEvent(clip, operation);
                case ClipAction.Duplicate:
                    return ClipAssetEditor.DuplicateClip(session, clip, operation.DestinationPath, operation.DestinationController, operation.NewName, operation.Overwrite);
                default:
                    return OperationResult.Fail($"未対応の操作です: {operation.Action}");
            }
        }

        /// <summary> 独立した.animを新規作成する。ControllerPath と Clip があればControllerのサブアセットとして作る </summary>
        private static OperationResult Create(ClipOperation operation, AnimBatchSession session)
        {
            if (string.IsNullOrEmpty(operation.ClipPath))
            {
                return ClipAssetEditor.CreateSubClip(session, operation.ControllerPath, operation.Clip, operation.FrameRate, operation.Loop);
            }
            if (!AnimBatchSession.IsValidPath(operation.ClipPath, ".anim", out var error))
            {
                return OperationResult.Fail(error);
            }
            var exists = File.Exists(operation.ClipPath);
            if (exists && !operation.Overwrite)
            {
                return OperationResult.Fail($"既にあります: {operation.ClipPath}（Overwrite=true で作り直し）");
            }

            session.Track(operation.ClipPath);
            AnimBatchSession.EnsureParentFolder(operation.ClipPath);
            if (exists)
            {
                session.DeleteForOverwrite(operation.ClipPath);
            }
            var clip = new AnimationClip { name = Path.GetFileNameWithoutExtension(operation.ClipPath) };
            ClipAssetEditor.ApplyInitialSettings(clip, operation.FrameRate, operation.Loop);
            AssetDatabase.CreateAsset(clip, operation.ClipPath);
            session.RestoreMeta(operation.ClipPath);
            session.RegisterClip(operation.ClipPath, AssetDatabase.LoadAssetAtPath<AnimationClip>(operation.ClipPath) ?? clip);
            return OperationResult.Ok($"{operation.ClipPath} を作成しました");
        }
    }
}
