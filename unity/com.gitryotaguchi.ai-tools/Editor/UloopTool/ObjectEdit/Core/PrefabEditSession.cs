using UnityEditor;
using UnityEngine;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> Prefabアセットの中身を読み込んで編集し、Commitで保存するセッション </summary>
    public class PrefabEditSession : IEditSession
    {
        private readonly string prefabPath;

        public GameObject Root { get; }

        /// <summary> Prefabの中身を読み込む。Disposeで解放する </summary>
        public PrefabEditSession(string prefabPath)
        {
            this.prefabPath = prefabPath;
            Root = PrefabUtility.LoadPrefabContents(prefabPath);
        }

        /// <summary> Root配下から階層パスで探す </summary>
        public GameObject Find(string objectPath)
        {
            return ObjectPathUtility.FindInPrefab(Root, objectPath);
        }

        /// <summary> ルートを消すとPrefabアセットが空になるため拒否する </summary>
        public bool CanDelete(GameObject target)
        {
            return target != Root;
        }

        /// <summary> 編集した内容をPrefabアセットへ保存する </summary>
        public string Commit()
        {
            PrefabUtility.SaveAsPrefabAsset(Root, prefabPath, out var saved);
            return saved ? null : $"Prefabの保存に失敗しました: {prefabPath}";
        }

        /// <summary> 読み込んだPrefabの中身を解放する </summary>
        public void Dispose()
        {
            PrefabUtility.UnloadPrefabContents(Root);
        }
    }
}
