using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace AITools.Editor.Profiling
{
    /// <summary> 録画状態の読み取り用スナップショット </summary>
    public readonly struct ProfilerCaptureStatus
    {
        public readonly bool IsRecording;
        public readonly string SessionId;
        public readonly double ElapsedSeconds;
        public readonly int IncidentCount;
        public readonly int LastIncidentId;
        public readonly ProfilerCaptureOptions Options;

        /// <summary> PlayMode外で開始が押され、Play開始と同時に録画を始める待機中か </summary>
        public readonly bool IsArmed;

        /// <summary> 状態を指定して作る </summary>
        public ProfilerCaptureStatus(bool isRecording, string sessionId, double elapsedSeconds, int incidentCount, int lastIncidentId, ProfilerCaptureOptions options, bool isArmed)
        {
            IsArmed = isArmed;
            IsRecording = isRecording;
            SessionId = sessionId;
            ElapsedSeconds = elapsedSeconds;
            IncidentCount = incidentCount;
            LastIncidentId = lastIncidentId;
            Options = options;
        }
    }

    /// <summary> PlayMode中のフレームを監視し、閾値を下回るFPSの区間を検知して区切りファイルとして保存する録画セッション </summary>
    [InitializeOnLoad]
    public static class ProfilerCaptureSession
    {
        private const string ActiveKey = "AITools.Profiling.Session.Active";
        private const string PreviousEnabledKey = "AITools.Profiling.Session.PreviousEnabled";
        private const string PreviousFrameCountKey = "AITools.Profiling.Session.PreviousFrameCount";

        // ドメインリロードを跨いで待機状態を保つためSessionStateに持つ
        private const string ArmedKey = "AITools.Profiling.Session.Armed";

        // 1回のupdateで処理するフレーム数の上限。大量に溜まってもエディタを固めないため
        private const int MaxFramesPerUpdate = 300;

        /// <summary> 録画停止時に.dataを保存する予定のインシデント </summary>
        private class PendingDataSave
        {
            public IncidentEntry Entry;
            public IncidentSummary Summary;
            public string SummaryPath;
            public string DataPath;
        }

        private static readonly List<PendingDataSave> pendingDataSaves = new List<PendingDataSave>();

        private static bool isRecording;
        private static ProfilerCaptureOptions options;
        private static IncidentDetector detector;
        private static ProfilerCaptureStore store;
        private static SessionEntry session;
        private static ProfilerSettingsSnapshot previousSettings;
        private static int nextFrame;
        private static double startedAt;
        private static int incidentCount;
        private static int lastIncidentId;

        /// <summary> 録画中のセッションID。録画中でなければnull </summary>
        public static string ActiveSessionId => isRecording ? session.id : null;

        /// <summary> PlayMode外で開始が押され、Play開始と同時に録画を始める待機中か </summary>
        public static bool IsArmed => SessionState.GetBool(ArmedKey, false);

        /// <summary> 録画の状態やインシデント一覧が変わったときに呼ばれる </summary>
        public static event Action Changed;

        /// <summary> ドメインリロードで録画が途切れた場合に、変更したProfiler設定を元へ戻す </summary>
        static ProfilerCaptureSession()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            if (!SessionState.GetBool(ActiveKey, false))
            {
                return;
            }

            SessionState.SetBool(ActiveKey, false);
            ProfilerSettingsApplier.Restore(new ProfilerSettingsSnapshot(
                SessionState.GetBool(PreviousEnabledKey, false),
                SessionState.GetInt(PreviousFrameCountKey, ProfilerSettingsApplier.DefaultFrameCount)));
            Debug.LogWarning("[ProfilerCapture] スクリプトの再読み込みにより録画が終了しました");
        }

        /// <summary> 現在の録画状態を返す </summary>
        public static ProfilerCaptureStatus GetStatus()
        {
            var elapsed = isRecording ? EditorApplication.timeSinceStartup - startedAt : 0d;
            return new ProfilerCaptureStatus(isRecording, session?.id, elapsed, incidentCount, lastIncidentId, options, IsArmed);
        }

        /// <summary>
        /// PlayMode外で録画を待機状態にする。Playに入った瞬間に、保存済みの設定で録画を開始する。
        /// 設定は保存し、DeepProfileもここで反映する。待機できなければfalseとエラー内容を返す
        /// </summary>
        public static bool TryArm(ProfilerCaptureOptions armOptions, out string error)
        {
            error = null;
            if (isRecording || EditorApplication.isPlaying)
            {
                error = "PlayMode中は待機できません。そのまま録画を開始してください";
                return false;
            }
            if (!armOptions.Validate(out error))
            {
                return false;
            }

            ProfilerCaptureOptionsStore.Save(armOptions);
            ProfilerSettingsApplier.SetDeepProfile(armOptions.DeepProfile);
            SessionState.SetBool(ArmedKey, true);
            Debug.Log("[ProfilerCapture] Playを開始すると同時に録画を始めます");
            Changed?.Invoke();
            return true;
        }

        /// <summary> 待機状態を解除する。待機中でなければ何もしない </summary>
        public static void Disarm()
        {
            if (!IsArmed)
            {
                return;
            }

            SessionState.SetBool(ArmedKey, false);
            Changed?.Invoke();
        }

        /// <summary> 録画を開始する。PlayMode中のみ可能で、開始できなければfalseとエラー内容を返す </summary>
        public static bool TryStart(ProfilerCaptureOptions startOptions, out string error)
        {
            error = null;
            if (isRecording)
            {
                error = "すでに録画中です";
                return false;
            }
            if (!EditorApplication.isPlaying)
            {
                error = "PlayMode中のみ録画を開始できます。PlayMode外では待機(TryArm)を使ってください";
                return false;
            }
            if (!startOptions.Validate(out error) || !ProfilerSettingsApplier.ValidateDeepProfile(startOptions, out error))
            {
                return false;
            }
            // index.jsonの読み込みなど失敗しうる準備を先に行い、Profiler設定の変更は最後にする
            ProfilerCaptureStore newStore;
            try
            {
                newStore = CreateStore(startOptions);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = $"出力先を読み込めません: {exception.Message}";
                return false;
            }
            if (!ProfilerSettingsApplier.TryApply(startOptions, out var snapshot, out error))
            {
                return false;
            }

            SessionEntry newSession;
            try
            {
                newSession = newStore.CreateSession(startOptions, DateTime.Now);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                ProfilerSettingsApplier.Restore(snapshot);
                error = $"出力先を作成できません: {exception.Message}";
                return false;
            }

            options = startOptions.Clone();
            previousSettings = snapshot;
            detector = new IncidentDetector(options);
            store = newStore;
            session = newSession;
            nextFrame = 0;
            startedAt = EditorApplication.timeSinceStartup;
            incidentCount = 0;
            lastIncidentId = 0;
            pendingDataSaves.Clear();
            isRecording = true;

            SessionState.SetBool(ActiveKey, true);
            SessionState.SetBool(PreviousEnabledKey, snapshot.Enabled);
            SessionState.SetInt(PreviousFrameCountKey, snapshot.FrameCount);
            EditorApplication.update += OnUpdate;
            Debug.Log($"[ProfilerCapture] 録画を開始しました: {session.id} (閾値 {options.GetThresholdMs():F1}ms)");
            Changed?.Invoke();
            return true;
        }

        /// <summary> 録画を停止し、Profiler設定を元へ戻す。録画中でなければ何もしない </summary>
        public static void Stop(string reason = "停止しました")
        {
            if (!isRecording)
            {
                return;
            }

            isRecording = false;
            EditorApplication.update -= OnUpdate;
            // Restoreでバッファが消えるため、先に.dataを保存する
            SavePendingDataFiles();
            ProfilerSettingsApplier.Restore(previousSettings);
            SessionState.SetBool(ActiveKey, false);
            Debug.Log($"[ProfilerCapture] 録画を終了しました({reason}): 検知 {incidentCount} 件");
            Changed?.Invoke();
        }

        /// <summary> 一覧・削除用のストアを返す。録画中は録画と同じインスタンスを返し、index.jsonの更新が食い違わないようにする </summary>
        public static ProfilerCaptureStore GetStore(ProfilerCaptureOptions fallbackOptions)
        {
            return isRecording ? store : CreateStore(fallbackOptions);
        }

        /// <summary> 指定した出力先のストアを新しく開く(プロジェクトルートはAssetsの親) </summary>
        private static ProfilerCaptureStore CreateStore(ProfilerCaptureOptions storeOptions)
        {
            return new ProfilerCaptureStore(Path.GetDirectoryName(Application.dataPath), storeOptions.OutputDirectory);
        }

        /// <summary> PlayModeを抜けるときに録画を止め、Playに入った瞬間に待機中なら録画を始める </summary>
        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode)
            {
                Stop("PlayModeが終了したため");
                return;
            }
            if (change != PlayModeStateChange.EnteredPlayMode || !IsArmed)
            {
                return;
            }

            // ドメインリロードで設定が消えるため、待機時に保存した設定を読み直す
            SessionState.SetBool(ArmedKey, false);
            if (!TryStart(ProfilerCaptureOptionsStore.Load(), out var error))
            {
                Debug.LogError($"[ProfilerCapture] Play開始時の録画開始に失敗しました: {error}");
                Changed?.Invoke();
            }
        }

        /// <summary> 新しく記録されたフレームを検知器へ流し、確定したインシデントを保存する </summary>
        private static void OnUpdate()
        {
            if (options.AutoStopSeconds > 0f && EditorApplication.timeSinceStartup - startedAt >= options.AutoStopSeconds)
            {
                Stop("AutoStopSecondsに達したため");
                return;
            }

            var lastFrame = ProfilerDriver.lastFrameIndex;
            if (lastFrame < 0)
            {
                return;
            }

            // バッファがクリアされて番号が巻き戻った場合は先頭から読み直す
            var firstFrame = ProfilerDriver.firstFrameIndex;
            if (lastFrame < nextFrame - 1)
            {
                nextFrame = firstFrame;
                detector = new IncidentDetector(options);
            }
            nextFrame = Math.Max(nextFrame, firstFrame);

            var thresholdMs = options.GetThresholdMs();
            var processed = 0;
            while (nextFrame <= lastFrame && processed < MaxFramesPerUpdate)
            {
                var frame = nextFrame;
                nextFrame++;
                processed++;
                if (!ProfilerFrameReader.TryReadFrameTime(frame, options.ExcludeEditorTime, thresholdMs, out var frameTime))
                {
                    continue;
                }
                if (detector.Feed(frame, frameTime.Ms, out var incident) && !TrySaveIncident(incident))
                {
                    return;
                }
            }
        }

        /// <summary> インシデントを保存する。ファイル出力に失敗したら録画を止めてfalseを返す(毎フレームのエラー連発を防ぐ) </summary>
        private static bool TrySaveIncident(DetectedIncident incident)
        {
            try
            {
                SaveIncident(incident);
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogError($"[ProfilerCapture] インシデントの保存に失敗しました: {exception.Message}");
                Stop("保存に失敗したため");
                return false;
            }
        }

        /// <summary> 確定したインシデントのサマリJSONと(設定により).dataを保存し、indexに登録する </summary>
        private static void SaveIncident(DetectedIncident incident)
        {
            var bufferFirst = ProfilerDriver.firstFrameIndex;
            var bufferLast = ProfilerDriver.lastFrameIndex;
            var from = Math.Max(bufferFirst, incident.FirstOverFrame - options.PreFrames);
            var to = Math.Min(bufferLast, incident.LastOverFrame + options.PostFrames);

            var timeline = ProfilerFrameReader.ReadTimeline(from, to, options.ExcludeEditorTime, options.GetThresholdMs());
            var summary = IncidentSummaryBuilder.Build(timeline, options.GetThresholdMs(), ProfilerFrameReader.ReadSamples, new SummaryBuildSettings());
            if (incident.FirstOverFrame - options.PreFrames < bufferFirst)
            {
                summary.warnings.Add($"検知前のフレームがバッファに{incident.FirstOverFrame - bufferFirst}件しか残っていませんでした(Pre指定 {options.PreFrames})");
            }

            var incidentId = store.ReserveIncidentId();
            summary.incidentId = incidentId;
            summary.dataFirstFrame = bufferFirst;
            summary.label = options.Label;
            summary.triggerFrame = incident.WorstFrame;
            summary.deepProfile = options.DeepProfile;
            summary.excludeEditorTime = options.ExcludeEditorTime;

            var fileBase = ProfilerCaptureStore.BuildIncidentFileBase(incidentId, incident.WorstFrame, incident.WorstMs);
            var sessionDirectory = store.ToAbsolute(session.directory);
            var summaryPath = Path.Combine(sessionDirectory, fileBase + ".json");
            File.WriteAllText(summaryPath, JsonUtility.ToJson(summary, true));

            var entry = new IncidentEntry
            {
                id = incidentId,
                triggerFrame = incident.WorstFrame,
                worstMs = incident.WorstMs,
                summaryFile = store.ToRelative(summaryPath),
                savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            };
            if (options.SaveDataFile)
            {
                pendingDataSaves.Add(new PendingDataSave
                {
                    Entry = entry,
                    Summary = summary,
                    SummaryPath = summaryPath,
                    DataPath = Path.Combine(sessionDirectory, fileBase + ".data"),
                });
            }

            store.AddIncident(session, entry, options.MaxFiles, session.id);
            incidentCount++;
            lastIncidentId = incidentId;
            Debug.Log($"[ProfilerCapture] インシデント#{incidentId} frame {incident.WorstFrame} {incident.WorstMs:F1}ms → {entry.summaryFile}");
            Changed?.Invoke();
        }

        /// <summary> 録画中に検知したインシデントの.dataを保存する。保存時点のバッファに残っているインシデントだけが対象で、同じバッファを各インシデントのファイルにコピーする </summary>
        private static void SavePendingDataFiles()
        {
            var bufferFirst = ProfilerDriver.firstFrameIndex;
            var bufferLast = ProfilerDriver.lastFrameIndex;
            string savedPath = null;
            var skipped = 0;
            foreach (var pending in pendingDataSaves)
            {
                var inBuffer = pending.Summary.firstFrame >= bufferFirst && pending.Summary.lastFrame <= bufferLast;
                if (!store.TryFindIncident(pending.Entry.id, out _, out _))
                {
                    continue;
                }
                if (!inBuffer)
                {
                    skipped++;
                    continue;
                }

                try
                {
                    if (savedPath == null)
                    {
                        ProfilerDriver.SaveProfile(pending.DataPath);
                        savedPath = pending.DataPath;
                    }
                    else
                    {
                        File.Copy(savedPath, pending.DataPath, true);
                    }
                    pending.Entry.dataFile = store.ToRelative(pending.DataPath);
                    pending.Summary.dataFirstFrame = bufferFirst;
                    File.WriteAllText(pending.SummaryPath, JsonUtility.ToJson(pending.Summary, true));
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    Debug.LogError($"[ProfilerCapture] .dataの保存に失敗しました: {exception.Message}");
                    savedPath = null;
                }
            }

            if (pendingDataSaves.Count > 0)
            {
                store.SaveIndex();
                Debug.Log($"[ProfilerCapture] .dataを保存しました (バッファ外のため保存できず {skipped} 件はサマリのみ)");
            }
            pendingDataSaves.Clear();
        }
    }
}
