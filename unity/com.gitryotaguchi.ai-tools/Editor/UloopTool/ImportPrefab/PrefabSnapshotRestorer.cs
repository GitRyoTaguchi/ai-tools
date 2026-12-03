using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AITools.Editor.ImportPrefab
{
    /// <summary>
    /// PrefabSnapshotからPrefabを組み立てる
    /// 参照先がすべて揃ってから値を入れるため、「階層とコンポーネントの作成」→「値の書き込み」の2段階で処理する
    /// </summary>
    public class PrefabSnapshotRestorer
    {
        private const string NamePropertyPath = "m_Name";

        private readonly List<(Object target, JObject props)> pendingProps = new List<(Object, JObject)>();
        private readonly List<(Transform instanceRoot, PropertyOverride property)> pendingOverrides = new List<(Transform, PropertyOverride)>();
        private readonly List<(GameObject target, bool active)> pendingActiveStates = new List<(GameObject, bool)>();
        private Scene previewScene;

        public List<string> Errors { get; } = new List<string>();

        /// <summary> エラーが1つでもあれば保存しない </summary>
        public bool Restore(PrefabSnapshot snapshot, string outputPath)
        {
            // 作業中のオブジェクトで開いているシーンを汚さないよう、プレビューシーン上で組み立てる
            previewScene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = CreateNode(snapshot.Root, null);
                if (root == null)
                {
                    return false;
                }

                // オーバーライドのパスは改名前の名前なので、改名を含む値の適用より先にすべて解決する
                var resolvedOverrides = pendingOverrides
                    .Select(pending => (target: ResolveOverrideTarget(pending.instanceRoot, pending.property), pending.property))
                    .Where(resolved => resolved.target != null)
                    .ToList();

                // ref参照は改名後の名前で書かれているので、改名を先に適用してから他の値を入れる
                var reader = new SerializedJsonReader(new ObjectReferenceCodec(root.transform));
                foreach (var (target, property) in resolvedOverrides.Where(resolved => resolved.property.Path == NamePropertyPath))
                {
                    ApplyPropertyOverride(reader, target, property);
                }
                foreach (var (target, props) in pendingProps)
                {
                    reader.ReadObject(new SerializedObject(target), props);
                }
                foreach (var (target, property) in resolvedOverrides.Where(resolved => resolved.property.Path != NamePropertyPath))
                {
                    ApplyPropertyOverride(reader, target, property);
                }
                foreach (var (target, active) in pendingActiveStates)
                {
                    target.SetActive(active);
                }

                Errors.AddRange(reader.Errors);
                if (Errors.Count > 0)
                {
                    return false;
                }

                PrefabUtility.SaveAsPrefabAsset(root, outputPath, out var saved);
                if (!saved)
                {
                    Errors.Add($"Prefabの保存に失敗しました: {outputPath}");
                }
                return saved;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        /// <summary> 元Prefabがあればそのインスタンスを、なければ空のGameObjectを作る </summary>
        private GameObject CreateNode(NodeSnapshot node, Transform parent)
        {
            return node.Prefab != null ? CreatePrefabInstance(node, parent) : CreatePlainObject(node, parent);
        }

        /// <summary> GameObjectを作り、設定・コンポーネント・子を作る。値は後からまとめて書き込む </summary>
        private GameObject CreatePlainObject(NodeSnapshot node, Transform parent)
        {
            var gameObject = new GameObject(node.Name);
            // 値を入れ終わるまでExecuteAlwaysなスクリプトのAwake/OnEnableを走らせない（export時の初期値取得と条件を揃える）
            gameObject.SetActive(false);
            pendingActiveStates.Add((gameObject, node.Active ?? true));
            if (parent == null)
            {
                SceneManager.MoveGameObjectToScene(gameObject, previewScene);
            }
            else
            {
                gameObject.transform.SetParent(parent, false);
            }

            ApplyGameObjectSettings(gameObject, node);
            CreateComponents(gameObject, node.Components);
            foreach (var child in node.Children ?? Enumerable.Empty<NodeSnapshot>())
            {
                CreateNode(child, gameObject.transform);
            }
            return gameObject;
        }

        /// <summary> 元Prefabのインスタンスを作り、構造のオーバーライドを適用する </summary>
        private GameObject CreatePrefabInstance(NodeSnapshot node, Transform parent)
        {
            if (node.Components != null || node.Children != null)
            {
                Errors.Add($"{node.Name}: ネストPrefabを展開した形式（--expand-nested）はimportできません");
                return null;
            }

            var source = LoadPrefab(node.Prefab);
            if (source == null)
            {
                Errors.Add($"{node.Name}: 元Prefabが見つかりません: {node.Prefab.Asset}");
                return null;
            }

            var instance = parent == null
                ? (GameObject)PrefabUtility.InstantiatePrefab(source, previewScene)
                : (GameObject)PrefabUtility.InstantiatePrefab(source, parent);
            if (instance.name != node.Name)
            {
                instance.name = node.Name;
            }
            ApplyStructuralOverrides(instance, node.Overrides);
            return instance;
        }

        /// <summary> 削除はパスがずれないよう元Prefab基準で先にまとめて解決し、その後で追加する </summary>
        private void ApplyStructuralOverrides(GameObject instance, OverrideSnapshot overrides)
        {
            if (overrides == null)
            {
                return;
            }
            var root = instance.transform;

            var removedObjects = (overrides.RemovedObjects ?? new List<string>())
                .Select(path => (path, target: ObjectPathUtility.FindRelative(root, path)))
                .ToList();
            foreach (var (path, target) in removedObjects)
            {
                if (target == null)
                {
                    Errors.Add($"{instance.name}: 削除対象が見つかりません: {path}");
                    continue;
                }
                Object.DestroyImmediate(target.gameObject);
            }

            foreach (var added in overrides.AddedObjects ?? Enumerable.Empty<AddedObjectOverride>())
            {
                var parent = FindTarget(root, added.Parent);
                if (parent == null)
                {
                    continue;
                }
                var child = CreateNode(added.Node, parent);
                if (child != null)
                {
                    child.transform.SetSiblingIndex(added.SiblingIndex);
                }
            }

            var removedComponents = (overrides.RemovedComponents ?? new List<RemovedComponentOverride>())
                .Select(removed => FindComponent(root, removed.Target, removed.Component))
                .ToList();
            foreach (var component in removedComponents.Where(component => component != null))
            {
                Object.DestroyImmediate(component);
            }

            foreach (var added in overrides.AddedComponents ?? Enumerable.Empty<AddedComponentOverride>())
            {
                var target = FindTarget(root, added.Target);
                if (target != null)
                {
                    CreateComponents(target.gameObject, new List<ComponentSnapshot> { added.Component });
                }
            }

            foreach (var property in overrides.Properties ?? Enumerable.Empty<PropertyOverride>())
            {
                pendingOverrides.Add((root, property));
            }
        }

        /// <summary> RequireComponentで既に付いているものは再利用し、同じ型の何個目かで対応付ける </summary>
        private void CreateComponents(GameObject gameObject, List<ComponentSnapshot> components)
        {
            var occurrences = new Dictionary<Type, int>();
            foreach (var snapshot in components ?? Enumerable.Empty<ComponentSnapshot>())
            {
                var type = ComponentLocator.ResolveType(snapshot.Type);
                if (type == null)
                {
                    Errors.Add($"{gameObject.name}: コンポーネント型が見つかりません: {snapshot.Type}");
                    continue;
                }

                occurrences.TryGetValue(type, out var occurrence);
                occurrences[type] = occurrence + 1;
                var component = gameObject.GetComponents(type).Where(candidate => candidate.GetType() == type).ElementAtOrDefault(occurrence);
                if (component == null)
                {
                    component = ObjectOperations.AddComponent(gameObject, type);
                }
                if (component == null)
                {
                    Errors.Add($"{gameObject.name}: {type.Name} を追加できません");
                    continue;
                }

                if (snapshot.Props != null)
                {
                    pendingProps.Add((component, snapshot.Props));
                }
            }
        }

        /// <summary> プロパティのオーバーライドの対象（GameObjectまたはコンポーネント）を探す </summary>
        private Object ResolveOverrideTarget(Transform instanceRoot, PropertyOverride property)
        {
            if (property.Component != null)
            {
                return FindComponent(instanceRoot, property.Target, property.Component);
            }
            var target = FindTarget(instanceRoot, property.Target);
            return target != null ? target.gameObject : null;
        }

        /// <summary> オーバーライドの値を対象のプロパティへ書き込む </summary>
        private void ApplyPropertyOverride(SerializedJsonReader reader, Object target, PropertyOverride property)
        {
            var serializedObject = new SerializedObject(target);
            var serializedProperty = serializedObject.FindProperty(property.Path);
            if (serializedProperty == null)
            {
                Errors.Add($"{target.name}: プロパティが見つかりません: {property.Path}");
                return;
            }
            reader.Read(serializedProperty, property.Value);
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary> rootからの相対パスで探す。見つからなければErrorsに追加する </summary>
        private Transform FindTarget(Transform root, string path)
        {
            var target = ObjectPathUtility.FindRelative(root, path);
            if (target == null)
            {
                Errors.Add($"{root.name}: オブジェクトが見つかりません: {path}");
            }
            return target;
        }

        /// <summary> 相対パスのオブジェクトからキーでコンポーネントを探す。見つからなければErrorsに追加する </summary>
        private Component FindComponent(Transform root, string path, string componentKey)
        {
            var target = FindTarget(root, path);
            if (target == null)
            {
                return null;
            }

            var component = ComponentLocator.Find(target.gameObject, componentKey, out var error);
            if (component == null)
            {
                Errors.Add(error);
            }
            return component;
        }

        /// <summary> Tag・Layer・Staticフラグを適用する。定義されていないものはErrorsに追加する </summary>
        private void ApplyGameObjectSettings(GameObject gameObject, NodeSnapshot node)
        {
            if (node.Tag != null)
            {
                try
                {
                    gameObject.tag = node.Tag;
                }
                catch (UnityException)
                {
                    Errors.Add($"{node.Name}: タグが定義されていません: {node.Tag}");
                }
            }

            if (node.Layer != null)
            {
                var layer = LayerMask.NameToLayer(node.Layer);
                if (layer < 0)
                {
                    Errors.Add($"{node.Name}: レイヤーが定義されていません: {node.Layer}");
                }
                else
                {
                    gameObject.layer = layer;
                }
            }

            if (node.StaticFlags.HasValue)
            {
                GameObjectUtility.SetStaticEditorFlags(gameObject, (StaticEditorFlags)node.StaticFlags.Value);
            }
        }

        /// <summary> GUIDを優先して元Prefabを読み込む。移動されていてもたどれる </summary>
        private static GameObject LoadPrefab(PrefabLink link)
        {
            var path = string.IsNullOrEmpty(link.Guid) ? null : AssetDatabase.GUIDToAssetPath(link.Guid);
            return AssetDatabase.LoadAssetAtPath<GameObject>(string.IsNullOrEmpty(path) ? link.Asset : path);
        }
    }
}
