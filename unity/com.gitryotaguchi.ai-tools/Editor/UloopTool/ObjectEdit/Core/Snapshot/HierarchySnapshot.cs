using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AITools.Editor.ObjectEdit
{
    // export-prefab / object-detail が出力し、import-prefab が読むJSONのデータモデル
    // トークン削減のため、既定値（active=true, tag=Untagged等）や空リストはnullにして出力しない

    /// <summary> export-prefabが出力するファイル全体 </summary>
    public class PrefabSnapshot
    {
        public string Source { get; set; }
        public NodeSnapshot Root { get; set; }
        public List<string> Warnings { get; set; }
    }

    /// <summary> GameObject1つ分 </summary>
    public class NodeSnapshot
    {
        /// <summary> object-detailで起点ノードにだけ付ける </summary>
        public string Path { get; set; }

        public string Name { get; set; }
        public bool? Active { get; set; }
        public string Tag { get; set; }
        public string Layer { get; set; }
        public int? StaticFlags { get; set; }

        /// <summary> ネストPrefab（Variantならルート）のインスタンスであれば元Prefab </summary>
        public PrefabLink Prefab { get; set; }

        public OverrideSnapshot Overrides { get; set; }

        /// <summary> 展開表示時に、Prefabインスタンスへ追加されたオブジェクトであることを示す </summary>
        public bool? Added { get; set; }

        public List<ComponentSnapshot> Components { get; set; }
        public List<NodeSnapshot> Children { get; set; }
    }

    /// <summary> 元Prefabへの参照（パスとGUID） </summary>
    public class PrefabLink
    {
        public string Asset { get; set; }
        public string Guid { get; set; }
    }

    /// <summary> コンポーネント1つ分 </summary>
    public class ComponentSnapshot
    {
        /// <summary> 「完全名, アセンブリ名」 </summary>
        public string Type { get; set; }

        /// <summary> 同じ型が複数あるときの「Image#1」形式のキー（2つ目以降のみ） </summary>
        public string Key { get; set; }

        public bool? Added { get; set; }

        /// <summary> 展開表示時に、Overrideされているプロパティのパス </summary>
        public List<string> OverriddenProps { get; set; }

        public JObject Props { get; set; }
    }

    /// <summary> ネストPrefabのインスタンスに対するオーバーライドの集まり </summary>
    public class OverrideSnapshot
    {
        public List<PropertyOverride> Properties { get; set; }
        public List<AddedComponentOverride> AddedComponents { get; set; }
        public List<RemovedComponentOverride> RemovedComponents { get; set; }
        public List<AddedObjectOverride> AddedObjects { get; set; }

        /// <summary> 元Prefab内でのパス </summary>
        public List<string> RemovedObjects { get; set; }

        [JsonIgnore]
        public int Count => (Properties?.Count ?? 0) + (AddedComponents?.Count ?? 0) + (RemovedComponents?.Count ?? 0)
            + (AddedObjects?.Count ?? 0) + (RemovedObjects?.Count ?? 0);
    }

    /// <summary> プロパティの値のオーバーライド </summary>
    public class PropertyOverride
    {
        /// <summary> インスタンスルートからの相対パス。空ならルート </summary>
        public string Target { get; set; }

        /// <summary> コンポーネントのキー。nullならGameObject自体のプロパティ </summary>
        public string Component { get; set; }

        public string Path { get; set; }
        public JToken Value { get; set; }

        /// <summary> 位置や名前など、インスタンスなら必ず付くOverride </summary>
        public bool? IsDefault { get; set; }
    }

    /// <summary> インスタンスに追加されたコンポーネント </summary>
    public class AddedComponentOverride
    {
        public string Target { get; set; }
        public ComponentSnapshot Component { get; set; }
    }

    /// <summary> インスタンスから削除されたコンポーネント </summary>
    public class RemovedComponentOverride
    {
        public string Target { get; set; }

        /// <summary> 元Prefab側でのコンポーネントのキー </summary>
        public string Component { get; set; }
    }

    /// <summary> インスタンスに追加されたオブジェクト </summary>
    public class AddedObjectOverride
    {
        public string Parent { get; set; }
        public int SiblingIndex { get; set; }
        public NodeSnapshot Node { get; set; }
    }
}
