namespace AITools.Editor.Profiling
{
    /// <summary> 検知が完了し、保存すべきインシデントの範囲 </summary>
    public readonly struct DetectedIncident
    {
        /// <summary> 最初に閾値を超えたフレーム </summary>
        public readonly int FirstOverFrame;

        /// <summary> 最後に閾値を超えたフレーム </summary>
        public readonly int LastOverFrame;

        /// <summary> 最もフレーム時間が長かったフレーム </summary>
        public readonly int WorstFrame;

        /// <summary> 最長のフレーム時間(ms) </summary>
        public readonly float WorstMs;

        /// <summary> 検知完了を判定したフレーム(保存を行う時点) </summary>
        public readonly int SaveFrame;

        /// <summary> インシデントの範囲を指定して作る </summary>
        public DetectedIncident(int firstOverFrame, int lastOverFrame, int worstFrame, float worstMs, int saveFrame)
        {
            FirstOverFrame = firstOverFrame;
            LastOverFrame = lastOverFrame;
            WorstFrame = worstFrame;
            WorstMs = worstMs;
            SaveFrame = saveFrame;
        }
    }

    /// <summary> フレーム時間を順に受け取り、閾値超過の区間をインシデントとしてまとめる。Unity APIに依存しない </summary>
    public class IncidentDetector
    {
        private readonly float thresholdMs;
        private readonly int preFrames;
        private readonly int postFrames;
        private readonly int bufferFrames;
        private readonly int minConsecutiveFrames;
        private readonly int warmupFrames;
        private readonly int cooldownFrames;

        private int fedFrameCount;
        private int cooldownUntilFrame = int.MinValue;
        private int consecutiveOverCount;
        private bool active;
        private int firstOverFrame;
        private int lastOverFrame;
        private int worstFrame;
        private float worstMs;

        /// <summary> 録画設定から検知器を作る </summary>
        public IncidentDetector(ProfilerCaptureOptions options)
        {
            thresholdMs = options.GetThresholdMs();
            preFrames = options.PreFrames;
            postFrames = options.PostFrames;
            bufferFrames = options.BufferFrames;
            minConsecutiveFrames = options.MinConsecutiveFrames;
            warmupFrames = options.WarmupFrames;
            cooldownFrames = options.GetCooldownFrames();
        }

        /// <summary> フレームを1つ渡す。保存すべきインシデントが確定したときだけtrueを返す </summary>
        public bool Feed(int frame, float frameMs, out DetectedIncident incident)
        {
            incident = default;
            fedFrameCount++;
            if (fedFrameCount <= warmupFrames || frame <= cooldownUntilFrame)
            {
                return false;
            }

            var isOver = frameMs > thresholdMs;
            if (!active)
            {
                BeginIfThresholdExceeded(frame, frameMs, isOver);
                return false;
            }

            if (isOver)
            {
                lastOverFrame = frame;
                if (frameMs > worstMs)
                {
                    worstFrame = frame;
                    worstMs = frameMs;
                }
            }

            // バッファから押し出される前に、前方のフレームを残したまま強制的に確定する
            var bufferNearlyFull = frame - firstOverFrame + preFrames >= bufferFrames - 1;
            if (frame - lastOverFrame < postFrames && !bufferNearlyFull)
            {
                return false;
            }

            incident = new DetectedIncident(firstOverFrame, lastOverFrame, worstFrame, worstMs, frame);
            active = false;
            consecutiveOverCount = 0;
            cooldownUntilFrame = frame + cooldownFrames;
            return true;
        }

        /// <summary> 連続超過が規定数に達したらインシデントを開始する </summary>
        private void BeginIfThresholdExceeded(int frame, float frameMs, bool isOver)
        {
            if (!isOver)
            {
                consecutiveOverCount = 0;
                return;
            }

            consecutiveOverCount++;
            if (consecutiveOverCount < minConsecutiveFrames)
            {
                return;
            }

            active = true;
            firstOverFrame = frame - (consecutiveOverCount - 1);
            lastOverFrame = frame;
            worstFrame = frame;
            worstMs = frameMs;
        }
    }
}
