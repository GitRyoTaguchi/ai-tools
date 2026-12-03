using System;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> SerializedPropertyと文字列表現の相互変換 </summary>
    public static class SerializedValueConverter
    {
        private const string AssetPrefix = "asset:";
        private const string RefPrefix = "ref:";

        /// <summary> propertyの値を文字列形式にする。TryWriteで書き戻せる形にする </summary>
        public static string Read(SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.LayerMask:
                case SerializedPropertyType.ArraySize:
                    return property.intValue.ToString(CultureInfo.InvariantCulture);
                case SerializedPropertyType.Boolean:
                    return property.boolValue.ToString();
                case SerializedPropertyType.Float:
                    return property.floatValue.ToString(CultureInfo.InvariantCulture);
                case SerializedPropertyType.String:
                    return property.stringValue;
                case SerializedPropertyType.Enum:
                    return property.enumValueIndex >= 0 ? property.enumNames[property.enumValueIndex] : property.intValue.ToString();
                case SerializedPropertyType.Color:
                    return "#" + ColorUtility.ToHtmlStringRGBA(property.colorValue);
                case SerializedPropertyType.Vector2:
                    return Join(property.vector2Value.x, property.vector2Value.y);
                case SerializedPropertyType.Vector3:
                    return Join(property.vector3Value.x, property.vector3Value.y, property.vector3Value.z);
                case SerializedPropertyType.Vector4:
                    return Join(property.vector4Value.x, property.vector4Value.y, property.vector4Value.z, property.vector4Value.w);
                case SerializedPropertyType.Quaternion:
                    var euler = property.quaternionValue.eulerAngles;
                    return Join(euler.x, euler.y, euler.z);
                case SerializedPropertyType.Rect:
                    var rect = property.rectValue;
                    return Join(rect.x, rect.y, rect.width, rect.height);
                case SerializedPropertyType.ObjectReference:
                    return DescribeReference(property.objectReferenceValue);
                default:
                    return $"({property.propertyType})";
            }
        }

        /// <summary> 変換できない値は失敗として理由を返す </summary>
        /// <param name="findObject"> 「ref:」で指定された階層パスを編集対象（シーン/Prefab）内で解決する </param>
        public static bool TryWrite(SerializedProperty property, string value, Func<string, GameObject> findObject, out string error)
        {
            error = null;
            try
            {
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Integer:
                    case SerializedPropertyType.LayerMask:
                    case SerializedPropertyType.ArraySize:
                        property.intValue = int.Parse(value, CultureInfo.InvariantCulture);
                        return true;
                    case SerializedPropertyType.Boolean:
                        property.boolValue = bool.Parse(value);
                        return true;
                    case SerializedPropertyType.Float:
                        property.floatValue = ParseFloat(value);
                        return true;
                    case SerializedPropertyType.String:
                        property.stringValue = value;
                        return true;
                    case SerializedPropertyType.Enum:
                        return TryWriteEnum(property, value, out error);
                    case SerializedPropertyType.Color:
                        return TryWriteColor(property, value, out error);
                    case SerializedPropertyType.Vector2:
                        var vector2 = Split(value, 2);
                        property.vector2Value = new Vector2(vector2[0], vector2[1]);
                        return true;
                    case SerializedPropertyType.Vector3:
                        var vector3 = Split(value, 3);
                        property.vector3Value = new Vector3(vector3[0], vector3[1], vector3[2]);
                        return true;
                    case SerializedPropertyType.Vector4:
                        var vector4 = Split(value, 4);
                        property.vector4Value = new Vector4(vector4[0], vector4[1], vector4[2], vector4[3]);
                        return true;
                    case SerializedPropertyType.Quaternion:
                        var euler = Split(value, 3);
                        property.quaternionValue = Quaternion.Euler(euler[0], euler[1], euler[2]);
                        return true;
                    case SerializedPropertyType.Rect:
                        var rect = Split(value, 4);
                        property.rectValue = new Rect(rect[0], rect[1], rect[2], rect[3]);
                        return true;
                    case SerializedPropertyType.ObjectReference:
                        return TryWriteReference(property, value, findObject, out error);
                    default:
                        error = $"文字列形式では指定できないプロパティ型です: {property.propertyType}（JSONで指定してください）";
                        return false;
                }
            }
            catch (Exception exception) when (exception is FormatException || exception is OverflowException)
            {
                error = $"値を変換できません ({property.propertyType}): {value}";
                return false;
            }
        }

        /// <summary> 名前または数値でEnumを書き込む。数値は並び順のインデックスとして扱う </summary>
        private static bool TryWriteEnum(SerializedProperty property, string value, out string error)
        {
            error = null;
            var index = Array.IndexOf(property.enumNames, value);
            if (index < 0 && !int.TryParse(value, out index))
            {
                error = $"列挙値が見つかりません: {value} (候補: {string.Join(", ", property.enumNames)})";
                return false;
            }
            property.enumValueIndex = index;
            return true;
        }

        /// <summary> 「#RRGGBB[AA]」または「r,g,b[,a]」でColorを書き込む </summary>
        private static bool TryWriteColor(SerializedProperty property, string value, out string error)
        {
            error = null;
            if (value.StartsWith("#"))
            {
                if (!ColorUtility.TryParseHtmlString(value, out var color))
                {
                    error = $"色コードを変換できません: {value}";
                    return false;
                }
                property.colorValue = color;
                return true;
            }

            var channels = value.Split(',');
            if (channels.Length < 3 || channels.Length > 4)
            {
                error = "色は #RRGGBB か r,g,b[,a] で指定してください";
                return false;
            }
            property.colorValue = new Color(
                ParseFloat(channels[0]),
                ParseFloat(channels[1]),
                ParseFloat(channels[2]),
                channels.Length > 3 ? ParseFloat(channels[3]) : 1f);
            return true;
        }

        /// <summary> 「null」「asset:パス」「ref:階層パス」のいずれかでオブジェクト参照を書き込む </summary>
        private static bool TryWriteReference(SerializedProperty property, string value, Func<string, GameObject> findObject, out string error)
        {
            error = null;
            if (value == "null" || value == "")
            {
                property.objectReferenceValue = null;
                return true;
            }

            Object target;
            if (value.StartsWith(AssetPrefix))
            {
                var assetPath = value.Substring(AssetPrefix.Length);
                target = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
                if (target == null)
                {
                    error = $"アセットが見つかりません: {assetPath}";
                    return false;
                }
            }
            else if (value.StartsWith(RefPrefix))
            {
                var objectPath = value.Substring(RefPrefix.Length);
                target = findObject(objectPath);
                if (target == null)
                {
                    error = $"参照先のオブジェクトが見つかりません: {objectPath}";
                    return false;
                }
            }
            else
            {
                error = "参照は asset:<パス> / ref:<階層パス> / null のいずれか、またはJSONで指定してください";
                return false;
            }

            target = ObjectReferenceCodec.ResolveComponentIfNeeded(target, property, out error);
            if (target == null)
            {
                return false;
            }
            property.objectReferenceValue = target;
            return true;
        }

        /// <summary> 参照を「asset:パス」または「ref:名前 (型)」で表す </summary>
        private static string DescribeReference(Object target)
        {
            if (target == null)
            {
                return "null";
            }
            var assetPath = AssetDatabase.GetAssetPath(target);
            return string.IsNullOrEmpty(assetPath) ? $"{RefPrefix}{target.name} ({target.GetType().Name})" : $"{AssetPrefix}{assetPath}";
        }

        /// <summary> 数値をカンマ区切りの文字列にする </summary>
        private static string Join(params float[] values)
        {
            return string.Join(",", Array.ConvertAll(values, value => value.ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary> ロケールに依存せずfloatとして読む </summary>
        private static float ParseFloat(string text)
        {
            return float.Parse(text.Trim(), CultureInfo.InvariantCulture);
        }

        /// <summary> カンマ区切りの数値をcount個に分ける。個数が違えばFormatException </summary>
        private static float[] Split(string value, int count)
        {
            var parts = value.Split(',');
            if (parts.Length != count)
            {
                throw new FormatException($"{count}個のカンマ区切り値が必要です");
            }
            return Array.ConvertAll(parts, ParseFloat);
        }
    }
}
