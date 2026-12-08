using System;
using System.Collections.Generic;
using System.Linq;

namespace AITools.Editor.Profiling
{
    /// <summary> サマリ生成の件数設定 </summary>
    public class SummaryBuildSettings
    {
        /// <summary> 詳細を出すワーストフレームの数 </summary>
        public int WorstFrameCount = 5;

        /// <summary> 1フレームあたりに出すサンプル数 </summary>
        public int TopSampleCount = 15;

        /// <summary> マーカー集計の対象にする閾値超過フレームの上限数(重いフレーム順) </summary>
        public int AggregateFrameLimit = 30;

        /// <summary> マーカー集計で出すマーカー数 </summary>
        public int AggregateMarkerCount = 20;

        /// <summary> 呼び出しパスに含める階層の最大数。深いと末端側を優先して残す </summary>
        public int MaxPathDepth = 8;
    }

    /// <summary> フレーム時間とサンプルからAI向けサマリを組み立てる。Unity APIに依存しない </summary>
    public static class IncidentSummaryBuilder
    {
        private const string GcAllocMarkerName = "GC.Alloc";

        /// <summary> サマリを作る。サンプルは重いフレームの分だけsampleLoaderで遅延取得する </summary>
        public static IncidentSummary Build(
            IReadOnlyList<FrameTime> timeline,
            float thresholdMs,
            Func<int, SampleRecord[]> sampleLoader,
            SummaryBuildSettings settings)
        {
            var summary = new IncidentSummary { thresholdMs = thresholdMs };
            if (timeline.Count == 0)
            {
                return summary;
            }

            summary.firstFrame = timeline[0].Frame;
            summary.lastFrame = timeline[timeline.Count - 1].Frame;
            foreach (var entry in timeline)
            {
                summary.frames.Add(new FrameTimeEntry { frame = entry.Frame, ms = Round(entry.Ms), rawMs = Round(entry.RawMs), gpuMs = Round(entry.GpuMs) });
                summary.counters.gpuMsMax = Math.Max(summary.counters.gpuMsMax, entry.GpuMs);
            }

            var heaviestFirst = timeline.OrderByDescending(entry => entry.Ms).ToList();
            var worstFrames = heaviestFirst.Take(settings.WorstFrameCount).ToList();
            var aggregateFrames = heaviestFirst.Where(entry => entry.Ms > thresholdMs).Take(settings.AggregateFrameLimit).ToList();
            // ワーストフレームは集計対象にも含め、読み込むフレームを最小限にする
            var framesToRead = worstFrames.Concat(aggregateFrames).Select(entry => entry.Frame).Distinct().ToList();

            var analyses = new Dictionary<int, FrameAnalysis>();
            foreach (var frame in framesToRead)
            {
                analyses[frame] = FrameAnalysis.Analyze(sampleLoader(frame));
            }

            foreach (var entry in worstFrames)
            {
                summary.worstFrames.Add(BuildWorstFrame(entry, analyses[entry.Frame], settings));
            }

            var aggregateTargets = aggregateFrames.Count > 0 ? aggregateFrames : worstFrames;
            summary.markerAggregate = BuildAggregate(aggregateTargets, analyses, settings);
            summary.counters.gcAllocTotalBytes = aggregateTargets.Sum(entry => analyses[entry.Frame].GcTotalBytes);
            summary.counters.analyzedFrameCount = aggregateTargets.Count;
            return summary;
        }

        /// <summary> 指定した1フレームの重いサンプル一覧を作る </summary>
        public static WorstFrameEntry BuildFrameDetail(FrameTime entry, SampleRecord[] samples, SummaryBuildSettings settings)
        {
            return BuildWorstFrame(entry, FrameAnalysis.Analyze(samples), settings);
        }

        /// <summary> 1フレーム分の重いサンプル一覧を作る。同じ呼び出しパスは合算する </summary>
        private static WorstFrameEntry BuildWorstFrame(FrameTime entry, FrameAnalysis analysis, SummaryBuildSettings settings)
        {
            var result = new WorstFrameEntry { frame = entry.Frame, ms = Round(entry.Ms) };
            var candidateCount = settings.TopSampleCount * 4;
            var candidates = Enumerable.Range(0, analysis.Samples.Length)
                .Where(index => analysis.SelfMs[index] >= 0.01f)
                .OrderByDescending(index => analysis.SelfMs[index])
                .Take(candidateCount);

            var merged = new Dictionary<string, SampleEntry>();
            foreach (var index in candidates)
            {
                var path = analysis.BuildPath(index, settings.MaxPathDepth);
                if (!merged.TryGetValue(path, out var sample))
                {
                    sample = new SampleEntry { path = path };
                    merged[path] = sample;
                }
                sample.selfMs += analysis.SelfMs[index];
                sample.totalMs += analysis.Samples[index].TotalMs;
                sample.calls++;
                sample.gcAllocBytes += analysis.GcBytes[index];
            }

            foreach (var sample in merged.Values.OrderByDescending(value => value.selfMs).Take(settings.TopSampleCount))
            {
                sample.selfMs = Round(sample.selfMs);
                sample.totalMs = Round(sample.totalMs);
                result.topSamples.Add(sample);
            }
            return result;
        }

