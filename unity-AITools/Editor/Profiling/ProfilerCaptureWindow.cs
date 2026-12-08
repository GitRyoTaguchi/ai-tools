using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

namespace AITools.Editor.Profiling
{
    /// <summary> プロファイラー録画の開始/停止、設定、保存済みインシデントの管理を行うWindow </summary>
    public class ProfilerCaptureWindow : EditorWindow
    {
        private const int RefreshIntervalMilliseconds = 500;

        private ProfilerCaptureOptions options;
        private Button toggleButton;
        private Label statusLabel;
        private HelpBox warningBox;
        private VisualElement incidentList;
        private bool incidentListDirty = true;
        private IVisualElementScheduledItem refreshSchedule;

        /// <summary> Windowを開く </summary>
        [MenuItem("Tools/AITools/プロファイラー録画")]
        private static void Open()
        {
            var window = GetWindow<ProfilerCaptureWindow>("プロファイラー録画");
            window.minSize = new Vector2(380f, 480f);
        }

        /// <summary> UIを構築し、状態表示の定期更新を登録する </summary>
        public void CreateGUI()
        {
            options = ProfilerCaptureOptionsStore.Load();
            var root = rootVisualElement;
            root.style.paddingLeft = 8;
            root.style.paddingRight = 8;
            root.style.paddingTop = 8;

            root.Add(new HelpBox(
                "閾値を下回るFPSを検知すると、その前後を区切りファイルとして保存します。PlayMode外で押すと待機状態になり、Playを開始すると同時に録画を始めます。設定は自動保存されます。",
                HelpBoxMessageType.Info));

            toggleButton = new Button(OnToggleClicked) { style = { height = 32, marginTop = 6 } };
            root.Add(toggleButton);
            statusLabel = new Label { style = { marginTop = 4, marginBottom = 4 } };
            root.Add(statusLabel);
            warningBox = new HelpBox("", HelpBoxMessageType.Warning);
            root.Add(warningBox);

            var scroll = new ScrollView();
            root.Add(scroll);
            BuildOptionFields(scroll);
            BuildIncidentSection(scroll);

            ProfilerCaptureSession.Changed -= OnSessionChanged;
            ProfilerCaptureSession.Changed += OnSessionChanged;
            refreshSchedule = root.schedule.Execute(Refresh);
            refreshSchedule.Every(RefreshIntervalMilliseconds);
            Refresh();
        }

        /// <summary> Windowを閉じるときにイベント購読を外す </summary>
        private void OnDestroy()
        {
            ProfilerCaptureSession.Changed -= OnSessionChanged;
        }

        /// <summary> 設定項目を並べる </summary>
        private void BuildOptionFields(VisualElement parent)
        {
            var foldout = new Foldout { text = "設定", value = true };
            parent.Add(foldout);

            AddThresholdFields(foldout);

            var excludeEditorToggle = new Toggle("Editorの時間を除く") { value = options.ExcludeEditorTime };
            excludeEditorToggle.tooltip = "オンならEditorLoopの時間を引いたRuntime側のフレーム時間で検知する";
            excludeEditorToggle.RegisterValueChangedCallback(changed =>
            {
                options.ExcludeEditorTime = changed.newValue;
                SaveOptions();
            });
            foldout.Add(excludeEditorToggle);

            var deepToggle = new Toggle("Deep Profile") { value = options.DeepProfile };
            deepToggle.tooltip = "PlayMode外で切り替えると即座にProfilerへ反映される。Play開始前に設定しておくこと";
            deepToggle.RegisterValueChangedCallback(changed =>
            {
                options.DeepProfile = changed.newValue;
                if (!EditorApplication.isPlaying)
                {
                    ProfilerSettingsApplier.SetDeepProfile(changed.newValue);
                }
                SaveOptions();
            });
            foldout.Add(deepToggle);

            AddInt(foldout, "バッファフレーム数", () => options.BufferFrames, value => options.BufferFrames = value);
            AddInt(foldout, "検知前に残すフレーム数", () => options.PreFrames, value => options.PreFrames = value);
            AddInt(foldout, "検知後に残すフレーム数", () => options.PostFrames, value => options.PostFrames = value);
            AddInt(foldout, "連続超過フレーム数", () => options.MinConsecutiveFrames, value => options.MinConsecutiveFrames = value);
            AddInt(foldout, "開始直後の無視フレーム数", () => options.WarmupFrames, value => options.WarmupFrames = value);
            AddInt(foldout, "保存後の不感帯 (負ならPostと同じ)", () => options.CooldownFrames, value => options.CooldownFrames = value);
            AddInt(foldout, "最大ファイル数", () => options.MaxFiles, value => options.MaxFiles = value);
            AddFloat(foldout, "自動停止秒数 (0で無制限)", () => options.AutoStopSeconds, value => options.AutoStopSeconds = value);
            AddText(foldout, "ラベル", () => options.Label, value => options.Label = value);
            AddOutputDirectoryField(foldout);

            var saveDataToggle = new Toggle(".dataファイルを保存する") { value = options.SaveDataFile };
            saveDataToggle.tooltip = "オフにするとサマリJSONだけ出力する(Profilerでの見返しは不可)";
            saveDataToggle.RegisterValueChangedCallback(changed =>
            {
                options.SaveDataFile = changed.newValue;
                SaveOptions();
            });
            foldout.Add(saveDataToggle);

            var resetButton = new Button(OnResetClicked) { text = "設定を既定値に戻す" };
            foldout.Add(resetButton);
        }

