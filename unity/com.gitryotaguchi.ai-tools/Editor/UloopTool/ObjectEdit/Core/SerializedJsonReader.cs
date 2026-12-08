using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> SerializedJsonWriterの形式のJSONをSerializedPropertyへ書き込む。失敗は止めずにErrorsへ集める </summary>
    public class SerializedJsonReader
    {
        private readonly ObjectReferenceCodec referenceCodec;

        public List<string> Errors { get; } = new List<string>();

        /// <summary> 参照の解決にreferenceCodecを使う </summary>
        public SerializedJsonReader(ObjectReferenceCodec referenceCodec)
        {
            this.referenceCodec = referenceCodec;
        }

        /// <summary> トップレベルのプロパティ名をキーにしたJSONを書き込んでApplyする </summary>
        public void ReadObject(SerializedObject serializedObject, JObject values)
        {
            foreach (var pair in values)
            {
                var property = serializedObject.FindProperty(pair.Key);
                if (property == null)
                {
                    Errors.Add($"{serializedObject.targetObject.GetType().Name}: プロパティが見つかりません: {pair.Key}");
                    continue;
                }
                Read(property, pair.Value);
            }
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary> JSONをpropertyへ書き込む。変換できない値は止めずにErrorsへ追加する </summary>
        public void Read(SerializedProperty property, JToken value)
        {
            try
            {
                ReadValue(property, value);
            }
            catch (Exception exception) when (exception is FormatException || exception is InvalidCastException
                || exception is OverflowException || exception is ArgumentException || exception is JsonException)
            {
                AddError(property, $"値を変換できません ({property.propertyType}): {value.ToString(Formatting.None)}");
            }
        }

        /// <summary> propertyTypeに応じてJSONの値を書き込む </summary>
        private void ReadValue(SerializedProperty property, JToken value)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    if (property.type == "ulong")
                    {
                        property.ulongValue = value.Value<ulong>();
                    }
                    else
                    {
                        property.longValue = value.Value<long>();
                    }
                    return;
                case SerializedPropertyType.LayerMask:
                case SerializedPropertyType.ArraySize:
                    property.intValue = value.Value<int>();
                    return;
                case SerializedPropertyType.Character:
                    property.intValue = value.Value<string>()[0];
                    return;
                case SerializedPropertyType.Boolean:
                    property.boolValue = value.Value<bool>();
                    return;
                case SerializedPropertyType.Float:
                    var number = ParseDouble(value);
                    if (property.type == "double")
                    {
                        property.doubleValue = number;
                    }
                    else
                    {
                        property.floatValue = (float)number;
                    }
                    return;
                case SerializedPropertyType.String:
                    property.stringValue = value.Value<string>();
                    return;
                case SerializedPropertyType.Enum:
                    ReadEnum(property, value);
                    return;
                case SerializedPropertyType.Color:
                    var color = Floats(value, 4);
                    property.colorValue = new Color(color[0], color[1], color[2], color[3]);
                    return;
                case SerializedPropertyType.Vector2:
                    var vector2 = Floats(value, 2);
                    property.vector2Value = new Vector2(vector2[0], vector2[1]);
                    return;
                case SerializedPropertyType.Vector3:
                    var vector3 = Floats(value, 3);
                    property.vector3Value = new Vector3(vector3[0], vector3[1], vector3[2]);
                    return;
                case SerializedPropertyType.Vector4:
                    var vector4 = Floats(value, 4);
                    property.vector4Value = new Vector4(vector4[0], vector4[1], vector4[2], vector4[3]);
                    return;
                case SerializedPropertyType.Quaternion:
                    var rotation = Floats(value, 4);
                    property.quaternionValue = new Quaternion(rotation[0], rotation[1], rotation[2], rotation[3]);
                    return;
                case SerializedPropertyType.Rect:
                    var rect = Floats(value, 4);
                    property.rectValue = new Rect(rect[0], rect[1], rect[2], rect[3]);
                    return;
                case SerializedPropertyType.Bounds:
                    var center = Floats(value[0], 3);
                    var extents = Floats(value[1], 3);
                    property.boundsValue = new Bounds(new Vector3(center[0], center[1], center[2]), new Vector3(extents[0], extents[1], extents[2]) * 2f);
                    return;
                case SerializedPropertyType.Vector2Int:
                    property.vector2IntValue = new Vector2Int(value[0].Value<int>(), value[1].Value<int>());
                    return;
                case SerializedPropertyType.Vector3Int:
                    property.vector3IntValue = new Vector3Int(value[0].Value<int>(), value[1].Value<int>(), value[2].Value<int>());
                    return;
                case SerializedPropertyType.RectInt:
                    property.rectIntValue = new RectInt(value[0].Value<int>(), value[1].Value<int>(), value[2].Value<int>(), value[3].Value<int>());
                    return;
                case SerializedPropertyType.BoundsInt:
                    var position = value[0];
                    var size = value[1];
                    property.boundsIntValue = new BoundsInt(
                        new Vector3Int(position[0].Value<int>(), position[1].Value<int>(), position[2].Value<int>()),
                        new Vector3Int(size[0].Value<int>(), size[1].Value<int>(), size[2].Value<int>()));
                    return;
                case SerializedPropertyType.Hash128:
                    property.hash128Value = Hash128.Parse(value.Value<string>());
                    return;
                case SerializedPropertyType.AnimationCurve:
                    property.animationCurveValue = ReadCurve((JObject)value);
                    return;
                case SerializedPropertyType.Gradient:
                    property.gradientValue = ReadGradient((JObject)value);
                    return;
                case SerializedPropertyType.ObjectReference:
                    ReadReference(property, value);
                    return;
                case SerializedPropertyType.ManagedReference:
                    ReadManagedReference(property, value);
                    return;
                default:
                    ReadGeneric(property, value);
                    return;
            }
        }

        /// <summary> 名前または数値でEnumを書き込む </summary>
        private void ReadEnum(SerializedProperty property, JToken value)
        {
            if (value.Type == JTokenType.Integer)
            {
                property.intValue = value.Value<int>();
                return;
            }

            var index = Array.IndexOf(property.enumNames, value.Value<string>());
            if (index < 0)
            {
                AddError(property, $"列挙値が見つかりません: {value} (候補: {string.Join(", ", property.enumNames)})");
                return;
            }
            property.enumValueIndex = index;
        }

        /// <summary> オブジェクト参照を解決して書き込む </summary>
        private void ReadReference(SerializedProperty property, JToken value)
        {
            if (!referenceCodec.TryRead(value, property, out var target, out var error))
            {
                AddError(property, error);
                return;
            }

            property.objectReferenceValue = target;
            // 型が合わない参照はUnity側で黙ってnullにされるため、ここで検出する
            if (target != null && property.objectReferenceValue == null)
            {
                AddError(property, $"参照の型が合いません: {target.GetType().Name} -> {property.type}");
            }
        }

        /// <summary> SerializeReferenceを書き込む。型が違えばインスタンスを作り直してから子を書き込む </summary>
        private void ReadManagedReference(SerializedProperty property, JToken value)
        {
            if (value.Type == JTokenType.Null)
            {
                property.managedReferenceValue = null;
                return;
            }

            var values = (JObject)value;
            var typeName = values.Value<string>(SerializedJsonWriter.ManagedTypeKey);
            if (typeName != property.managedReferenceFullTypename)
            {
                var type = ResolveManagedType(typeName);
                if (type == null)
                {
                    AddError(property, $"SerializeReferenceの型が見つかりません: {typeName}");
                    return;
                }
                property.managedReferenceValue = type.GetConstructor(Type.EmptyTypes) != null
                    ? Activator.CreateInstance(type)
                    : FormatterServices.GetUninitializedObject(type);

                // 新しいインスタンスの子プロパティは反映後に取り直さないと辿れない
                var serializedObject = property.serializedObject;
                var propertyPath = property.propertyPath;
                serializedObject.ApplyModifiedPropertiesWithoutUndo();
                serializedObject.Update();
                property = serializedObject.FindProperty(propertyPath);
            }

            ReadChildren(property, values);
        }

        /// <summary> 配列・固定バッファ・独自クラスを書き込む </summary>
        private void ReadGeneric(SerializedProperty property, JToken value)
        {
            if (property.isArray || property.isFixedBuffer)
            {
                var array = (JArray)value;
                if (property.isArray)
                {
                    property.arraySize = array.Count;
                }
                var count = Math.Min(array.Count, property.isArray ? property.arraySize : property.fixedBufferSize);
                for (var index = 0; index < count; index++)
                {
                    var element = property.isArray ? property.GetArrayElementAtIndex(index) : property.GetFixedBufferElementAtIndex(index);
                    Read(element, array[index]);
                }
                return;
            }

            if (!(value is JObject values))
            {
                AddError(property, $"オブジェクト形式で指定してください: {value.ToString(Formatting.None)}");
                return;
            }
            ReadChildren(property, values);
        }

        /// <summary> 子プロパティ名をキーにしたJSONを書き込む </summary>
        private void ReadChildren(SerializedProperty property, JObject values)
        {
            foreach (var pair in values)
            {
                if (pair.Key == SerializedJsonWriter.ManagedTypeKey)
                {
                    continue;
                }

                var child = property.FindPropertyRelative(pair.Key);
                if (child == null)
                {
                    AddError(property, $"子プロパティが見つかりません: {pair.Key}");
                    continue;
                }
                Read(child, pair.Value);
            }
        }

        /// <summary> プロパティのパスを付けてエラーを控える </summary>
        private void AddError(SerializedProperty property, string message)
        {
            Errors.Add($"{property.serializedObject.targetObject.GetType().Name}.{property.propertyPath}: {message}");
        }

        /// <summary> managedReferenceFullTypename（「アセンブリ名 名前空間.型」、入れ子は/区切り）から型を引く </summary>
        private static Type ResolveManagedType(string fullTypename)
        {
            var separatorIndex = fullTypename.IndexOf(' ');
            if (separatorIndex < 0)
            {
                return null;
            }
            var assemblyName = fullTypename.Substring(0, separatorIndex);
            var typeName = fullTypename.Substring(separatorIndex + 1).Replace('/', '+');
            return Type.GetType($"{typeName}, {assemblyName}");
        }

        /// <summary> count個の数値の配列として読む。個数が違えばFormatException </summary>
        private static float[] Floats(JToken value, int count)
        {
            var array = (JArray)value;
            if (array.Count != count)
            {
                throw new FormatException($"{count}個の数値が必要です");
            }
            return array.Select(item => (float)ParseDouble(item)).ToArray();
        }

        /// <summary> Infinity/NaNは文字列で出力されるため、文字列なら解析して数値化する </summary>
        private static double ParseDouble(JToken value)
        {
            return value.Type == JTokenType.String
                ? double.Parse(value.Value<string>(), CultureInfo.InvariantCulture)
                : value.Value<double>();
        }

        /// <summary> SerializedJsonWriterが出力した形式のJSONからAnimationCurveを作る </summary>
        private static AnimationCurve ReadCurve(JObject value)
        {
            var keys = value["keys"].Select(key =>
            {
                var numbers = (JArray)key;
                return new Keyframe(numbers[0].Value<float>(), numbers[1].Value<float>(), numbers[2].Value<float>(), numbers[3].Value<float>(),
                    numbers[4].Value<float>(), numbers[5].Value<float>()) { weightedMode = (WeightedMode)numbers[6].Value<int>() };
            }).ToArray();
            return new AnimationCurve(keys)
            {
                preWrapMode = (WrapMode)Enum.Parse(typeof(WrapMode), value.Value<string>("pre")),
                postWrapMode = (WrapMode)Enum.Parse(typeof(WrapMode), value.Value<string>("post")),
            };
        }

        /// <summary> SerializedJsonWriterが出力した形式のJSONからGradientを作る </summary>
        private static Gradient ReadGradient(JObject value)
        {
            var gradient = new Gradient { mode = (GradientMode)Enum.Parse(typeof(GradientMode), value.Value<string>("mode")) };
            gradient.SetKeys(
                value["colorKeys"].Select(key => new GradientColorKey(new Color(key[1].Value<float>(), key[2].Value<float>(), key[3].Value<float>()), key[0].Value<float>())).ToArray(),
                value["alphaKeys"].Select(key => new GradientAlphaKey(key[1].Value<float>(), key[0].Value<float>())).ToArray());
            return gradient;
        }
    }
}
