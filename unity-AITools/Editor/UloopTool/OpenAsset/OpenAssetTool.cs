using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AITools.Editor.OpenAsset
{
    /// <summary> アセットをEditorで開き、指定したGameObjectを選択するuloopカスタムツール。Prefabはプレハブモード、シーンはシーンとして開く </summary>
    [UnityCliLoopTool]
    public class OpenAssetTool : UnityCliLoopTool<OpenAssetSchema, OpenAssetResponse>
    {
        public override string ToolName => "open-asset";

        /// <summary> 非同期処理は不要なので、同期処理の結果をそのままTaskで返す </summary>
        protected override Task<OpenAssetResponse> ExecuteAsync(OpenAssetSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(parameters));
        }

        /// <summary> アセットの種類に応じて開き方を選ぶ。PlayMode中はシーン遷移で状態を壊すため開かない </summary>
        private static OpenAssetResponse Execute(OpenAssetSchema parameters)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return new OpenAssetResponse(false, "PlayMode中はアセットを開けません。先にStopしてください");
            }

            var assetPath = parameters.AssetPath.Replace('\\', '/');
            var mainAsset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (mainAsset == null)
            {
                return new OpenAssetResponse(false, $"アセットが見つかりません: {assetPath}");
            }

            long fileId = 0;
            if (!string.IsNullOrEmpty(parameters.FileId) && !long.TryParse(parameters.FileId, out fileId))
            {
                return new OpenAssetResponse(false, $"FileIdが整数ではありません: {parameters.FileId}");
            }

            if (mainAsset is SceneAsset)
            {
                return OpenScene(assetPath, fileId, parameters.ObjectPath);
            }
            // モデル（FBXなど）はプレハブモードで開けないので、アセットとして選択するだけにする
            if (mainAsset is GameObject prefabRoot && PrefabUtility.GetPrefabAssetType(prefabRoot) != PrefabAssetType.Model)
            {
                return OpenPrefab(assetPath, prefabRoot, fileId, parameters.ObjectPath);
            }
            return SelectAsset(assetPath, mainAsset, fileId);
        }

        /// <summary> Prefabをプレハブモードで開き、fileIDまたは階層パスで探したGameObjectを選択する。見つからなくても開いた時点で成功とする </summary>
        private static OpenAssetResponse OpenPrefab(string assetPath, GameObject prefabRoot, long fileId, string objectPath)
        {
            // プレハブモードの中のオブジェクトはアセットのfileIDを持たないので、先にアセット側で階層パスに直しておく
            var relativePath = fileId != 0 ? FindRelativePathInPrefabAsset(assetPath, prefabRoot, fileId) : null;

            var stage = PrefabStageUtility.OpenPrefab(assetPath);
            if (stage == null)
            {
                return new OpenAssetResponse(false, $"プレハブモードで開けませんでした: {assetPath}");
            }

            var contentsRoot = stage.prefabContentsRoot;
            GameObject target = null;
            if (relativePath != null)
            {
                var found = ObjectPathUtility.FindRelative(contentsRoot.transform, relativePath);
                target = found != null ? found.gameObject : null;
            }
            if (target == null && !string.IsNullOrEmpty(objectPath))
            {
                target = ObjectPathUtility.FindInPrefab(contentsRoot, objectPath);
            }
            return SelectGameObject(assetPath, target, contentsRoot.transform, fileId, objectPath);
        }

        /// <summary> Prefabアセットの中からfileIDが一致するGameObject（またはコンポーネントの持ち主）を探し、ルートからの相対パスを返す。無ければnull </summary>
        private static string FindRelativePathInPrefabAsset(string assetPath, GameObject prefabRoot, long fileId)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
            {
                if (asset == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out _, out long localId) || localId != fileId)
                {
                    continue;
                }
                var gameObject = asset as GameObject ?? (asset as Component)?.gameObject;
                if (gameObject != null)
                {
                    return ObjectPathUtility.GetRelativePath(gameObject.transform, prefabRoot.transform);
                }
            }
            return null;
        }

        /// <summary> シーンを開き（未保存の変更があればUnityの保存確認を出す）、fileIDまたは階層パスで探したGameObjectを選択する </summary>
        private static OpenAssetResponse OpenScene(string assetPath, long fileId, string objectPath)
        {
            // プレハブモードのままだとシーンのオブジェクトをHierarchyで選べないので、先にメインステージへ戻す
            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                StageUtility.GoToMainStage();
                if (PrefabStageUtility.GetCurrentPrefabStage() != null)
                {
                    return new OpenAssetResponse(false, "プレハブモードを閉じられませんでした（保存確認がキャンセルされました）");
                }
            }

            var scene = SceneManager.GetSceneByPath(assetPath);
            if (!scene.isLoaded)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    return new OpenAssetResponse(false, "シーンの切り替えがキャンセルされました");
                }
                scene = EditorSceneManager.OpenScene(assetPath, OpenSceneMode.Single);
                if (!scene.IsValid())
                {
                    return new OpenAssetResponse(false, $"シーンを開けませんでした: {assetPath}");
                }
            }

            var target = fileId != 0 ? FindInSceneByFileId(scene, assetPath, fileId) : null;
            if (target == null && !string.IsNullOrEmpty(objectPath))
            {
                target = ObjectPathUtility.FindInScene(objectPath);
            }
            return SelectGameObject(assetPath, target, null, fileId, objectPath);
        }

        /// <summary> シーン内でfileIDが一致するGameObject（またはコンポーネントの持ち主）を探す。無ければnull </summary>
        private static GameObject FindInSceneByFileId(Scene scene, string assetPath, long fileId)
        {
            // Prefabインスタンスでないオブジェクトは、GlobalObjectIdから直接引ける
            var globalId = $"GlobalObjectId_V1-2-{AssetDatabase.AssetPathToGUID(assetPath)}-{fileId}-0";
            if (GlobalObjectId.TryParse(globalId, out var parsedId))
            {
                var direct = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(parsedId);
                var directGameObject = direct as GameObject ?? (direct as Component)?.gameObject;
                if (directGameObject != null && directGameObject.scene == scene)
                {
                    return directGameObject;
                }
            }

            // Prefabインスタンスの中のオブジェクトは、YAML上のfileIDが元のfileIDとインスタンスのfileIDの組み合わせになるので総当たりで照合する
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                {
                    if (MatchesSceneFileId(transform.gameObject, fileId))
                    {
                        return transform.gameObject;
                    }
                    foreach (var component in transform.GetComponents<Component>())
                    {
                        // スクリプトが見つからないコンポーネントはnullになる
                        if (component != null && MatchesSceneFileId(component, fileId))
                        {
                            return transform.gameObject;
                        }
                    }
                }
            }
            return null;
        }

        /// <summary> シーンのYAML上のfileIDと一致するか。Prefabインスタンスの中身はUnityと同じ規則（XORして最上位ビットを落とす）で求める </summary>
        private static bool MatchesSceneFileId(Object target, long fileId)
        {
            var globalId = GlobalObjectId.GetGlobalObjectIdSlow(target);
            var objectId = (long)globalId.targetObjectId;
            var prefabId = (long)globalId.targetPrefabId;
            var localId = prefabId == 0 ? objectId : (objectId ^ prefabId) & long.MaxValue;
            return localId == fileId;
        }

        /// <summary> 見つかったGameObjectを選択し、Hierarchyでハイライトしてシーンビューで映す。見つからなければ開いたことだけを返す </summary>
        /// <param name="prefabRoot">プレハブモードのルート。シーンならnull（返す階層パスの起点に使う）</param>
        private static OpenAssetResponse SelectGameObject(string assetPath, GameObject target, Transform prefabRoot, long fileId, string objectPath)
        {
            if (target == null)
            {
                var requested = fileId != 0 || !string.IsNullOrEmpty(objectPath);
                var message = requested
                    ? $"{assetPath} を開きましたが、GameObjectが見つかりませんでした（FileId: {fileId}, ObjectPath: {objectPath}）"
                    : $"{assetPath} を開きました";
                return new OpenAssetResponse(true, message);
            }

            Selection.activeGameObject = target;
            EditorGUIUtility.PingObject(target);
            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.FrameSelected();
            }
            return new OpenAssetResponse(true, $"{assetPath} を開いて {target.name} を選択しました")
            {
                SelectedPath = prefabRoot != null
                    ? ObjectPathUtility.GetRelativePath(target.transform, prefabRoot)
                    : ObjectPathUtility.GetScenePath(target.transform),
            };
        }

        /// <summary> Prefab・シーン以外のアセットを選択してProjectウィンドウで示す。fileIDが一致するサブアセット（StateMachineBehaviourなど）があればそれを選択する </summary>
        private static OpenAssetResponse SelectAsset(string assetPath, Object mainAsset, long fileId)
        {
            Object target = mainAsset;
            if (fileId != 0)
            {
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
                {
                    if (asset != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out _, out long localId) && localId == fileId)
                    {
                        target = asset;
                        break;
                    }
                }
            }

            Selection.activeObject = target;
            EditorUtility.FocusProjectWindow();
            EditorGUIUtility.PingObject(mainAsset);
            return new OpenAssetResponse(true, $"{assetPath} を選択しました");
        }
    }
}
