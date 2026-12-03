using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> PlayModeに入らず、AnimationModeでClipをサンプリングしてポーズを確認する </summary>
    public static class EditModePreview
    {
        private const string OutputDirectory = "AnimPlayResults";
        // 画像が溜まり続けないよう、新しいものだけ残す
        private const int MaxImages = 60;

        /// <summary> 指定の時刻でClipをサンプリングして反映する。Captureなら画像も保存する </summary>
        public static PlayAnimResponse Sample(PlayAnimSchema parameters)
        {
            var target = Prepare(parameters, out var clip, out var error);
            if (target == null)
            {
                return new PlayAnimResponse(false, error);
            }
            var time = parameters.NormalizedTime >= 0f ? parameters.NormalizedTime * clip.length : parameters.Time;
            return SampleAt(parameters, target, clip, new[] { time }, parameters.Capture);
        }

        /// <summary> 複数の時刻でClipをサンプリングし、各時刻の画像を保存する </summary>
        public static PlayAnimResponse SampleSequence(PlayAnimSchema parameters)
        {
            var target = Prepare(parameters, out var clip, out var error);
            if (target == null)
            {
                return new PlayAnimResponse(false, error);
            }

            float[] times;
            if (string.IsNullOrEmpty(parameters.Times))
            {
                var count = Mathf.Max(2, parameters.Frames);
                times = Enumerable.Range(0, count).Select(index => clip.length * index / (count - 1)).ToArray();
            }
            else
            {
                try
                {
                    times = parameters.Times.Split(',').Select(text => float.Parse(text.Trim(), CultureInfo.InvariantCulture)).ToArray();
                }
                catch (FormatException)
                {
                    return new PlayAnimResponse(false, $"Times を数値のカンマ区切りで指定してください: {parameters.Times}");
                }
            }
            return SampleAt(parameters, target, clip, times, true);
        }

        /// <summary> ControllerのステートのMotion(Clip)を、正規化時刻でサンプリングする。遷移は評価しない </summary>
        public static PlayAnimResponse StateSample(PlayAnimSchema parameters)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(parameters.ControllerPath);
            if (controller == null)
            {
                return new PlayAnimResponse(false, $"AnimatorControllerが見つかりません: {parameters.ControllerPath}");
            }
            var root = ControllerLocator.GetStateMachine(controller, parameters.Layer, out var error);
            if (root == null)
            {
                return new PlayAnimResponse(false, error);
            }
            var state = ControllerLocator.FindState(root, parameters.State, out error);
            if (state == null)
            {
                return new PlayAnimResponse(false, error);
            }
            if (!(state.motion is AnimationClip clip))
            {
                return new PlayAnimResponse(false, $"ステート {parameters.State} のMotionがClipではありません（未設定またはBlendTree）");
            }

            var target = FindTarget(parameters, out error);
            if (target == null)
            {
                return new PlayAnimResponse(false, error);
            }
            var normalized = Mathf.Max(0f, parameters.NormalizedTime);
            return SampleAt(parameters, target, clip, new[] { normalized * clip.length }, parameters.Capture);
        }

        /// <summary> AnimationModeを終了し、サンプリングで動かしたオブジェクトを元に戻す </summary>
        public static PlayAnimResponse Stop()
        {
            if (!AnimationMode.InAnimationMode())
            {
                return new PlayAnimResponse(true, "AnimationModeではありません（何もしていません）");
            }
            AnimationMode.StopAnimationMode();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            return new PlayAnimResponse(true, "AnimationModeを終了し、元のポーズに戻しました");
        }

        /// <summary> PlayMode中でないことを確認し、サンプリング対象のオブジェクトとClipを解決する </summary>
        private static GameObject Prepare(PlayAnimSchema parameters, out AnimationClip clip, out string error)
        {
            clip = null;
            var target = FindTarget(parameters, out error);
            if (target == null)
            {
                return null;
            }
            if (!string.IsNullOrEmpty(parameters.ClipPath))
            {
                clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(parameters.ClipPath);
                error = clip == null ? $"AnimationClipが見つかりません: {parameters.ClipPath}" : null;
            }
            else if (!string.IsNullOrEmpty(parameters.ControllerPath) && !string.IsNullOrEmpty(parameters.Clip))
            {
                clip = AnimBatchSession.GetSubClips(parameters.ControllerPath).FirstOrDefault(candidate => candidate.name == parameters.Clip);
                error = clip == null ? $"サブアセットのClipが見つかりません: {parameters.ControllerPath} / {parameters.Clip}" : null;
            }
            else
            {
                error = "ClipPath、または ControllerPath と Clip を指定してください";
            }
            return clip != null ? target : null;
        }

        /// <summary> PlayMode中でないことを確認し、ObjectPathのオブジェクトを返す </summary>
        private static GameObject FindTarget(PlayAnimSchema parameters, out string error)
        {
            error = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                error = "Sample / SampleSequence / StateSample はPlayModeでは使えません（PlayMode中は Play / Status 等を使ってください）";
                return null;
            }
            var target = ObjectPathUtility.FindInScene(parameters.ObjectPath);
            if (target == null)
            {
                error = $"ObjectPath のオブジェクトが見つかりません: {parameters.ObjectPath}";
            }
            return target;
        }

        /// <summary> 各時刻でサンプリングし、captureなら画像を保存する。AnimationModeはStopするまで維持する </summary>
        private static PlayAnimResponse SampleAt(PlayAnimSchema parameters, GameObject target, AnimationClip clip, IReadOnlyList<float> times, bool capture)
        {
            Camera camera = null;
            if (capture)
            {
                camera = FindCamera(parameters, out var cameraError);
                if (camera == null)
                {
                    return new PlayAnimResponse(false, cameraError);
                }
            }

            if (!AnimationMode.InAnimationMode())
            {
                AnimationMode.StartAnimationMode();
            }

            var images = new List<string>();
            for (var index = 0; index < times.Count; index++)
            {
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(target, clip, times[index]);
                AnimationMode.EndSampling();
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                if (capture)
                {
                    images.Add(Capture(camera, parameters.Width, parameters.Height, $"{clip.name}_{index:00}_{times[index]:0.###}s"));
                }
            }

            var response = new PlayAnimResponse(true, $"{clip.name} を {string.Join(", ", times.Select(time => time.ToString("0.###", CultureInfo.InvariantCulture)))} 秒でサンプリングしました（元に戻すには Stop）");
            if (images.Count > 0)
            {
                response.Images = images;
            }
            return response;
        }

        /// <summary> CameraPath、なければMainCamera、なければシーン内の最初のカメラ </summary>
        private static Camera FindCamera(PlayAnimSchema parameters, out string error)
        {
            error = null;
            Camera camera;
            if (!string.IsNullOrEmpty(parameters.CameraPath))
            {
                var cameraObject = ObjectPathUtility.FindInScene(parameters.CameraPath);
                camera = cameraObject != null ? cameraObject.GetComponent<Camera>() : null;
            }
            else
            {
                camera = Camera.main != null ? Camera.main : UnityEngine.Object.FindFirstObjectByType<Camera>();
            }
            if (camera == null)
            {
                error = "画像を撮るカメラが見つかりません（CameraPath を指定してください）";
            }
            return camera;
        }

        /// <summary> カメラの映像をPNGで保存する。プロジェクトルートからの相対パスを返す </summary>
        private static string Capture(Camera camera, int width, int height, string fileName)
        {
            var renderTexture = RenderTexture.GetTemporary(width, height, 24);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                camera.targetTexture = renderTexture;
                camera.Render();
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(renderTexture);
            }

            var relativeDirectory = Path.Combine(UnityCliLoopConstants.OUTPUT_ROOT_DIR, OutputDirectory);
            var directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), relativeDirectory);
            Directory.CreateDirectory(directory);
            var fullName = $"{fileName}_{DateTime.Now:HHmmss-fff}.png";
            File.WriteAllBytes(Path.Combine(directory, fullName), texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            DeleteOldImages(directory);
            return Path.Combine(relativeDirectory, fullName).Replace('\\', '/');
        }

        /// <summary> 古い画像から削除して MaxImages 枚に保つ </summary>
        private static void DeleteOldImages(string directory)
        {
            var files = new DirectoryInfo(directory).GetFiles("*.png").OrderByDescending(file => file.LastWriteTimeUtc).Skip(MaxImages);
            foreach (var file in files)
            {
                file.Delete();
            }
        }
    }
}
