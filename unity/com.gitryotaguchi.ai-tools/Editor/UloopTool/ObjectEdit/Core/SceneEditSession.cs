using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> ロード済みシーン上のオブジェクトを編集するセッション </summary>
    public class SceneEditSession : IEditSession
    {
        private readonly bool saveScene;

        // 削除後は対象が破棄されているので、Find時点で所属シーンを控えておく
        private readonly HashSet<Scene> touchedScenes = new HashSet<Scene>();

        public GameObject Root => null;

        /// <summary> saveSceneがtrueなら、Commitでシーンを保存する </summary>
        public SceneEditSession(bool saveScene)
        {
            this.saveScene = saveScene;
        }

        /// <summary> ロード済みの全シーンから探し、見つかったシーンを保存対象として控える </summary>
        public GameObject Find(string objectPath)
        {
            var found = ObjectPathUtility.FindInScene(objectPath);
            if (found != null)
            {
                touchedScenes.Add(found.scene);
            }
            return found;
        }

        /// <summary> シーン上のオブジェクトはルートも含めて削除できる </summary>
        public bool CanDelete(GameObject target)
        {
            return true;
        }

        /// <summary> 触ったシーンをDirtyにし、SaveSceneならシーンも保存する </summary>
        public string Commit()
        {
            foreach (var scene in touchedScenes)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (saveScene && !EditorSceneManager.SaveScene(scene))
                {
                    return $"シーンの保存に失敗しました: {scene.path}";
                }
            }
            return null;
        }

        /// <summary> 解放するものはない </summary>
        public void Dispose()
        {
        }
    }
}
