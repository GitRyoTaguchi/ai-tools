using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> Prefabインスタンスのオーバーライド（値の変更・コンポーネント/オブジェクトの追加・削除）を集める </summary>
    public class PrefabOverrideCollector
    {
        private readonly SerializedJsonWriter writer;
        private readonly Func<Component, ComponentSnapshot> buildComponent;
        private readonly Func<GameObject, NodeSnapshot> buildNode;

        /// <summary> 追加された要素のスナップショット化は、渡された関数に任せる </summary>
        /// <param name="buildComponent"> 追加されたコンポーネントをスナップショットにする </param>
        /// <param name="buildNode"> 追加されたオブジェクトをスナップショットにする </param>
        public PrefabOverrideCollector(SerializedJsonWriter writer, Func<Component, ComponentSnapshot> buildComponent, Func<GameObject, NodeSnapshot> buildNode)
        {
            this.writer = writer;
            this.buildComponent = buildComponent;
            this.buildNode = buildNode;
        }

        /// <summary>
        /// パスはimport時に「オブジェクト削除→オブジェクト追加」をした直後（改名を適用する前）の階層で解決できる形で出力する
        /// そのためインスタンス内のオブジェクトは、改名後ではなく元Prefab側の名前でパスを組み立てる
        /// </summary>
        public OverrideSnapshot Collect(GameObject instanceRoot)
        {
            var root = instanceRoot.transform;
            var sourceRoot = PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot).transform;
            // GetPathの判定と値の変更の走査の両方で使うので、最初に作る
            var instanceObjects = new HashSet<Transform>(EnumerateInstanceObjects(root));
            // インスタンスルートからの相対パス。インスタンス内のオブジェクトは元Prefab側の名前で組み立てる
            string GetPath(Transform target) => ObjectPathUtility.GetRelativePath(target, root,
                transform => instanceObjects.Contains(transform) ? PrefabUtility.GetCorrespondingObjectFromSource(transform.gameObject).name : transform.name);

            var result = new OverrideSnapshot
            {
                RemovedObjects = PrefabUtility.GetRemovedGameObjects(instanceRoot)
                    .Select(removed => ObjectPathUtility.GetRelativePath(removed.assetGameObject.transform, sourceRoot))
                    .ToList(),
                AddedObjects = PrefabUtility.GetAddedGameObjects(instanceRoot)
                    .Select(added => added.instanceGameObject.transform)
                    .OrderBy(added => added.GetSiblingIndex())
                    .Select(added => new AddedObjectOverride
                    {
                        Parent = GetPath(added.parent),
                        SiblingIndex = added.GetSiblingIndex(),
                        Node = buildNode(added.gameObject),
                    })
                    .ToList(),
                RemovedComponents = PrefabUtility.GetRemovedComponents(instanceRoot)
                    .Select(removed => new RemovedComponentOverride
                    {
                        Target = GetPath(removed.containingInstanceGameObject.transform),
                        Component = ComponentLocator.GetKey(removed.assetComponent),
                    })
                    .ToList(),
                AddedComponents = PrefabUtility.GetAddedComponents(instanceRoot)
                    .Where(added => added.instanceComponent != null)
                    .Select(added => new AddedComponentOverride
                    {
                        Target = GetPath(added.instanceComponent.transform),
                        Component = buildComponent(added.instanceComponent),
                    })
                    .ToList(),
                Properties = new List<PropertyOverride>(),
            };

            // 値の変更だけは一覧を返すAPIがないので、インスタンス内の全オブジェクトとコンポーネントを回って探す
            foreach (var transform in instanceObjects)
            {
                var target = GetPath(transform);
                // GameObject自体のプロパティのOverrideを集計
                CollectProperties(transform.gameObject, target, null, result.Properties);
                foreach (var component in transform.GetComponents<Component>())
                {
                    // 追加されたコンポーネントはaddedComponentsで丸ごと出力済みなので、値の差分には含めない
                    if (component != null && !PrefabUtility.IsAddedComponentOverride(component))
                    {
                        CollectProperties(component, target, ComponentLocator.GetKey(component), result.Properties);
                    }
                }
            }

            return Compact(result);
        }

        /// <summary> オーバーライドされているプロパティのパス一覧（配列・SerializeReferenceはまとめて1つ） </summary>
        public static List<string> GetOverriddenPaths(Object target)
        {
            var paths = new List<string>();
            foreach (var property in EnumerateOverriddenProperties(new SerializedObject(target)))
            {
                paths.Add(property.propertyPath);
            }
            return paths;
        }

        /// <summary> targetの上書きされているプロパティをresultsへ追加する </summary>
        private void CollectProperties(Object target, string targetPath, string componentKey, List<PropertyOverride> results)
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(target);
            foreach (var property in EnumerateOverriddenProperties(new SerializedObject(target)))
            {
                var isDefault = source != null && PrefabUtility.IsDefaultOverride(new PropertyModification { target = source, propertyPath = property.propertyPath });
                results.Add(new PropertyOverride
                {
                    Target = targetPath,
                    Component = componentKey,
                    Path = property.propertyPath,
                    Value = writer.Write(property),
                    IsDefault = isDefault ? true : (bool?)null,
                });
            }
        }

        /// <summary> 上書きされているプロパティを列挙する </summary>
        private static IEnumerable<SerializedProperty> EnumerateOverriddenProperties(SerializedObject serializedObject)
        {
            var iterator = serializedObject.GetIterator();
            if (!iterator.Next(true))
            {
                yield break;
            }
            do
            {
                if (iterator.prefabOverride && !SerializedJsonWriter.IsIgnored(iterator))
                {
                    foreach (var property in EnumerateOverriddenLeaves(iterator.Copy()))
                    {
                        yield return property;
                    }
                }
            } while (iterator.Next(false));
        }

        /// <summary> 構造体は変更された子だけを辿り、配列やSerializeReferenceは丸ごと1つの値として扱う </summary>
        private static IEnumerable<SerializedProperty> EnumerateOverriddenLeaves(SerializedProperty property)
        {
            var isStruct = property.propertyType == SerializedPropertyType.Generic && !property.isArray && property.hasChildren;
            if (!isStruct)
            {
                yield return property;
                yield break;
            }

            var found = false;
            var child = property.Copy();
            var end = property.GetEndProperty();
            child.Next(true);
            while (!SerializedProperty.EqualContents(child, end))
            {
                if (child.prefabOverride)
                {
                    found = true;
                    foreach (var leaf in EnumerateOverriddenLeaves(child.Copy()))
                    {
                        yield return leaf;
                    }
                }
                if (!child.Next(false))
                {
                    break;
                }
            }

            if (!found)
            {
                yield return property;
            }
        }

        /// <summary> 追加されたオブジェクトの配下はインスタンス外なので辿らない </summary>
        private static IEnumerable<Transform> EnumerateInstanceObjects(Transform current)
        {
            if (PrefabUtility.IsAddedGameObjectOverride(current.gameObject))
            {
                yield break;
            }
            yield return current;
            foreach (Transform child in current)
            {
                foreach (var descendant in EnumerateInstanceObjects(child))
                {
                    yield return descendant;
                }
            }
        }

        /// <summary> 空のリストをnullにして、出力から省く </summary>
        private static OverrideSnapshot Compact(OverrideSnapshot overrides)
        {
            overrides.Properties = NullIfEmpty(overrides.Properties);
            overrides.AddedComponents = NullIfEmpty(overrides.AddedComponents);
            overrides.RemovedComponents = NullIfEmpty(overrides.RemovedComponents);
            overrides.AddedObjects = NullIfEmpty(overrides.AddedObjects);
            overrides.RemovedObjects = NullIfEmpty(overrides.RemovedObjects);
            return overrides;
        }

        /// <summary> 空のリストならnullを返す </summary>
        private static List<T> NullIfEmpty<T>(List<T> list)
        {
            return list.Count == 0 ? null : list;
        }
    }
}
