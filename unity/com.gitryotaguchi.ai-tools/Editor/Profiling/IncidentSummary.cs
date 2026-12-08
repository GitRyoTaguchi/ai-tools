using System;
using System.Collections.Generic;

namespace AITools.Editor.Profiling
{
    /// <summary> インシデント1件分のAI向けサマリ。JsonUtilityでJSONにする </summary>
    [Serializable]
    public class IncidentSummary
    {
        public int incidentId;
        public string label;
        public int triggerFrame;
        public int firstFrame;
        public int lastFrame;

        /// <summary> .dataを読み込んだとき先頭(番号0)になる、録画時のフレーム番号。読み込み後の番号 = 録画時の番号 - この値 </summary>
        public int dataFirstFrame;
        public float thresholdMs;
        public bool deepProfile;

        /// <summary> trueなら ms はEditorLoopを除いたRuntime側の時間。閾値を超えたフレームだけ補正し、それ以外は全体の時間のまま </summary>
        public bool excludeEditorTime;
        public List<string> warnings = new List<string>();
        public List<FrameTimeEntry> frames = new List<FrameTimeEntry>();
        public List<WorstFrameEntry> worstFrames = new List<WorstFrameEntry>();
        public List<MarkerAggregateEntry> markerAggregate = new List<MarkerAggregateEntry>();
        public SummaryCounters counters = new SummaryCounters();
    }

    /// <summary> 1フレームの時間 </summary>
    [Serializable]
    public class FrameTimeEntry
    {
        public int frame;

        /// <summary> 検知・集計に使った時間(ms)。EditorLoopを除く設定なら除いた後の値 </summary>
        public float ms;

        /// <summary> Editorを含むフレーム全体の時間(ms) </summary>
        public float rawMs;

        /// <summary> GPU時間(ms)。取得できなければ負 </summary>
        public float gpuMs;
    }

    /// <summary> フレーム時間が長かったフレームと、その中で重かったサンプル </summary>
    [Serializable]
    public class WorstFrameEntry
    {
        public int frame;
        public float ms;
        public List<SampleEntry> topSamples = new List<SampleEntry>();
    }

    /// <summary> 呼び出し階層つきの重いサンプル。self時間は子を除いた時間 </summary>
    [Serializable]
    public class SampleEntry
    {
        public string path;
        public float selfMs;
        public float totalMs;
        public int calls;
        public long gcAllocBytes;
    }

    /// <summary> 分析対象の複数フレームを通したマーカー単位の集計 </summary>
    [Serializable]
    public class MarkerAggregateEntry
    {
        public string name;
        public float totalSelfMs;
        public float worstSelfMs;
        public int worstFrame;
        public int frameCount;
    }

    /// <summary> インシデント全体の集計値 </summary>
    [Serializable]
    public class SummaryCounters
    {
        public long gcAllocTotalBytes;

        /// <summary> GPU時間の最大値(ms)。取得できなければ負 </summary>
        public float gpuMsMax = -1f;
        public int analyzedFrameCount;
    }

    /// <summary> フレーム内の1サンプル。Profilerから読み取った生の値 </summary>
    public struct SampleRecord
    {
        public string Name;
        public int Depth;
        public float TotalMs;
        public long GcBytes;
    }

    /// <summary> 時系列に並べるためのフレーム時間 </summary>
    public readonly struct FrameTime
    {
        public readonly int Frame;

        /// <summary> 検知・集計に使う時間(ms)。EditorLoopを除く設定なら除いた後の値 </summary>
        public readonly float Ms;

        /// <summary> Editorを含むフレーム全体の時間(ms) </summary>
        public readonly float RawMs;
        public readonly float GpuMs;

        /// <summary> フレーム番号と時間を指定して作る。rawMsを省略するとmsと同じ値になる </summary>
        public FrameTime(int frame, float ms, float gpuMs, float rawMs = -1f)
        {
            Frame = frame;
            Ms = ms;
            RawMs = rawMs < 0f ? ms : rawMs;
            GpuMs = gpuMs;
        }
    }
}
