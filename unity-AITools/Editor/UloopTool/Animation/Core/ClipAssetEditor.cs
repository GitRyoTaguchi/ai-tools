using System.Collections.Generic;
using System.IO;
using System.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> ClipをControllerのサブアセットとして作る・取り込む・書き出す・削除する操作と、Clipの複製・削除 </summary>
    public static class ClipAssetEditor
    {
        /// <summary> Controllerのサブアセットとして空のClipを作る </summary>
        public static OperationResult CreateSubClip(AnimBatchSession session, string controllerPath, string clipName, float? frameRate, bool? loop)
        {
            if (string.IsNullOrEmpty(clipName))
            {
                return OperationResult.Fail("Clip にサブアセット名を指定してください");
            }
            var controller = session.LoadController(controllerPath, out var error);
            if (controller == null)
            {
                return OperationResult.Fail(error);
            }
            if (HasSubClip(controllerPath, clipName))
            {
                return OperationResult.Fail($"同名のサブアセットが既にあります: {clipName}");
            }

            session.MarkModified(controllerPath);
            var clip = new AnimationClip { name = clipName };
            ApplyInitialSettings(clip, frameRate, loop);
            AssetDatabase.AddObjectToAsset(clip, controller);
            return OperationResult.Ok($"{controllerPath} にサブアセットのClip「{clipName}」を作成しました");
        }

        /// <summary> 独立した.animをControllerのサブアセットへ取り込み、Controller内の参照を付け替える。元ファイルは削除する </summary>
        public static OperationResult EmbedClip(AnimBatchSession session, string controllerPath, string sourcePath, string newName, bool keepSource, bool forceDelete)
        {
            var controller = session.LoadController(controllerPath, out var error);
            if (controller == null)
            {
                return OperationResult.Fail(error);
            }
            var source = session.LoadIndependentClip(sourcePath, out error);
            if (source == null)
            {
                return OperationResult.Fail(error);
            }

            var name = string.IsNullOrEmpty(newName) ? source.name : newName;
            if (HasSubClip(controllerPath, name))
            {
                return OperationResult.Fail($"同名のサブアセットが既にあります: {name}（NewName で別名を指定してください）");
            }

            // 他から参照されたまま元ファイルを消すと参照が切れるので、コピーを作る前に確認する
            if (!keepSource && !forceDelete)
            {
                var referrers = ClipReferenceFinder.Find(sourcePath, controllerPath);
                if (referrers.Count > 0)
                {
                    return OperationResult.Fail($"{sourcePath} は他のアセットから参照されています: {string.Join(", ", referrers)}（KeepSource=true で元を残すか、ForceDelete=true で参照切れを承知して削除できます）");
                }
            }

            session.MarkModified(controllerPath);
            var copy = Object.Instantiate(source);
            copy.name = name;
            AssetDatabase.AddObjectToAsset(copy, controller);
            var replaced = ControllerLocator.ReplaceMotion(controller, source, copy);
            if (!keepSource)
            {
                session.ScheduleDelete(sourcePath);
            }
            return OperationResult.Ok($"{sourcePath} を {controllerPath} のサブアセット「{name}」として取り込みました（参照を{replaced}件付け替え、元ファイル: {(keepSource ? "残す" : "削除")}）");
        }

        /// <summary> サブアセットのClipを独立した.animに書き出し、Controller内の参照を付け替えてサブアセットを削除する </summary>
        public static OperationResult ExtractClip(AnimBatchSession session, string controllerPath, string clipName, string outputPath, bool overwrite)
        {
            var clip = session.LoadSubClip(controllerPath, clipName, out var error);
            if (clip == null)
            {
                return OperationResult.Fail(error);
            }
            var controller = session.LoadController(controllerPath, out error);

            var destination = string.IsNullOrEmpty(outputPath)
                ? $"{Path.GetDirectoryName(controllerPath).Replace('\\', '/')}/{clipName}.anim"
                : outputPath;
            if (!AnimBatchSession.IsValidPath(destination, ".anim", out error))
            {
                return OperationResult.Fail(error);
            }
            if (File.Exists(destination) && !overwrite)
            {
                return OperationResult.Fail($"書き出し先が既にあります: {destination}（Overwrite=true で上書き）");
            }

            session.MarkModified(controllerPath);
            session.Track(destination);
            AnimBatchSession.EnsureParentFolder(destination);
            var copy = Object.Instantiate(clip);
            copy.name = Path.GetFileNameWithoutExtension(destination);
            if (File.Exists(destination))
            {
                session.DeleteForOverwrite(destination);
            }
            AssetDatabase.CreateAsset(copy, destination);
            session.RestoreMeta(destination);
            session.RegisterClip(destination, AssetDatabase.LoadAssetAtPath<AnimationClip>(destination) ?? copy);

            var replaced = ControllerLocator.ReplaceMotion(controller, clip, copy);
            AssetDatabase.RemoveObjectFromAsset(clip);
            Object.DestroyImmediate(clip, true);
            return OperationResult.Ok($"サブアセット「{clipName}」を {destination} に書き出しました（参照を{replaced}件付け替え）");
        }

        /// <summary> サブアセットのClipを削除する。ステートが使っていれば削除しない </summary>
        public static OperationResult RemoveSubClip(AnimBatchSession session, string controllerPath, string clipName)
        {
            var clip = session.LoadSubClip(controllerPath, clipName, out var error);
            if (clip == null)
            {
                return OperationResult.Fail(error);
            }
            var controller = session.LoadController(controllerPath, out error);
            var users = ControllerLocator.EnumerateAllStates(controller)
                .Where(entry => UsesMotion(entry.State.motion, clip))
                .Select(entry => entry.Path)
                .ToList();
            if (users.Count > 0)
            {
                return OperationResult.Fail($"Clip「{clipName}」は次のステートが使用中です: {string.Join(", ", users)}");
            }

            session.MarkModified(controllerPath);
            AssetDatabase.RemoveObjectFromAsset(clip);
            Object.DestroyImmediate(clip, true);
            return OperationResult.Ok($"サブアセットのClip「{clipName}」を削除しました");
        }

        /// <summary> 独立した.animを削除する。他のアセットから参照されていれば、ForceDeleteでない限り削除しない </summary>
        public static OperationResult RemoveIndependentClip(AnimBatchSession session, string clipPath, bool forceDelete)
        {
            var clip = session.LoadIndependentClip(clipPath, out var error);
            if (clip == null)
            {
                return OperationResult.Fail(error);
            }
            if (!forceDelete)
            {
                var referrers = ClipReferenceFinder.Find(clipPath);
                if (referrers.Count > 0)
                {
                    return OperationResult.Fail($"{clipPath} は他のアセットから参照されています: {string.Join(", ", referrers)}（ForceDelete=true で削除できます）");
                }
            }
            session.ScheduleDelete(clipPath);
            return OperationResult.Ok($"{clipPath} を削除します");
        }

        /// <summary> Clipを複製する。複製先は独立した.anim（destinationPath）かControllerのサブアセット（destinationController + newName） </summary>
        public static OperationResult DuplicateClip(AnimBatchSession session, AnimationClip source, string destinationPath, string destinationController, string newName, bool overwrite)
        {
            if (!string.IsNullOrEmpty(destinationPath))
            {
                if (!AnimBatchSession.IsValidPath(destinationPath, ".anim", out var error))
                {
                    return OperationResult.Fail(error);
                }
                if (File.Exists(destinationPath) && !overwrite)
                {
                    return OperationResult.Fail($"複製先が既にあります: {destinationPath}（Overwrite=true で上書き）");
                }
                session.Track(destinationPath);
                AnimBatchSession.EnsureParentFolder(destinationPath);
                // 複製先が複製元と同じパスでも壊れないよう、削除の前にコピーを作る
                var copy = Object.Instantiate(source);
                copy.name = Path.GetFileNameWithoutExtension(destinationPath);
                if (File.Exists(destinationPath))
                {
                    session.DeleteForOverwrite(destinationPath);
                }
                AssetDatabase.CreateAsset(copy, destinationPath);
                session.RestoreMeta(destinationPath);
                session.RegisterClip(destinationPath, AssetDatabase.LoadAssetAtPath<AnimationClip>(destinationPath) ?? copy);
                return OperationResult.Ok($"{destinationPath} に複製しました");
            }

            var controller = session.LoadController(destinationController, out var controllerError);
            if (controller == null)
            {
                return OperationResult.Fail($"複製先を DestinationPath か DestinationController + NewName で指定してください（{controllerError}）");
            }
            var name = string.IsNullOrEmpty(newName) ? source.name : newName;
            if (HasSubClip(destinationController, name))
            {
                return OperationResult.Fail($"同名のサブアセットが既にあります: {name}");
            }
            session.MarkModified(destinationController);
            var subCopy = Object.Instantiate(source);
            subCopy.name = name;
            AssetDatabase.AddObjectToAsset(subCopy, controller);
            return OperationResult.Ok($"{destinationController} のサブアセット「{name}」に複製しました");
        }

        /// <summary> FrameRateとLoopを新規Clipに反映する </summary>
        public static void ApplyInitialSettings(AnimationClip clip, float? frameRate, bool? loop)
        {
            if (frameRate.HasValue)
            {
                clip.frameRate = frameRate.Value;
            }
            if (loop.HasValue)
            {
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = loop.Value;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
            }
        }

        /// <summary> Controllerに同名のサブアセットClipがあるか </summary>
        private static bool HasSubClip(string controllerPath, string clipName)
        {
            return AnimBatchSession.GetSubClips(controllerPath).Any(clip => clip.name == clipName);
        }

        /// <summary> Motion自体、またはBlendTreeの子としてclipを使っているか </summary>
        private static bool UsesMotion(Motion motion, AnimationClip clip)
        {
            if (motion == clip)
            {
                return true;
            }
            return motion is BlendTree tree && tree.children.Any(child => UsesMotion(child.motion, clip));
        }
    }
}
