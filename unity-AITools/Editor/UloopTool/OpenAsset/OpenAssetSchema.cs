using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.OpenAsset
{
    /// <summary> open-assetツールのパラメータ </summary>
    public class OpenAssetSchema : UnityCliLoopToolSchema
    {
        /// <summary> 開くアセットのパス（例: Assets/Prefabs/Hud.prefab） </summary>
        public string AssetPath { get; set; } = "";

        /// <summary> 選択するGameObjectまたはコンポーネントの、アセット内のローカルfileID。19桁になることがあり数値型だと精度が落ちるため文字列で受け取る </summary>
        public string FileId { get; set; } = "";

        /// <summary> FileIdで見つからないときに使う階層パス。Prefabではルートからの相対パス（ルート名付きでもよい）、シーンではルートオブジェクトからの絶対パス </summary>
        public string ObjectPath { get; set; } = "";
    }
}
