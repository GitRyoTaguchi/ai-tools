using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> スナップショットに何を出力するかの設定 </summary>
    public class SnapshotOptions
    {
        /// <summary> falseならネストPrefabは「元Prefabの参照 + オーバーライド」だけを出す </summary>
        public bool ExpandNested { get; set; }

        /// <summary> 追加直後の値と同じプロパティを省く </summary>
        public bool OmitDefaults { get; set; }

        public bool IncludeChildren { get; set; } = true;

        /// <summary> 起点からの子の深さの上限。負なら無制限 </summary>
        public int MaxDepth { get; set; } = -1;

        /// <summary> 指定したキーのコンポーネントだけ出す（起点ノードのみ） </summary>
        public string ComponentKey { get; set; }

        /// <summary> 指定したプロパティだけ出す（ComponentKeyと併用） </summary>
        public string PropertyPath { get; set; }
    }

    /// <summary> GameObject階層をNodeSnapshotにする。export-prefab と object-detail で共通に使う </summary>
    public class SnapshotBuilder : IDisposable
    {
        private const string DefaultTag = "Untagged";
        private const int DefaultLayer = 0;

        private readonly SnapshotOptions options;
        private readonly SerializedJsonWriter writer;
        private readonly PrefabOverrideCollector overrideCollector;
        private readonly DefaultComponentValues defaultValues = new DefaultComponentValues();

        public List<string> Warnings { get; } = new List<string>();
        public int NodeCount { get; private set; }
        public int ComponentCount { get; private set; }
        public int OverrideCount { get; private set; }

        /// <summary> optionsに従ってスナップショットを作る準備をする </summary>
        /// <param name="scopeRoot"> Prefab内参照（ref）の基準。シーンならnull </param>
        public SnapshotBuilder(Transform scopeRoot, SnapshotOptions options)
        {
            this.options = options;
            writer = new SerializedJsonWriter(new ObjectReferenceCodec(scopeRoot));
            // オーバーライドとして追加されたものは、ネストの深さに関係なく丸ごと出力する
            overrideCollector = new PrefabOverrideCollector(writer, BuildComponent, gameObject => BuildNode(gameObject, 0, true));
        }

        /// <summary> targetを起点にスナップショットを作る </summary>
        public NodeSnapshot Build(GameObject target)
        {
            return BuildNode(target, 0, false);
        }

        /// <summary> 初期値の取得に使ったプレビューシーンを閉じる </summary>
        public void Dispose()
        {
            defaultValues.Dispose();
        }

        /// <summary> GameObject1つ分と、設定に応じてその子孫をスナップショットにする </summary>
        private NodeSnapshot BuildNode(GameObject target, int depth, bool ignoreDepthLimit)
        {
            NodeCount++;
            var node = new NodeSnapshot
            {
                Name = target.name,
                Active = target.activeSelf ? (bool?)null : false,
                Tag = target.CompareTag(DefaultTag) ? null : target.tag,
                Layer = target.layer == DefaultLayer ? null : LayerMask.LayerToName(target.layer),
                StaticFlags = GetStaticFlags(target),
            };

            if (PrefabUtility.IsAnyPrefabInstanceRoot(target))
            {
                node.Prefab = CreateLink(PrefabUtility.GetCorrespondingObjectFromSource(target));
                if (!options.ExpandNested && PrefabUtility.IsOutermostPrefabInstanceRoot(target))
                {
                    node.Overrides = overrideCollector.Collect(target);
                    OverrideCount += node.Overrides.Count;
                    return node;
                }
            }
            if (options.ExpandNested && PrefabUtility.IsAddedGameObjectOverride(target))
            {
                node.Added = true;
            }

            node.Components = target.GetComponents<Component>()
                .Where(component => IsTargetComponent(component, target, depth))
                .Select(BuildComponent)
                .ToList();
            if (target.GetComponents<Component>().Any(component => component == null))
            {
                Warnings.Add($"{target.name}: Missingスクリプトがあるため出力していません");
            }

            var withinDepth = ignoreDepthLimit || options.MaxDepth < 0 || depth < options.MaxDepth;
            if (options.IncludeChildren && withinDepth && target.transform.childCount > 0)
            {
                node.Children = new List<NodeSnapshot>();
                foreach (Transform child in target.transform)
                {
                    node.Children.Add(BuildNode(child.gameObject, depth + 1, ignoreDepthLimit));
                }
            }
            return node;
        }

        /// <summary> 出力対象のコンポーネントか。ComponentKeyの絞り込みは起点ノードにだけ効く </summary>
        private bool IsTargetComponent(Component component, GameObject target, int depth)
        {
            if (component == null)
            {
                return false;
            }
            if (depth > 0 || string.IsNullOrEmpty(options.ComponentKey))
            {
                return true;
            }
            return ComponentLocator.Find(target, options.ComponentKey, out _) == component;
        }

        /// <summary> コンポーネント1つ分をスナップショットにする </summary>
        private ComponentSnapshot BuildComponent(Component component)
        {
            ComponentCount++;
            var type = component.GetType();
            var key = ComponentLocator.GetKey(component);
            var serializedObject = new SerializedObject(component);
            var snapshot = new ComponentSnapshot
            {
                Type = ComponentLocator.GetTypeId(type),
                Key = key == type.Name ? null : key,
                Props = BuildProps(serializedObject, type),
            };

            if (options.ExpandNested && PrefabUtility.IsPartOfPrefabInstance(component))
            {
                if (PrefabUtility.IsAddedComponentOverride(component))
                {
                    snapshot.Added = true;
                }
                else
                {
                    var overridden = PrefabOverrideCollector.GetOverriddenPaths(component);
                    snapshot.OverriddenProps = overridden.Count > 0 ? overridden : null;
                }
            }
            return snapshot;
        }

        /// <summary> 出力する値を作る。PropertyPathの指定があればそのプロパティだけにする </summary>
        private JObject BuildProps(SerializedObject serializedObject, Type type)
        {
            if (!string.IsNullOrEmpty(options.PropertyPath))
            {
                var property = serializedObject.FindProperty(options.PropertyPath);
                if (property == null)
                {
                    Warnings.Add($"{type.Name}: プロパティが見つかりません: {options.PropertyPath}");
                    return new JObject();
                }
                return new JObject { [options.PropertyPath] = writer.Write(property) };
            }

            var props = writer.WriteObject(serializedObject);
            if (options.OmitDefaults)
            {
                defaultValues.RemoveDefaults(type, props);
            }
            return props.Count > 0 ? props : null;
        }

        /// <summary> Staticのフラグを返す。なければnull </summary>
        private static int? GetStaticFlags(GameObject target)
        {
            var flags = (int)GameObjectUtility.GetStaticEditorFlags(target);
            return flags == 0 ? (int?)null : flags;
        }

        /// <summary> 元Prefabへの参照を作る </summary>
        private static PrefabLink CreateLink(GameObject sourcePrefab)
        {
            var path = AssetDatabase.GetAssetPath(sourcePrefab);
            return new PrefabLink { Asset = path, Guid = AssetDatabase.AssetPathToGUID(path) };
        }
    }
}
