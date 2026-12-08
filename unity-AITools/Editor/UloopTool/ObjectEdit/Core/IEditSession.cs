using System;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> シーンとPrefabの違いを吸収して、同じ操作で編集できるようにする </summary>
    public interface IEditSession : IDisposable
    {
        /// <summary> Prefabのルート。シーンではnull </summary>
        GameObject Root { get; }

        /// <summary> 空文字はPrefabならルート、シーンならnull </summary>
        GameObject Find(string objectPath);

        /// <summary> 対象を削除してよいか。Prefabのルートは削除できない </summary>
        bool CanDelete(GameObject target);

        /// <summary> 失敗時はエラー内容、成功時はnull </summary>
        string Commit();
    }

    /// <summary> 編集対象（シーンかPrefab）に応じたIEditSessionを作る </summary>
    public static class EditSessionFactory
    {
        /// <summary> assetPathが空ならロード済みシーンを対象にする。開けなければnullとerrorを返す </summary>
        public static IEditSession Open(string assetPath, bool saveScene, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(assetPath))
            {
                return new SceneEditSession(saveScene);
            }

            if (AssetDatabase.LoadAssetAtPath<GameObject>(assetPath) == null)
            {
                error = $"Prefabが見つかりません: {assetPath}";
                return null;
            }
            return new PrefabEditSession(assetPath);
        }
    }
}
