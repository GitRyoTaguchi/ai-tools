using System;
using System.Reflection;
using UnityEditorInternal;

namespace AITools.Editor.Profiling
{
    /// <summary> 録画前に変更するProfilerの設定。停止時に元へ戻すために保持する </summary>
    public readonly struct ProfilerSettingsSnapshot
    {
        public readonly bool Enabled;
        public readonly int FrameCount;

        /// <summary> 変更前の状態を指定して作る </summary>
        public ProfilerSettingsSnapshot(bool enabled, int frameCount)
        {
            Enabled = enabled;
            FrameCount = frameCount;
        }
    }

    /// <summary> 録画に必要なProfiler設定(有効化・バッファ数)の適用と復元を行う。内部APIはリフレクションで呼ぶ </summary>
    public static class ProfilerSettingsApplier
    {
        /// <summary> ユーザー設定のバッファ数を取得できないときに使うUnityの既定値 </summary>
        public const int DefaultFrameCount = 300;

        private const BindingFlags StaticAny = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly MethodInfo SetMaxFrameHistoryLength =
            typeof(ProfilerDriver).GetMethod("SetMaxFrameHistoryLength", StaticAny);

        private static readonly PropertyInfo UserFrameCount =
            typeof(ProfilerDriver).Assembly.GetType("UnityEditor.Profiling.ProfilerUserSettings")?.GetProperty("frameCount", StaticAny);

        /// <summary> Deep Profileの状態が設定と一致しているか確認する。PlayMode中は切り替えられないため、不一致はエラーにする </summary>
        public static bool ValidateDeepProfile(ProfilerCaptureOptions options, out string error)
        {
            error = null;
            if (ProfilerDriver.deepProfiling == options.DeepProfile)
            {
                return true;
            }

            error = options.DeepProfile
                ? "DeepProfileが有効になっていません。PlayMode外でDeepProfileを有効にしてからPlayしてください"
                : "ProfilerのDeepProfileが有効のままです。PlayMode外でDeepProfileを無効にしてからPlayしてください";
            return false;
        }

        /// <summary> Deep Profileの状態を切り替える。PlayMode外で呼ぶ想定 </summary>
        public static void SetDeepProfile(bool enabled)
        {
            ProfilerDriver.deepProfiling = enabled;
        }

        /// <summary> Profilerを有効にし、バッファ数を設定する。変更前の状態を返す </summary>
        public static bool TryApply(ProfilerCaptureOptions options, out ProfilerSettingsSnapshot snapshot, out string error)
        {
            snapshot = new ProfilerSettingsSnapshot(ProfilerDriver.enabled, GetUserFrameCount());
            error = null;
            if (!TrySetFrameHistory(options.BufferFrames))
            {
                error = "Profilerのバッファ数を変更できませんでした(Unityのバージョン差の可能性)";
                return false;
            }

            ProfilerDriver.ClearAllFrames();
            ProfilerDriver.enabled = true;
            return true;
        }

        /// <summary> 録画前の状態へ戻す </summary>
        public static void Restore(ProfilerSettingsSnapshot snapshot)
        {
            ProfilerDriver.enabled = snapshot.Enabled;
            TrySetFrameHistory(snapshot.FrameCount);
        }

        /// <summary> Profilerのフレームバッファ数を設定する。ユーザー設定(EditorPrefs)は書き換えない </summary>
        private static bool TrySetFrameHistory(int frameCount)
        {
            if (SetMaxFrameHistoryLength != null)
            {
                try
                {
                    SetMaxFrameHistoryLength.Invoke(null, new object[] { frameCount });
                    return true;
                }
                catch (TargetInvocationException)
                {
                    return false;
                }
            }
            if (UserFrameCount != null)
            {
                UserFrameCount.SetValue(null, frameCount);
                return true;
            }
            return false;
        }

        /// <summary> ユーザーがPreferencesで設定しているバッファ数を返す。取得できなければ既定値 </summary>
        private static int GetUserFrameCount()
        {
            return UserFrameCount != null ? Convert.ToInt32(UserFrameCount.GetValue(null)) : DefaultFrameCount;
        }
    }
}