        /// <summary> 対象フレームを通して、マーカー名ごとのself時間を集計する </summary>
        private static List<MarkerAggregateEntry> BuildAggregate(
            List<FrameTime> targets,
            Dictionary<int, FrameAnalysis> analyses,
            SummaryBuildSettings settings)
        {
            var aggregate = new Dictionary<string, MarkerAggregateEntry>();
            foreach (var target in targets)
            {
                var selfByName = analyses[target.Frame].SumSelfByName();
                foreach (var pair in selfByName)
                {
                    if (!aggregate.TryGetValue(pair.Key, out var entry))
                    {
                        entry = new MarkerAggregateEntry { name = pair.Key };
                        aggregate[pair.Key] = entry;
                    }
                    entry.totalSelfMs += pair.Value;
                    entry.frameCount++;
                    if (pair.Value > entry.worstSelfMs)
                    {
                        entry.worstSelfMs = pair.Value;
                        entry.worstFrame = target.Frame;
                    }
                }
            }

            var result = aggregate.Values.OrderByDescending(entry => entry.totalSelfMs).Take(settings.AggregateMarkerCount).ToList();
            foreach (var entry in result)
            {
                entry.totalSelfMs = Round(entry.totalSelfMs);
                entry.worstSelfMs = Round(entry.worstSelfMs);
            }
            return result;
        }

        /// <summary> 小数第2位に丸める </summary>
        private static float Round(float value)
        {
            return (float)Math.Round(value, 2);
        }

        /// <summary> 1フレームのサンプル列から、self時間・親・GC量を求めた結果 </summary>
        private class FrameAnalysis
        {
            public SampleRecord[] Samples;
            public float[] SelfMs;
            public long[] GcBytes;
            public int[] Parents;
            public long GcTotalBytes;

            /// <summary> サンプルを深さの順に走査し、親子関係とself時間を求める </summary>
            public static FrameAnalysis Analyze(SampleRecord[] samples)
            {
                var analysis = new FrameAnalysis
                {
                    Samples = samples,
                    SelfMs = new float[samples.Length],
                    GcBytes = new long[samples.Length],
                    Parents = new int[samples.Length],
                };
                var stack = new List<int>();
                for (var index = 0; index < samples.Length; index++)
                {
                    while (stack.Count > 0 && samples[stack[stack.Count - 1]].Depth >= samples[index].Depth)
                    {
                        stack.RemoveAt(stack.Count - 1);
                    }

                    var parent = stack.Count > 0 ? stack[stack.Count - 1] : -1;
                    analysis.Parents[index] = parent;
                    analysis.SelfMs[index] += samples[index].TotalMs;
                    if (parent >= 0)
                    {
                        analysis.SelfMs[parent] -= samples[index].TotalMs;
                    }
                    if (samples[index].Name == GcAllocMarkerName)
                    {
                        analysis.GcTotalBytes += samples[index].GcBytes;
                        if (parent >= 0)
                        {
                            analysis.GcBytes[parent] += samples[index].GcBytes;
                        }
                    }
                    stack.Add(index);
                }
                return analysis;
            }

            /// <summary> ルートから対象サンプルまでの名前を「 > 」で連結する。深すぎる場合は末端側を残す </summary>
            public string BuildPath(int index, int maxDepth)
            {
                var names = new List<string>();
                for (var current = index; current >= 0; current = Parents[current])
                {
                    names.Add(Samples[current].Name);
                }
                names.Reverse();
                if (names.Count <= maxDepth)
                {
                    return string.Join(" > ", names);
                }
                return "... > " + string.Join(" > ", names.Skip(names.Count - maxDepth));
            }

            /// <summary> マーカー名ごとにself時間を合算する </summary>
            public Dictionary<string, float> SumSelfByName()
            {
                var result = new Dictionary<string, float>();
                for (var index = 0; index < Samples.Length; index++)
                {
                    if (SelfMs[index] <= 0f)
                    {
                        continue;
                    }
                    result.TryGetValue(Samples[index].Name, out var current);
                    result[Samples[index].Name] = current + SelfMs[index];
                }
                return result;
            }
        }
    }
}
