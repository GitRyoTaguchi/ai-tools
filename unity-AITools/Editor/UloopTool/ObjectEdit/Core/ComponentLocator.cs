using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> コンポーネント型の解決と「Image」「Image#1」形式のキーによるコンポーネント特定 </summary>
    public static class ComponentLocator
    {
        private const char IndexSeparator = '#';

        private static Dictionary<string, int> shortNameCounts;

        /// <summary> 短い型名・完全名・「完全名, アセンブリ名」のいずれでも解決する </summary>
        public static Type ResolveType(string typeName)
        {
            var separatorIndex = typeName.IndexOf(',');
            var name = separatorIndex < 0 ? typeName.Trim() : typeName.Substring(0, separatorIndex).Trim();
            var assemblyName = separatorIndex < 0 ? null : typeName.Substring(separatorIndex + 1).Trim();
            return TypeCache.GetTypesDerivedFrom<Component>()
                .Append(typeof(Transform))
                .FirstOrDefault(type => (type.FullName == name || type.Name == name)
                    && (assemblyName == null || type.Assembly.GetName().Name == assemblyName));
        }

        /// <summary> 短い型名で一意に引けるならそれを、重複するなら「完全名, アセンブリ名」を返す </summary>
        public static string GetTypeId(Type type)
        {
            return GetShortNameCounts()[type.Name] == 1 ? type.Name : $"{type.FullName}, {type.Assembly.GetName().Name}";
        }

        /// <summary> 短い型名ごとの型の数。重複していないかの判定に使う </summary>
        private static Dictionary<string, int> GetShortNameCounts()
        {
            // ドメインリロードで型が変わるまでは同じ結果なので使い回す
            return shortNameCounts ??= TypeCache.GetTypesDerivedFrom<Component>()
                .Append(typeof(Transform))
                .GroupBy(type => type.Name)
                .ToDictionary(group => group.Key, group => group.Count());
        }

        /// <summary> 同じ型の2つ目以降だけ「#番号」を付けたキー </summary>
        public static string GetKey(Component component)
        {
            var type = component.GetType();
            var index = Array.IndexOf(component.GetComponents(type).Where(candidate => candidate.GetType() == type).ToArray(), component);
            return index == 0 ? type.Name : $"{type.Name}{IndexSeparator}{index}";
        }

        /// <summary> 「Image」「Image#1」形式のキーでコンポーネントを探す。見つからなければnullとerrorを返す </summary>
        public static Component Find(GameObject target, string key, out string error)
        {
            error = null;
            var separatorIndex = key.LastIndexOf(IndexSeparator);
            var index = 0;
            var hasIndex = separatorIndex >= 0 && int.TryParse(key.Substring(separatorIndex + 1), out index);
            var typeName = hasIndex ? key.Substring(0, separatorIndex) : key;

            var component = target.GetComponents<Component>()
                .Where(candidate => candidate != null && (candidate.GetType().Name == typeName || candidate.GetType().FullName == typeName))
                .ElementAtOrDefault(index);
            if (component == null)
            {
                error = $"{target.name} に {key} がありません";
            }
            return component;
        }

        /// <summary> ObjectReferenceフィールドの要求型（PPtr&lt;$Type&gt;）がコンポーネントならその型を返す </summary>
        public static Type ResolveReferencedComponentType(SerializedProperty property)
        {
            var typeName = property.type;
            var start = typeName.IndexOf('$');
            var end = typeName.LastIndexOf('>');
            if (start < 0 || end <= start)
            {
                return null;
            }
            return ResolveType(typeName.Substring(start + 1, end - start - 1));
        }
    }
}
