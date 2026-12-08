using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.ObjectEdit
{
    /// <summary>
    /// SerializedObjectの値を配列・独自クラス・SerializeReferenceまで辿ってJSON化する
    /// Vector/Color/Rect等は数値配列、Enumは名前、SerializeReferenceは{"$type",...}で表す
    /// </summary>
    public class SerializedJsonWriter
    {
        public const string ManagedTypeKey = "$type";

        // Unity内部の管理用プロパティで、値として意味を持たないもの
        private static readonly HashSet<string> IgnoredProperties = new HashSet<string>
        {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset",
            "m_GameObject", "m_Script", "m_EditorHideFlags", "m_EditorClassIdentifier", "m_Father", "m_Children",
        };

        private readonly ObjectReferenceCodec referenceCodec;

        // SerializeReferenceの循環参照で無限再帰しないよう、辿っている途中のidを控える
        private readonly HashSet<long> visitingReferenceIds = new HashSet<long>();

        /// <summary> 参照の出力にreferenceCodecを使う </summary>
        public SerializedJsonWriter(ObjectReferenceCodec referenceCodec)
        {
            this.referenceCodec = referenceCodec;
        }

        /// <summary> 値として意味のないUnity内部のプロパティか </summary>
        public static bool IsIgnored(SerializedProperty property)
        {
            return property.depth == 0 && IgnoredProperties.Contains(property.name);
        }

        /// <summary> トップレベルのプロパティ名をキーにしたJSON </summary>
        public JObject WriteObject(SerializedObject serializedObject)
        {
            var result = new JObject();
            var iterator = serializedObject.GetIterator();
            if (!iterator.Next(true))
            {
                return result;
            }
            // コンポーネントのm_Nameは常に空の内部値なので出さない（GameObjectのm_Nameは意味があるので残す）
            var isComponent = serializedObject.targetObject is Component;
            do
            {
                if (!IsIgnored(iterator) && !(isComponent && iterator.name == "m_Name"))
                {
                    result[iterator.name] = Write(iterator);
                }
            } while (iterator.Next(false));
            return result;
        }

        /// <summary> propertyの値をJSONにする。配列・独自クラス・SerializeReferenceも辿る </summary>
        public JToken Write(SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    return property.type == "ulong" ? new JValue(property.ulongValue) : new JValue(property.longValue);
                case SerializedPropertyType.LayerMask:
                case SerializedPropertyType.ArraySize:
                    return property.intValue;
                case SerializedPropertyType.Character:
                    return ((char)property.intValue).ToString();
                case SerializedPropertyType.Boolean:
                    return property.boolValue;
                case SerializedPropertyType.Float:
                    return property.type == "double" ? property.doubleValue : ToJsonNumber(property.floatValue);
                case SerializedPropertyType.String:
                    return property.stringValue;
                case SerializedPropertyType.Enum:
                    // Flagsで複数ビットが立っているとindexが-1になるので数値で表す
                    return property.enumValueIndex >= 0 ? (JToken)property.enumNames[property.enumValueIndex] : property.intValue;
                case SerializedPropertyType.Color:
                    var color = property.colorValue;
                    return Numbers(color.r, color.g, color.b, color.a);
                case SerializedPropertyType.Vector2:
                    return Numbers(property.vector2Value.x, property.vector2Value.y);
                case SerializedPropertyType.Vector3:
                    return Numbers(property.vector3Value.x, property.vector3Value.y, property.vector3Value.z);
                case SerializedPropertyType.Vector4:
                    return Numbers(property.vector4Value.x, property.vector4Value.y, property.vector4Value.z, property.vector4Value.w);
                case SerializedPropertyType.Quaternion:
                    var rotation = property.quaternionValue;
                    return Numbers(rotation.x, rotation.y, rotation.z, rotation.w);
                case SerializedPropertyType.Rect:
                    var rect = property.rectValue;
                    return Numbers(rect.x, rect.y, rect.width, rect.height);
                case SerializedPropertyType.Bounds:
                    var bounds = property.boundsValue;
                    return new JArray(Numbers(bounds.center.x, bounds.center.y, bounds.center.z), Numbers(bounds.extents.x, bounds.extents.y, bounds.extents.z));
                case SerializedPropertyType.Vector2Int:
                    return new JArray(property.vector2IntValue.x, property.vector2IntValue.y);
                case SerializedPropertyType.Vector3Int:
                    return new JArray(property.vector3IntValue.x, property.vector3IntValue.y, property.vector3IntValue.z);
                case SerializedPropertyType.RectInt:
                    var rectInt = property.rectIntValue;
                    return new JArray(rectInt.x, rectInt.y, rectInt.width, rectInt.height);
                case SerializedPropertyType.BoundsInt:
                    var boundsInt = property.boundsIntValue;
                    return new JArray(new JArray(boundsInt.position.x, boundsInt.position.y, boundsInt.position.z), new JArray(boundsInt.size.x, boundsInt.size.y, boundsInt.size.z));
                case SerializedPropertyType.Hash128:
                    return property.hash128Value.ToString();
                case SerializedPropertyType.AnimationCurve:
                    return WriteCurve(property.animationCurveValue);
                case SerializedPropertyType.Gradient:
                    return WriteGradient(property.gradientValue);
                case SerializedPropertyType.ObjectReference:
                case SerializedPropertyType.ExposedReference:
                    return referenceCodec.Write(property.propertyType == SerializedPropertyType.ObjectReference ? property.objectReferenceValue : property.exposedReferenceValue);
                case SerializedPropertyType.ManagedReference:
                    return WriteManagedReference(property);
                default:
                    return WriteGeneric(property);
            }
        }

        /// <summary> floatをJSONの数値にする </summary>
        public static JToken ToJsonNumber(float value)
        {
            // 整数値は「0.0」ではなく「0」にしてトークンを減らす
            if (value == Math.Floor(value) && Math.Abs(value) < 1e9f)
            {
                return (long)value;
            }
            // floatをdoubleへ直接変換すると0.1が0.10000000149...になるため、最短表記を経由する
            return double.Parse(value.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        /// <summary> 配列・固定バッファ・独自クラスをJSONにする </summary>
        private JToken WriteGeneric(SerializedProperty property)
        {
            if (property.isArray)
            {
                var array = new JArray();
                for (var index = 0; index < property.arraySize; index++)
                {
                    array.Add(Write(property.GetArrayElementAtIndex(index)));
                }
                return array;
            }

            if (property.isFixedBuffer)
            {
                var buffer = new JArray();
                for (var index = 0; index < property.fixedBufferSize; index++)
                {
                    buffer.Add(Write(property.GetFixedBufferElementAtIndex(index)));
                }
                return buffer;
            }

            return WriteChildren(property, new JObject());
        }

        /// <summary> SerializeReferenceを型名付きのJSONにする。循環参照は「$cycle」で表す </summary>
        private JToken WriteManagedReference(SerializedProperty property)
        {
            if (property.managedReferenceValue == null)
            {
                return JValue.CreateNull();
            }

            var referenceId = property.managedReferenceId;
            if (!visitingReferenceIds.Add(referenceId))
            {
                return new JObject { ["$cycle"] = referenceId };
            }
            var result = WriteChildren(property, new JObject { [ManagedTypeKey] = property.managedReferenceFullTypename });
            visitingReferenceIds.Remove(referenceId);
            return result;
        }

        /// <summary> 子プロパティをプロパティ名をキーにしてresultへ書き込む </summary>
        private JObject WriteChildren(SerializedProperty property, JObject result)
        {
            var child = property.Copy();
            var end = property.GetEndProperty();
            if (!child.Next(true))
            {
                return result;
            }
            while (!SerializedProperty.EqualContents(child, end))
            {
                result[child.name] = Write(child);
                if (!child.Next(false))
                {
                    break;
                }
            }
            return result;
        }

        /// <summary> 数値の配列にする </summary>
        private static JArray Numbers(params float[] values)
        {
            var array = new JArray();
            foreach (var value in values)
            {
                array.Add(ToJsonNumber(value));
            }
            return array;
        }

        /// <summary> AnimationCurveをキーとラップモードのJSONにする </summary>
        private static JObject WriteCurve(AnimationCurve curve)
        {
            var keys = new JArray();
            foreach (var key in curve.keys)
            {
                keys.Add(new JArray(ToJsonNumber(key.time), ToJsonNumber(key.value), ToJsonNumber(key.inTangent), ToJsonNumber(key.outTangent),
                    ToJsonNumber(key.inWeight), ToJsonNumber(key.outWeight), (int)key.weightedMode));
            }
            return new JObject { ["keys"] = keys, ["pre"] = curve.preWrapMode.ToString(), ["post"] = curve.postWrapMode.ToString() };
        }

        /// <summary> Gradientをカラーキー・アルファキー・モードのJSONにする </summary>
        private static JObject WriteGradient(Gradient gradient)
        {
            var colorKeys = new JArray();
            foreach (var key in gradient.colorKeys)
            {
                colorKeys.Add(Numbers(key.time, key.color.r, key.color.g, key.color.b));
            }
            var alphaKeys = new JArray();
            foreach (var key in gradient.alphaKeys)
            {
                alphaKeys.Add(Numbers(key.time, key.alpha));
            }
            return new JObject { ["colorKeys"] = colorKeys, ["alphaKeys"] = alphaKeys, ["mode"] = gradient.mode.ToString() };
        }
    }
}
