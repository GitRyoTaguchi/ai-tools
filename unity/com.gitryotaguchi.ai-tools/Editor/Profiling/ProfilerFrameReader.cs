using System;
using System.Collections.Generic;
using UnityEditor.Profiling;
using UnityEditorInternal;

namespace AITools.Editor.Profiling
{
    /// <summary> ProfilerDriverのバッファからフレーム時間とサンプルを読み取る </summary>
    public static class ProfilerFrameReader
    {
        private const int MainThreadIndex = 0;
        private const string GcAllocMarkerName = "GC.Alloc";
        private const string EditorLoopMarkerName = "EditorLoop";

        /// <summary>
        /// 1フレームのフレーム時間(ms)を返す。フレームが無効ならfalse。
        /// excludeEditorTimeなら、全体の時間がthresholdMsを超えたフレームだけEditorLoopの時間を引く(全サンプルの走査が重いため。超えないフレームは補正しても超えない)
        /// </summary>
        public static bool TryReadFrameTime(int frame, bool excludeEditorTime, float thresholdMs, out FrameTime frameTime)
        {
            frameTime = default;
            using var view = ProfilerDriver.GetRawFrameDataView(frame, MainThreadIndex);
            if (view == null || !view.valid)
            {
                return false;
            }

            var rawMs = view.frameTimeMs;
            var ms = excludeEditorTime && rawMs > thresholdMs ? Math.Max(0f, rawMs - ReadEditorLoopMs(view)) : rawMs;
            frameTime = new FrameTime(frame, ms, view.frameGpuTimeMs > 0f ? view.frameGpuTimeMs : -1f, rawMs);
            return true;
        }

        /// <summary> 指定範囲のフレーム時間を時系列で返す。無効なフレームは飛ばす </summary>
        public static List<FrameTime> ReadTimeline(int firstFrame, int lastFrame, bool excludeEditorTime, float thresholdMs)
        {
            var timeline = new List<FrameTime>();
            for (var frame = firstFrame; frame <= lastFrame; frame++)
            {
                if (TryReadFrameTime(frame, excludeEditorTime, thresholdMs, out var frameTime))
                {
                    timeline.Add(frameTime);
                }
            }
            return timeline;
        }

        /// <summary> 1フレーム分の全サンプルを読み取る。無効なフレームなら空配列 </summary>
        public static SampleRecord[] ReadSamples(int frame)
        {
            using var view = ProfilerDriver.GetRawFrameDataView(frame, MainThreadIndex);
            if (view == null || !view.valid)
            {
                return Array.Empty<SampleRecord>();
            }

            var samples = new SampleRecord[view.sampleCount];
            // サンプルは深さ優先順に並び、直接の子の数だけが分かるので、祖先ごとの「残り子数」のスタックから深さを求める
            var remainingChildren = new List<int>();
            for (var index = 0; index < samples.Length; index++)
            {
                while (remainingChildren.Count > 0 && remainingChildren[remainingChildren.Count - 1] == 0)
                {
                    remainingChildren.RemoveAt(remainingChildren.Count - 1);
                }

                var name = view.GetSampleName(index);
                samples[index] = new SampleRecord
                {
                    Name = name,
                    Depth = remainingChildren.Count,
                    TotalMs = view.GetSampleTimeMs(index),
                    GcBytes = name == GcAllocMarkerName ? ReadAllocatedBytes(view, index) : 0L,
                };
                if (remainingChildren.Count > 0)
                {
                    remainingChildren[remainingChildren.Count - 1]--;
                }
                var childCount = view.GetSampleChildrenCount(index);
                if (childCount > 0)
                {
                    remainingChildren.Add(childCount);
                }
            }
            return samples;
        }

        /// <summary> メインスレッドのEditorLoopサンプルの時間(ms)を返す。無ければ0 </summary>
        private static float ReadEditorLoopMs(RawFrameDataView view)
        {
            var editorLoopId = view.GetMarkerId(EditorLoopMarkerName);
            if (editorLoopId == FrameDataView.invalidMarkerId)
            {
                return 0f;
            }

            // 先頭(0)はスレッドのルートなので1から探す
            for (var index = 1; index < view.sampleCount; index++)
            {
                if (view.GetSampleMarkerId(index) == editorLoopId)
                {
                    return view.GetSampleTimeMs(index);
                }
            }
            return 0f;
        }

        /// <summary> GC.Allocサンプルのメタデータから確保サイズを読む。読めなければ0 </summary>
        private static long ReadAllocatedBytes(RawFrameDataView view, int sampleIndex)
        {
            if (view.GetSampleMetadataCount(sampleIndex) == 0)
            {
                return 0L;
            }

            // メタデータの型は固定でないため、読めない場合は0として扱う
            try
            {
                return view.GetSampleMetadataAsLong(sampleIndex, 0);
            }
            catch (InvalidOperationException)
            {
                return 0L;
            }
        }
    }
}
