using System;
using System.Collections.Generic;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> カーブの対象。Componentが0以上なら、略記の値配列 [x, y, z] のその要素を使う </summary>
    public readonly struct CurveTarget
    {
        public EditorCurveBinding Binding { get; }
        public int Component { get; }

        /// <summary> バインディングと略記の要素番号（なければ-1）を指定して作る </summary>
        public CurveTarget(EditorCurveBinding binding, int component)
        {
            Binding = binding;
            Component = component;
        }
    }

    /// <summary> Path / ComponentType / Property からカーブのバインディングを作る </summary>
    public static class CurveBindingParser
    {
        private static readonly string[] AxisSuffixes = { ".x", ".y", ".z" };

        // Transformの略記と実際のプロパティ名。rotationはオイラー角のカーブ
        private static readonly Dictionary<string, string> TransformShorthands = new Dictionary<string, string>
        {
            { "position", "m_LocalPosition" },
            { "rotation", "localEulerAnglesRaw" },
            { "scale", "m_LocalScale" },
        };

        /// <summary> カーブの対象を解決する。略記(position等)なら x/y/z の3つ、通常は1つ </summary>
        public static List<CurveTarget> Parse(string path, string componentType, string property, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(property))
            {
                error = "Property を指定してください";
                return null;
            }

            var shorthandName = property.Split('.')[0];
            var isShorthand = (string.IsNullOrEmpty(componentType) || componentType == nameof(Transform)) && TransformShorthands.ContainsKey(shorthandName);
            var type = ResolveType(isShorthand && string.IsNullOrEmpty(componentType) ? nameof(Transform) : componentType, out error);
            if (type == null)
            {
                return null;
            }

            var targets = new List<CurveTarget>();
            if (!isShorthand)
            {
                targets.Add(new CurveTarget(EditorCurveBinding.FloatCurve(path ?? "", type, property), -1));
                return targets;
            }

            var actualName = TransformShorthands[shorthandName];
            var axisIndex = Array.IndexOf(AxisSuffixes, property.Substring(shorthandName.Length));
            if (property.Length > shorthandName.Length)
            {
                // 「position.x」のように軸まで指定された場合は1本だけ
                if (axisIndex < 0)
                {
                    error = $"Property を解釈できません: {property}";
                    return null;
                }
                targets.Add(new CurveTarget(EditorCurveBinding.FloatCurve(path ?? "", type, actualName + AxisSuffixes[axisIndex]), -1));
                return targets;
            }

            for (var axis = 0; axis < AxisSuffixes.Length; axis++)
            {
                targets.Add(new CurveTarget(EditorCurveBinding.FloatCurve(path ?? "", type, actualName + AxisSuffixes[axis]), axis));
            }
            return targets;
        }

        /// <summary> コンポーネント型名を解決する。GameObject自体(m_IsActive等)も指定できる </summary>
        public static Type ResolveType(string typeName, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(typeName))
            {
                error = "ComponentType を指定してください（例: Transform, SpriteRenderer, Image, GameObject）";
                return null;
            }
            if (typeName == nameof(GameObject))
            {
                return typeof(GameObject);
            }
            var type = ComponentLocator.ResolveType(typeName);
            if (type == null)
            {
                error = $"コンポーネント型が見つかりません: {typeName}";
            }
            return type;
        }
    }
}
