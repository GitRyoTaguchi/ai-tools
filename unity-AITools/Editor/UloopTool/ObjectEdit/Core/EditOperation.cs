using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> 1件の編集操作。単発指定もバッチ指定もこの形に揃えて実行する </summary>
    public class EditOperation
    {
        /// <summary> 実行する操作 </summary>
        public ObjectEditAction Action { get; set; } = ObjectEditAction.SetProperty;

        /// <summary> 編集対象のPrefabアセットパス。空ならロード済みシーン上のオブジェクトを対象にする </summary>
        public string AssetPath { get; set; } = "";

        /// <summary> 対象オブジェクトの階層パス。Prefabでは空でルートを指す </summary>
        public string ObjectPath { get; set; } = "";

        public string ComponentType { get; set; } = "";

        public string PropertyPath { get; set; } = "";

        /// <summary> 文字列は文字列形式、配列・オブジェクトは構造化された値として扱う </summary>
        public JToken Value { get; set; }

        /// <summary> Reparentの移動先。AssetPathと同じアセット内の階層パス </summary>
        public string ParentPath { get; set; } = "";

        public int SiblingIndex { get; set; } = -1;

        public string ValueText => ToText(Value);

        /// <summary> 数値やboolもSerializedValueConverterの文字列形式として渡せるようにする </summary>
        public static string ToText(JToken value)
        {
            if (value == null)
            {
                return "";
            }
            if (value.Type == JTokenType.Null)
            {
                return "null";
            }
            return value is JValue scalar ? scalar.ToString(CultureInfo.InvariantCulture) : value.ToString(Formatting.None);
        }
    }
}
