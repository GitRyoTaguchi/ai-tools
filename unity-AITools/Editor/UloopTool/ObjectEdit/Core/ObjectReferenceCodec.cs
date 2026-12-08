using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AITools.Editor.ObjectEdit
{
    /// <summary>
    /// ObjectReferenceのJSON表現。export→importで同じ参照に戻せる形にする
    /// アセット: {"asset","guid","fileId"?,"name"?} / スコープ内: {"ref","component"?} / シーン: {"scene","component"?}
    /// </summary>
    public class ObjectReferenceCodec
    {
        private const string AssetKey = "asset";
        private const string GuidKey = "guid";
        private const string FileIdKey = "fileId";
        private const string NameKey = "name";
        private const string RefKey = "ref";
        private const string SceneKey = "scene";
        private const string ComponentKey = "component";

        // Prefab内参照の基準。シーンを対象にするときはnull
        private readonly Transform scopeRoot;

        /// <summary> scopeRootはPrefab内参照の基準。シーンを対象にするときはnull </summary>
        public ObjectReferenceCodec(Transform scopeRoot)
        {
            this.scopeRoot = scopeRoot;
        }

        /// <summary> ObjectReferenceをJSONにする。アセット・スコープ内・シーンのいずれの参照かで形式が変わる </summary>
        public JToken Write(Object target)
        {
            if (target == null)
            {
                return JValue.CreateNull();
            }

            if (EditorUtility.IsPersistent(target))
            {
                return WriteAsset(target);
            }

            var gameObject = target is Component component ? component.gameObject : target as GameObject;
            if (gameObject == null)
            {
                return new JObject { [NameKey] = target.name, ["type"] = target.GetType().Name };
            }

            var result = scopeRoot != null && gameObject.transform.IsChildOf(scopeRoot)
                ? new JObject { [RefKey] = ObjectPathUtility.GetRelativePath(gameObject.transform, scopeRoot) }
                : new JObject { [SceneKey] = ObjectPathUtility.GetScenePath(gameObject.transform) };
            if (target is Component referencedComponent)
            {
                result[ComponentKey] = ComponentLocator.GetKey(referencedComponent);
            }
            return result;
        }

        /// <summary> fieldTypeがコンポーネント型なら、GameObjectを指していてもそのコンポーネントを返す </summary>
        public bool TryRead(JToken token, SerializedProperty property, out Object result, out string error)
        {
            result = null;
            error = null;
            if (token == null || token.Type == JTokenType.Null)
            {
                return true;
            }
            if (!(token is JObject reference))
            {
                error = "参照は {\"asset\":..} / {\"ref\":..} / {\"scene\":..} / null で指定してください";
                return false;
            }

            if (reference[GuidKey] != null || reference[AssetKey] != null)
            {
                result = ReadAsset(reference, out error);
                return result != null;
            }

            GameObject gameObject;
            if (reference[RefKey] != null)
            {
                var path = reference.Value<string>(RefKey);
                gameObject = scopeRoot != null ? ObjectPathUtility.FindRelative(scopeRoot, path)?.gameObject : ObjectPathUtility.FindInScene(path);
            }
            else if (reference[SceneKey] != null)
            {
                gameObject = ObjectPathUtility.FindInScene(reference.Value<string>(SceneKey));
            }
            else
            {
                error = $"参照の形式が不正です: {reference.ToString(Newtonsoft.Json.Formatting.None)}";
                return false;
            }

            if (gameObject == null)
            {
                error = $"参照先が見つかりません: {reference.ToString(Newtonsoft.Json.Formatting.None)}";
                return false;
            }

            var componentKey = reference.Value<string>(ComponentKey);
            if (componentKey != null)
            {
                result = ComponentLocator.Find(gameObject, componentKey, out error);
                return result != null;
            }
            result = ResolveComponentIfNeeded(gameObject, property, out error);
            return result != null;
        }

        /// <summary> GameObjectを指定してもフィールドがコンポーネント型なら、そのコンポーネントを返す </summary>
        public static Object ResolveComponentIfNeeded(Object target, SerializedProperty property, out string error)
        {
            error = null;
            if (!(target is GameObject gameObject))
            {
                return target;
            }

            var componentType = ComponentLocator.ResolveReferencedComponentType(property);
            if (componentType == null)
            {
                return target;
            }

            var component = gameObject.GetComponent(componentType);
            if (component == null)
            {
                error = $"{gameObject.name} に {componentType.Name} がありません";
            }
            return component;
        }

        /// <summary> アセット参照をパスとGUID（サブアセットならfileIdと名前も）で表す </summary>
        private static JObject WriteAsset(Object target)
        {
            var path = AssetDatabase.GetAssetPath(target);
            var result = new JObject { [AssetKey] = path };
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(target, out var guid, out long fileId))
            {
                result[GuidKey] = guid;
            }
            // メインアセットはパスだけで引けるので、サブアセット（Sprite等）のときだけfileIdを残す
            if (!AssetDatabase.IsMainAsset(target))
            {
                result[FileIdKey] = fileId;
                result[NameKey] = target.name;
            }
            return result;
        }

        /// <summary> GUIDを優先してアセットを探す。移動されていてもたどれる </summary>
        private static Object ReadAsset(JObject reference, out string error)
        {
            error = null;
            var guid = reference.Value<string>(GuidKey);
            var path = string.IsNullOrEmpty(guid) ? null : AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path))
            {
                path = reference.Value<string>(AssetKey);
            }

            Object result;
            var fileIdToken = reference[FileIdKey];
            if (fileIdToken == null)
            {
                result = AssetDatabase.LoadMainAssetAtPath(path);
            }
            else
            {
                var fileId = fileIdToken.Value<long>();
                result = AssetDatabase.LoadAllAssetsAtPath(path)
                    .FirstOrDefault(asset => AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out _, out long candidateId) && candidateId == fileId);
            }

            if (result == null)
            {
                error = $"アセットが見つかりません: {reference.ToString(Newtonsoft.Json.Formatting.None)}";
            }
            return result;
        }
    }
}