        /// <summary> 保存済みインシデントの一覧と、一括操作ボタンを並べる </summary>
        private void BuildIncidentSection(VisualElement parent)
        {
            var header = new Label("保存済みインシデント") { style = { unityFontStyleAndWeight = FontStyle.Bold, marginTop = 10 } };
            parent.Add(header);

            var buttons = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap } };
            buttons.Add(new Button(OnOpenFolderClicked) { text = "フォルダを開く" });
            buttons.Add(new Button(OnOpenLatestClicked) { text = "最新の.dataをProfilerで開く" });
            buttons.Add(new Button(OnDeleteAllClicked) { text = "全削除" });
            parent.Add(buttons);

            incidentList = new VisualElement();
            parent.Add(incidentList);
        }

        /// <summary> 開始/停止ボタンの状態、ステータス、警告、インシデント一覧を現在の状態に合わせる </summary>
        private void Refresh()
        {
            var status = ProfilerCaptureSession.GetStatus();
            toggleButton.text = status.IsRecording ? "録画を停止" : status.IsArmed ? "待機を解除" : EditorApplication.isPlaying ? "録画を開始" : "録画を待機 (Play開始と同時に録画)";

            if (status.IsRecording)
            {
                statusLabel.text = $"録画中: {status.SessionId}  経過 {status.ElapsedSeconds:F0}秒  検知 {status.IncidentCount}件";
            }
            else
            {
                statusLabel.text = status.IsArmed ? "待機中: Playを開始すると同時に録画を始めます" : EditorApplication.isPlaying ? "停止中" : "停止中 (PlayMode外)";
            }

            var deepMismatch = ProfilerDriver.deepProfiling != options.DeepProfile;
            var warning = deepMismatch ? "ProfilerのDeepProfile状態が設定と異なります。PlayMode外で切り替えてからPlayしてください。" :
                options.DeepProfile ? "Deep Profile有効中は計測自体が重く、閾値超過が増えます。" : "";
            warningBox.style.display = warning.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            warningBox.text = warning;

            if (incidentListDirty)
            {
                RebuildIncidentList();
            }
        }

        /// <summary> index.jsonの内容から、新しい順にインシデント行を作り直す </summary>
        private void RebuildIncidentList()
        {
            incidentListDirty = false;
            incidentList.Clear();
            var store = ProfilerCaptureSession.GetStore(options);
            var incidents = store.Index.sessions.SelectMany(session => session.incidents).OrderByDescending(incident => incident.id).ToList();
            if (incidents.Count == 0)
            {
                incidentList.Add(new Label("なし"));
                return;
            }

            foreach (var incident in incidents)
            {
                var captured = incident;
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
                var dataMark = string.IsNullOrEmpty(incident.dataFile) ? "JSONのみ" : ".dataあり";
                row.Add(new Label($"#{incident.id}  frame {incident.triggerFrame}  {incident.worstMs:F1}ms  ({dataMark})") { style = { flexGrow = 1 } });
                row.Add(new Button(() => OnDeleteIncidentClicked(captured.id)) { text = "削除" });
                incidentList.Add(row);
            }
        }

        /// <summary> 録画中なら停止、そうでなければ開始する </summary>
        private void OnToggleClicked()
        {
            var status = ProfilerCaptureSession.GetStatus();
            if (status.IsRecording)
            {
                ProfilerCaptureSession.Stop();
                return;
            }
            if (status.IsArmed)
            {
                ProfilerCaptureSession.Disarm();
                return;
            }

            var started = EditorApplication.isPlaying
                ? ProfilerCaptureSession.TryStart(options, out var error)
                : ProfilerCaptureSession.TryArm(options, out error);
            if (!started)
            {
                EditorUtility.DisplayDialog("録画を開始できません", error, "OK");
            }
        }

        /// <summary> 設定を既定値に戻し、UIを作り直す </summary>
        private void OnResetClicked()
        {
            ProfilerCaptureOptionsStore.Reset();
            // CreateGUIで購読と定期更新を登録し直すため、先に解除して二重登録を防ぐ
            ProfilerCaptureSession.Changed -= OnSessionChanged;
            refreshSchedule.Pause();
            rootVisualElement.Clear();
            CreateGUI();
        }

        /// <summary> 出力先フォルダをエクスプローラーで開く </summary>
        private void OnOpenFolderClicked()
        {
            var store = ProfilerCaptureSession.GetStore(options);
            var directory = store.ToAbsolute(options.OutputDirectory);
            Directory.CreateDirectory(directory);
            EditorUtility.RevealInFinder(directory);
        }

        /// <summary> 最新の.dataをProfilerウィンドウへ読み込む。録画中は録画データが消えるため行わない </summary>
        private void OnOpenLatestClicked()
        {
            if (ProfilerCaptureSession.GetStatus().IsRecording)
            {
                EditorUtility.DisplayDialog("開けません", "録画中は読み込めません。停止してから開いてください", "OK");
                return;
            }

            var store = ProfilerCaptureSession.GetStore(options);
            var latest = store.Index.sessions.SelectMany(session => session.incidents)
                .Where(incident => !string.IsNullOrEmpty(incident.dataFile))
                .OrderByDescending(incident => incident.id)
                .FirstOrDefault();
            if (latest == null)
            {
                EditorUtility.DisplayDialog("開けません", ".dataを保存したインシデントがありません", "OK");
                return;
            }

            EditorApplication.ExecuteMenuItem("Window/Analysis/Profiler");
            ProfilerDriver.LoadProfile(store.ToAbsolute(latest.dataFile), false);
        }

        /// <summary> 確認のうえ、録画中のセッション以外をすべて削除する </summary>
        private void OnDeleteAllClicked()
        {
            if (!EditorUtility.DisplayDialog("全削除", "保存済みのインシデントをすべて削除します(録画中のセッションは残ります)。よろしいですか?", "削除", "キャンセル"))
            {
                return;
            }

            var store = ProfilerCaptureSession.GetStore(options);
            store.DeleteAll(false, ProfilerCaptureSession.ActiveSessionId);
            incidentListDirty = true;
        }

        /// <summary> 確認のうえ、インシデントを1件削除する </summary>
        private void OnDeleteIncidentClicked(int incidentId)
        {
            if (!EditorUtility.DisplayDialog("削除", $"インシデント#{incidentId}を削除します。よろしいですか?", "削除", "キャンセル"))
            {
                return;
            }

            var store = ProfilerCaptureSession.GetStore(options);
            store.DeleteIncident(incidentId, false);
            incidentListDirty = true;
        }

        /// <summary> セッションの変化に合わせて一覧の再構築を予約する </summary>
        private void OnSessionChanged()
        {
            incidentListDirty = true;
        }

        /// <summary> 設定を保存する </summary>
        private void SaveOptions()
        {
            ProfilerCaptureOptionsStore.Save(options);
        }

        /// <summary> 出力先のパス表示と、フォルダ選択ボタンを追加する。入力欄ではなくラベルで表示する </summary>
        private void AddOutputDirectoryField(VisualElement parent)
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            row.Add(new Label("出力先") { style = { minWidth = 150 } });
            var pathLabel = new Label(options.OutputDirectory) { style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden } };
            pathLabel.tooltip = options.OutputDirectory;
            row.Add(pathLabel);
            row.Add(new Button(() => OnSelectOutputDirectoryClicked(pathLabel)) { text = "選択..." });
            parent.Add(row);
        }

        /// <summary> フォルダ選択ダイアログを開き、プロジェクト内の専用フォルダなら出力先に反映する </summary>
        private void OnSelectOutputDirectoryClicked(Label pathLabel)
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath);
            var currentDirectory = Path.GetFullPath(Path.Combine(projectRoot, options.OutputDirectory));
            var startDirectory = Directory.Exists(currentDirectory) ? currentDirectory : projectRoot;
            var selected = EditorUtility.OpenFolderPanel("録画の出力先フォルダを選択", startDirectory, "");
            if (string.IsNullOrEmpty(selected))
            {
                return;
            }

            // 削除処理の対象になるため、プロジェクト内(相対パス)の専用フォルダだけ受け付ける
            var relative = Path.GetRelativePath(projectRoot, selected).Replace('\\', '/');
            var candidate = options.Clone();
            candidate.OutputDirectory = relative;
            if (Path.IsPathRooted(relative) || !candidate.Validate(out var error))
            {
                EditorUtility.DisplayDialog("このフォルダは選べません", "プロジェクト直下の専用フォルダ(Assets/Packages/ProjectSettings/Library以外)を選んでください。", "OK");
                return;
            }

            options.OutputDirectory = relative;
            pathLabel.text = relative;
            pathLabel.tooltip = relative;
            incidentListDirty = true;
            SaveOptions();
        }

        /// <summary> 閾値のFPSとmsの入力欄を追加する。どちらかを変えるともう一方も換算して更新する </summary>
        private void AddThresholdFields(VisualElement parent)
        {
            var fpsField = new FloatField("閾値FPS") { value = options.ThresholdFps };
            var millisecondsField = new FloatField("閾値ms") { value = options.ThresholdMs };
            fpsField.RegisterValueChangedCallback(changed =>
            {
                options.SetThresholdFps(changed.newValue);
                millisecondsField.SetValueWithoutNotify(options.ThresholdMs);
                SaveOptions();
            });
            millisecondsField.RegisterValueChangedCallback(changed =>
            {
                options.SetThresholdMs(changed.newValue);
                fpsField.SetValueWithoutNotify(options.ThresholdFps);
                SaveOptions();
            });
            parent.Add(fpsField);
            parent.Add(millisecondsField);
        }

        /// <summary> 小数の入力欄を追加する。変更は即保存する </summary>
        private void AddFloat(VisualElement parent, string label, Func<float> getter, Action<float> setter)
        {
            var field = new FloatField(label) { value = getter() };
            field.RegisterValueChangedCallback(changed =>
            {
                setter(changed.newValue);
                SaveOptions();
            });
            parent.Add(field);
        }

        /// <summary> 整数の入力欄を追加する。変更は即保存する </summary>
        private void AddInt(VisualElement parent, string label, Func<int> getter, Action<int> setter)
        {
            var field = new IntegerField(label) { value = getter() };
            field.RegisterValueChangedCallback(changed =>
            {
                setter(changed.newValue);
                SaveOptions();
            });
            parent.Add(field);
        }

        /// <summary> 文字列の入力欄を追加する。変更は即保存する </summary>
        private void AddText(VisualElement parent, string label, Func<string> getter, Action<string> setter)
        {
            var field = new TextField(label) { value = getter() };
            field.RegisterValueChangedCallback(changed =>
            {
                setter(changed.newValue);
                SaveOptions();
            });
            parent.Add(field);
        }
    }
}
