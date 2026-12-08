using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AITools.Editor.ObjectEdit
{
    /// <summary>
    /// 型ごとに「追加した直後の値」をキャッシュし、それと同じ値を出力から省けるようにする
    /// import側も同じObjectOperations.AddComponentで追加してから上書きするため、省いても同じ値に戻る
    /// </summary>
    public class DefaultComponentValues : IDisposable
    {
        private readonly Dictionary<Type, JObject> cache = new Dictionary<Type, JObject>();
        private Scene previewScene;

        /// <summary> 型のコンポーネントを追加した直後の値を返す。取得できなければnull </summary>
        public JObject Get(Type type)
        {
            if (cache.TryGetValue(type, out var values))
            {
                return values;
            }

            if (!previewScene.IsValid())
            {
                previewScene = EditorSceneManager.NewPreviewScene();
            }

            // 非アクティブにしておくことで、ExecuteAlwaysなスクリプトのAwake/OnEnableで値が変わらないようにする
            var holder = new GameObject("DefaultValues");
            holder.SetActive(false);
            SceneManager.MoveGameObjectToScene(holder, previewScene);

            var component = holder.GetComponent(type);
            try
            {
                if (component == null)
                {
                    component = ObjectOperations.AddComponent(holder, type);
                }
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                Debug.LogWarning($"[DefaultComponentValues] {type.Name} の初期値を取得できません: {exception.Message}");
            }

            values = component != null
                ? new SerializedJsonWriter(new ObjectReferenceCodec(holder.transform)).WriteObject(new SerializedObject(component))
                : null;
            Object.DestroyImmediate(holder);
            cache[type] = values;
            return values;
        }

        /// <summary> 初期値と同じトップレベルのプロパティを取り除く </summary>
        public void RemoveDefaults(Type type, JObject props)
        {
            var defaults = Get(type);
            if (defaults == null)
            {
                return;
            }

            var unchangedKeys = new List<string>();
            foreach (var pair in props)
            {
                if (JToken.DeepEquals(pair.Value, defaults[pair.Key]))
                {
                    unchangedKeys.Add(pair.Key);
                }
            }
            foreach (var key in unchangedKeys)
            {
                props.Remove(key);
            }
        }

        /// <summary> 作業用のプレビューシーンを閉じる </summary>
        public void Dispose()
        {
            if (previewScene.IsValid())
            {
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }
    }
}
