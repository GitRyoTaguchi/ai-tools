using UnityEditor;
using UnityEngine;

namespace AITools.Editor.Profiling
{
    /// <summary> ProfilerCaptureOptionsをプロジェクト単位でEditorPrefsに保存・復元する </summary>
    public static class ProfilerCaptureOptionsStore
    {
        /// <summary> 保存済みの設定を返す。無ければ既定値 </summary>
        public static ProfilerCaptureOptions Load()
        {
            var options = new ProfilerCaptureOptions();
            var json = EditorPrefs.GetString(GetKey(), "");
            if (!string.IsNullOrEmpty(json))
            {
                JsonUtility.FromJsonOverwrite(json, options);
                options.SyncThreshold();
            }
            return options;
        }

        /// <summary> 設定を保存する </summary>
        public static void Save(ProfilerCaptureOptions options)
        {
            EditorPrefs.SetString(GetKey(), JsonUtility.ToJson(options));
        }

        /// <summary> 保存済みの設定を消して既定値に戻す </summary>
        public static ProfilerCaptureOptions Reset()
        {
            EditorPrefs.DeleteKey(GetKey());
            return new ProfilerCaptureOptions();
        }

        /// <summary> 別プロジェクトの設定と混ざらないよう、プロジェクトパスを含めたキーにする </summary>
        private static string GetKey()
        {
            return $"AITools.Profiling.Options.{Application.dataPath}";
        }
    }
}
