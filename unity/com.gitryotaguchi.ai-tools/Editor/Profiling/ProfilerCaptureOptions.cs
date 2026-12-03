using System;
using System.Linq;
using UnityEngine;

namespace AITools.Editor.Profiling
{
    /// <summary> プロファイラー録画の設定。EditorPrefsに保存され、次回以降の既定になる </summary>
    [Serializable]
    public class ProfilerCaptureOptions
    {
        public const int MaxBufferFrames = 2000;

        /// <summary> これを下回るFPSのフレームを問題とみなす。ThresholdMsと連動する(変更はSetThresholdFpsを使う) </summary>
        public float ThresholdFps = 30f;

        /// <summary> これを超えるフレーム時間(ms)を問題とみなす。ThresholdFpsと連動する(変更はSetThresholdMsを使う) </summary>
        public float ThresholdMs = 1000f / 30f;

        /// <summary> trueなら、フレーム時間からEditorLoopの時間を引いたRuntime側の時間で検知・集計する </summary>
        public bool ExcludeEditorTime = true;

        /// <summary> Deep Profileを有効にするか。Play開始前に反映しておく必要がある </summary>
        public bool DeepProfile = false;

        /// <summary> Profilerが保持するフレーム数 </summary>
        public int BufferFrames = 600;

        /// <summary> 問題検知より前に残すフレーム数 </summary>
        public int PreFrames = 120;

        /// <summary> 問題が収まってから残すフレーム数 </summary>
        public int PostFrames = 60;

        /// <summary> この数だけ連続で閾値を超えたときだけ検知する </summary>
        public int MinConsecutiveFrames = 1;

        /// <summary> 録画開始直後に無視するフレーム数 </summary>
        public int WarmupFrames = 120;

        /// <summary> 保存後に検知を止めるフレーム数。負ならPostFramesと同じ </summary>
        public int CooldownFrames = -1;

        /// <summary> 計測シナリオ名。セッション名とindexに入る </summary>
        public string Label = "";

        /// <summary> 録画を自動停止するまでの秒数。0なら無制限 </summary>
        public float AutoStopSeconds = 0f;

        /// <summary> 保持するインシデント数。超えたら古いものから削除する </summary>
        public int MaxFiles = 20;

        /// <summary> falseなら.dataを保存せず、サマリJSONだけ出力する </summary>
        public bool SaveDataFile = true;

        /// <summary> 出力先ディレクトリ(プロジェクトルートからの相対パス、または絶対パス) </summary>
        public string OutputDirectory = "ProfilerCaptures";

        /// <summary> 実際に比較に使うフレーム時間の閾値(ms)を返す </summary>
        public float GetThresholdMs()
        {
            return ThresholdMs;
        }

        /// <summary> 閾値をFPSで設定し、msも合わせて更新する。0以下は未設定として両方0にする </summary>
        public void SetThresholdFps(float fps)
        {
            ThresholdFps = fps;
            ThresholdMs = fps > 0f ? 1000f / fps : 0f;
        }

        /// <summary> 閾値をmsで設定し、FPSも合わせて更新する。0以下は未設定として両方0にする </summary>
        public void SetThresholdMs(float milliseconds)
        {
            ThresholdMs = milliseconds;
            ThresholdFps = milliseconds > 0f ? 1000f / milliseconds : 0f;
        }

        /// <summary> 保存済みの値などでFPSとmsが食い違っているときに揃える。msが有効ならmsを、無ければFPSを優先する </summary>
        public void SyncThreshold()
        {
            if (ThresholdMs > 0f)
            {
                SetThresholdMs(ThresholdMs);
            }
            else
            {
                SetThresholdFps(ThresholdFps);
            }
        }

        /// <summary> 実際に使う不感帯のフレーム数を返す </summary>
        public int GetCooldownFrames()
        {
            return CooldownFrames >= 0 ? CooldownFrames : PostFrames;
        }

        /// <summary> 値が不正ならfalseとエラー内容を返す </summary>
        public bool Validate(out string error)
        {
            error = null;
            if (float.IsNaN(ThresholdFps) || float.IsNaN(ThresholdMs) || ThresholdFps <= 0f || ThresholdMs <= 0f)
            {
                error = "ThresholdFps か ThresholdMs に0より大きい値を指定してください";
            }
            else if (float.IsNaN(AutoStopSeconds) || AutoStopSeconds < 0f)
            {
                error = "AutoStopSeconds は0以上にしてください";
            }
            else if (BufferFrames < 10 || BufferFrames > MaxBufferFrames)
            {
                error = $"BufferFrames は10〜{MaxBufferFrames}の範囲にしてください";
            }
            else if (PreFrames < 0 || PostFrames < 0 || MinConsecutiveFrames < 1 || WarmupFrames < 0)
            {
                error = "PreFrames/PostFrames/WarmupFrames は0以上、MinConsecutiveFrames は1以上にしてください";
            }
            else if (PreFrames + PostFrames > BufferFrames)
            {
                error = $"PreFrames + PostFrames({PreFrames + PostFrames}) が BufferFrames({BufferFrames}) を超えています";
            }
            else if (MaxFiles < 1)
            {
                error = "MaxFiles は1以上にしてください";
            }
            else if (!IsSafeOutputDirectory(OutputDirectory))
            {
                error = "OutputDirectory はプロジェクト直下の専用フォルダ(例: ProfilerCaptures)を相対パスで指定してください。絶対パス・「..」・Assets/Packages/ProjectSettings/Library配下は使えません";
            }
            return error == null;
        }

        /// <summary> 削除処理の対象にもなるため、出力先がプロジェクト内の専用フォルダ(相対パス)であることを確認する </summary>
        private static bool IsSafeOutputDirectory(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || System.IO.Path.IsPathRooted(directory))
            {
                return false;
            }

            var segments = directory.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0 || segments.Any(segment => segment == ".." || segment == "."))
            {
                return false;
            }
            return !new[] { "Assets", "Packages", "ProjectSettings", "Library" }.Contains(segments[0], StringComparer.OrdinalIgnoreCase);
        }

        /// <summary> 複製を返す </summary>
        public ProfilerCaptureOptions Clone()
        {
            return (ProfilerCaptureOptions)MemberwiseClone();
        }
    }
}
