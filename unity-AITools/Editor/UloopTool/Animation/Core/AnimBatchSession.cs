using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary>
    /// バッチ1回分のアセット編集の状態。触るアセットを事前にバックアップし、全成功時だけ保存、失敗時は元に戻す。
    /// 破壊的なファイル削除は保存の直前まで遅らせる
    /// </summary>
    public class AnimBatchSession
    {
        private const string AssetPrefix = "asset:";
        private const string SubPrefix = "sub:";

        // 値がnullのものは、編集前に存在しなかったファイル
        private readonly Dictionary<string, byte[]> backups = new Dictionary<string, byte[]>();
        private readonly Dictionary<string, AnimatorController> controllers = new Dictionary<string, AnimatorController>();
        private readonly Dictionary<string, AnimationClip> clips = new Dictionary<string, AnimationClip>();
        private readonly List<string> pendingDeletes = new List<string>();
        // 実際に変更したアセット。読み込んだだけのアセットは保存しない（再シリアライズによる差分を避ける）
        private readonly HashSet<string> modifiedPaths = new HashSet<string>();
        // 上書きでGUIDが変わらないよう、.metaも控える。値がnullのものは.metaが無かったファイル
        private readonly Dictionary<string, byte[]> metaBackups = new Dictionary<string, byte[]>();
        private readonly string projectRoot = Path.GetDirectoryName(Application.dataPath);

        /// <summary> このセッションで読み込んだ（または作った）Controller。キーはアセットパス </summary>
        public IEnumerable<KeyValuePair<string, AnimatorController>> LoadedControllers => controllers;

        /// <summary> 編集前にファイルと.metaの内容を控える。同じパスは最初の1回だけ記録する </summary>
        public void Track(string assetPath)
        {
            if (backups.ContainsKey(assetPath))
            {
                return;
            }
            var fullPath = Path.Combine(projectRoot, assetPath);
            backups[assetPath] = File.Exists(fullPath) ? File.ReadAllBytes(fullPath) : null;
            metaBackups[assetPath] = File.Exists(fullPath + ".meta") ? File.ReadAllBytes(fullPath + ".meta") : null;
        }

        /// <summary> 既存のアセットを作り直すために削除する。Trackで控えた.metaを、作り直した後にRestoreMetaで戻してGUIDを保つ </summary>
        public void DeleteForOverwrite(string assetPath)
        {
            AssetDatabase.DeleteAsset(assetPath);
        }

        /// <summary> 作り直したアセットに、元の.meta（GUID）を戻して読み込み直す </summary>
        public void RestoreMeta(string assetPath)
        {
            if (metaBackups.TryGetValue(assetPath, out var meta) && meta != null)
            {
                File.WriteAllBytes(Path.Combine(projectRoot, assetPath) + ".meta", meta);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }
        }

        /// <summary> AnimatorControllerを読み込む。存在しなければnullとerrorを返す </summary>
        public AnimatorController LoadController(string controllerPath, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(controllerPath))
            {
                error = "ControllerPath を指定してください";
                return null;
            }
            if (controllers.TryGetValue(controllerPath, out var cached))
            {
                return cached;
            }
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
            {
                error = $"AnimatorControllerが見つかりません: {controllerPath}";
                return null;
            }
            Track(controllerPath);
            controllers[controllerPath] = controller;
            return controller;
        }

        /// <summary> 新規に作ったControllerをこのセッションの管理下に置く </summary>
        public void RegisterController(string controllerPath, AnimatorController controller)
        {
            controllers[controllerPath] = controller;
            modifiedPaths.Add(controllerPath);
        }

        /// <summary> 変更したアセットとして記録する。保存の対象になる </summary>
        public void MarkModified(string assetPath)
        {
            modifiedPaths.Add(assetPath);
        }

        /// <summary> 独立した.animを読み込む。存在しなければnullとerrorを返す </summary>
        public AnimationClip LoadIndependentClip(string clipPath, out string error)
        {
            if (!IsValidPath(clipPath, ".anim", out error))
            {
                return null;
            }
            if (clips.TryGetValue(clipPath, out var cached))
            {
                return cached;
            }
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (clip == null)
            {
                error = $"AnimationClipが見つかりません: {clipPath}";
                return null;
            }
            Track(clipPath);
            clips[clipPath] = clip;
            return clip;
        }

        /// <summary> 新規に作った独立Clipをこのセッションの管理下に置く </summary>
        public void RegisterClip(string clipPath, AnimationClip clip)
        {
            clips[clipPath] = clip;
            modifiedPaths.Add(clipPath);
        }

        /// <summary> Controllerのサブアセットから名前でClipを探す。見つからなければ候補付きのerrorを返す </summary>
        public AnimationClip LoadSubClip(string controllerPath, string clipName, out string error)
        {
            var controller = LoadController(controllerPath, out error);
            if (controller == null)
            {
                return null;
            }
            var subClips = GetSubClips(controllerPath);
            var clip = subClips.FirstOrDefault(candidate => candidate.name == clipName);
            if (clip == null)
            {
                error = $"サブアセットのClipが見つかりません: {clipName}（候補: {string.Join(", ", subClips.Select(candidate => candidate.name))}）";
            }
            return clip;
        }

        /// <summary> Controllerのサブアセットとして持つClipの一覧 </summary>
        public static List<AnimationClip> GetSubClips(string controllerPath)
        {
            return AssetDatabase.LoadAllAssetsAtPath(controllerPath).OfType<AnimationClip>().ToList();
        }

        /// <summary> 編集対象のClipを解決する。ClipPath があれば独立Clip、なければ ControllerPath + Clip のサブアセット。ownerPathはClipを保持するアセットのパス </summary>
        public AnimationClip ResolveClip(string clipPath, string controllerPath, string clipName, out string ownerPath, out string error)
        {
            if (!string.IsNullOrEmpty(clipPath))
            {
                ownerPath = clipPath;
                return LoadIndependentClip(clipPath, out error);
            }
            ownerPath = controllerPath;
            if (string.IsNullOrEmpty(controllerPath) || string.IsNullOrEmpty(clipName))
            {
                error = "ClipPath、または ControllerPath と Clip を指定してください";
                return null;
            }
            return LoadSubClip(controllerPath, clipName, out error);
        }

        /// <summary> Motionの指定を解決する。「asset:パス」「asset:パス#名前」はアセット、「sub:名前」またはただの名前はControllerのサブアセット </summary>
        public Motion ResolveMotion(string controllerPath, string spec, out string error)
        {
            error = null;
            if (spec.StartsWith(AssetPrefix))
            {
                var assetSpec = spec.Substring(AssetPrefix.Length);
                var separatorIndex = assetSpec.IndexOf('#');
                var assetPath = separatorIndex < 0 ? assetSpec : assetSpec.Substring(0, separatorIndex);
                Motion motion;
                if (separatorIndex < 0)
                {
                    motion = AssetDatabase.LoadAssetAtPath<Motion>(assetPath);
                }
                else
                {
                    var subName = assetSpec.Substring(separatorIndex + 1);
                    motion = AssetDatabase.LoadAllAssetsAtPath(assetPath).OfType<Motion>().FirstOrDefault(candidate => candidate.name == subName);
                }
                if (motion == null)
                {
                    error = $"Motionが見つかりません: {spec}";
                }
                return motion;
            }

            var clipName = spec.StartsWith(SubPrefix) ? spec.Substring(SubPrefix.Length) : spec;
            return LoadSubClip(controllerPath, clipName, out error);
        }

        /// <summary> 保存の直前に削除するアセットを登録する </summary>
        public void ScheduleDelete(string assetPath)
        {
            if (!pendingDeletes.Contains(assetPath))
            {
                pendingDeletes.Add(assetPath);
            }
        }

        /// <summary> 変更したアセットだけを保存し、予約した削除を実行する </summary>
        public void Commit()
        {
            foreach (var assetPath in modifiedPaths)
            {
                // サブアセットのClipや非表示のステートはメインアセットと同じファイルに保存されるので、まとめて保存対象にする
                foreach (var loadedObject in AssetDatabase.LoadAllAssetsAtPath(assetPath))
                {
                    EditorUtility.SetDirty(loadedObject);
                }
                AssetDatabase.SaveAssetIfDirty(AssetDatabase.GUIDFromAssetPath(assetPath));
            }
            foreach (var assetPath in pendingDeletes)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }
            foreach (var assetPath in modifiedPaths.Where(path => File.Exists(Path.Combine(projectRoot, path))))
            {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }
        }

        /// <summary> 新規作成したファイルを消し、既存のアセットはメモリ上の変更を破棄してバックアップの内容で読み込み直す </summary>
        public void Rollback()
        {
            foreach (var pair in backups)
            {
                if (pair.Value == null)
                {
                    AssetDatabase.DeleteAsset(pair.Key);
                    continue;
                }

                // ImportAssetだけではメモリ上の変更済みオブジェクトが残り、後の保存でディスクに書き戻されてしまう
                var loadedObjects = AssetDatabase.LoadAllAssetsAtPath(pair.Key);
                var fullPath = Path.Combine(projectRoot, pair.Key);
                if (!File.Exists(fullPath) || !File.ReadAllBytes(fullPath).SequenceEqual(pair.Value))
                {
                    File.WriteAllBytes(fullPath, pair.Value);
                }
                var meta = metaBackups[pair.Key];
                var metaPath = fullPath + ".meta";
                if (meta != null && (!File.Exists(metaPath) || !File.ReadAllBytes(metaPath).SequenceEqual(meta)))
                {
                    File.WriteAllBytes(metaPath, meta);
                }
                foreach (var loadedObject in loadedObjects)
                {
                    EditorUtility.ClearDirty(loadedObject);
                    Resources.UnloadAsset(loadedObject);
                }
                AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }
        }

        /// <summary> アセットパスがAssets/以下（「..」を含まない）の指定拡張子か確認する </summary>
        public static bool IsValidPath(string assetPath, string extension, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith("Assets/") || assetPath.Contains("..") || !assetPath.EndsWith(extension, System.StringComparison.OrdinalIgnoreCase))
            {
                error = $"Assets/ 以下の {extension} ファイルのパスを指定してください: {assetPath}";
                return false;
            }
            return true;
        }

        /// <summary> アセットパスの親フォルダを（無ければ）作る </summary>
        public static void EnsureParentFolder(string assetPath)
        {
            EnsureFolder(Path.GetDirectoryName(assetPath).Replace('\\', '/'));
        }

        /// <summary> Assets/ 以下のフォルダを親から順に（無ければ）作る </summary>
        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }
            var parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}
