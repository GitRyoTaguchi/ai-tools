using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> edit-objectツールの操作種別 </summary>
    public enum ObjectEditAction
    {
        SetProperty = 0,
        AddComponent = 1,
        RemoveComponent = 2,
        SetActive = 3,
        Rename = 4,
        AddChild = 5,
        DeleteObject = 6,
        Reparent = 7,
        Duplicate = 8,
        RevertOverride = 9,
    }

    /// <summary> edit-objectツールのパラメータ。Operations / OperationsFile を指定しない場合は、Action〜SiblingIndex の1件を実行する </summary>
    public class ObjectEditSchema : UnityCliLoopToolSchema
    {
        /// <summary> 実行する操作 </summary>
        public ObjectEditAction Action { get; set; } = ObjectEditAction.SetProperty;

        /// <summary> 編集対象のPrefabアセットパス。空ならロード済みシーン上のオブジェクトを対象にする </summary>
        public string AssetPath { get; set; } = "";

        /// <summary> 対象オブジェクトの階層パス（例: Canvas/Panel/Button、同名の2つ目以降は Item[1]）。Prefabでは空でルートを指す </summary>
        public string ObjectPath { get; set; } = "";

        /// <summary> 対象コンポーネント（例: Image、同じ型の2つ目以降は Image#1） </summary>
        public string ComponentType { get; set; } = "";

        /// <summary> SerializedPropertyのパス（例: m_LocalPosition, m_Items.Array.data[0].m_Name） </summary>
        public string PropertyPath { get; set; } = "";

        /// <summary> 設定値。文字列形式（1,2,3 / #RRGGBB / asset:… / ref:… / null）またはJSON（{…} / […]） </summary>
        public string Value { get; set; } = "";

        /// <summary> Reparentの移動先の親パス（AssetPathと同じアセット内）。シーンで空ならルートへ移動 </summary>
        public string ParentPath { get; set; } = "";

        /// <summary> Reparent後の兄弟インデックス。負なら末尾 </summary>
        public int SiblingIndex { get; set; } = -1;

        /// <summary> 複数の操作をまとめて実行するときの操作配列（JSON）。1件でも失敗したら何も保存しない </summary>
        public string Operations { get; set; } = "";

        /// <summary> Operationsと同じJSONを書いたファイル（プロジェクトルートからの相対パス） </summary>
        public string OperationsFile { get; set; } = "";

        /// <summary> シーン対象の編集後にシーンを保存するか（Prefabは常に保存する） </summary>
        public bool SaveScene { get; set; } = false;
    }
}
