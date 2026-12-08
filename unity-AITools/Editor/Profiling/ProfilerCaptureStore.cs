using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AITools.Editor.Profiling
{
    /// <summary> 保存済みインシデント1件の記録 </summary>
    [Serializable]
    public class IncidentEntry
    {
        public int id;
        public int triggerFrame;
        public float worstMs;

        /// <summary> .dataのパス(プロジェクトルートからの相対)。保存していなければ空 </summary>
        public string dataFile = "";

        /// <summary> サマリJSONのパス(プロジェクトルートからの相対) </summary>
        public string summaryFile = "";
        public string savedAt = "";
    }

    /// <summary> 録画セッション1回分の記録 </summary>
    [Serializable]
    public class SessionEntry
    {
        public string id;
        public string label = "";
        public string startedAt = "";
        public float thresholdMs;
        public bool deepProfile;

        /// <summary> セッションの出力ディレクトリ(プロジェクトルートからの相対) </summary>
        public string directory = "";
        public List<IncidentEntry> incidents = new List<IncidentEntry>();
    }

    /// <summary> 出力先ルートにあるindex.jsonの内容 </summary>
    [Serializable]
    public class CaptureIndex
    {
        public int nextIncidentId = 1;
        public List<SessionEntry> sessions = new List<SessionEntry>();
    }

    /// <summary> 出力ディレクトリとindex.jsonを管理し、保存・件数制限・削除を行う </summary>
    public class ProfilerCaptureStore
    {
        private const string IndexFileName = "index.json";

        private readonly string projectRoot;
        private readonly string outputDirectory;

        /// <summary> 読み込み済みのindex </summary>
        public CaptureIndex Index { get; private set; }

        /// <summary> プロジェクトルートと出力先を指定して開く。index.jsonがあれば読み込む </summary>
        public ProfilerCaptureStore(string projectRoot, string outputDirectory)
        {
            this.projectRoot = projectRoot;
            this.outputDirectory = outputDirectory;
            Reload();
        }

        /// <summary> index.jsonを読み直す。読めなければ空のindexにする </summary>
        public void Reload()
        {
            var indexPath = GetIndexPath();
            Index = new CaptureIndex();
            if (!File.Exists(indexPath))
            {
                return;
            }

            // 手編集などで壊れている場合は空のindexで始める(次回保存時に作り直される)
            try
            {
                JsonUtility.FromJsonOverwrite(File.ReadAllText(indexPath), Index);
            }
            catch (ArgumentException)
            {
                Index = new CaptureIndex();
                Debug.LogWarning($"[ProfilerCapture] index.jsonを読み込めませんでした: {indexPath}");
            }
        }

        /// <summary> 相対パスを絶対パスに変換する </summary>
        public string ToAbsolute(string relativePath)
        {
            return Path.GetFullPath(Path.Combine(projectRoot, relativePath));
        }

        /// <summary> 絶対パスをプロジェクトルートからの相対パス(区切りは/)に変換する </summary>
        public string ToRelative(string absolutePath)
        {
            return Path.GetRelativePath(projectRoot, absolutePath).Replace('\\', '/');
        }

        /// <summary> 新しいセッションを作成してindexに登録し、ディレクトリを作る </summary>
        public SessionEntry CreateSession(ProfilerCaptureOptions options, DateTime now)
        {
            var label = Sanitize(options.Label);
            var id = $"session_{now:yyyyMMdd_HHmmss}" + (label.Length > 0 ? "_" + label : "");
            var session = new SessionEntry
            {
                id = id,
                label = options.Label,
                startedAt = now.ToString("yyyy-MM-dd HH:mm:ss"),
                thresholdMs = options.GetThresholdMs(),
                deepProfile = options.DeepProfile,
                directory = ToRelative(Path.Combine(ToAbsolute(outputDirectory), id)),
            };
            Directory.CreateDirectory(ToAbsolute(session.directory));
            Index.sessions.Add(session);
            SaveIndex();
            return session;
        }

        /// <summary> 次のインシデント番号を払い出す </summary>
        public int ReserveIncidentId()
        {
            var id = Index.nextIncidentId;
            Index.nextIncidentId++;
            return id;
        }

        /// <summary> セッション内のインシデントのファイル名(拡張子なし)を返す </summary>
        public static string BuildIncidentFileBase(int incidentId, int frame, float ms)
        {
            return $"incident_{incidentId:000}_f{frame}_{Mathf.RoundToInt(ms)}ms";
        }

        /// <summary> インシデントをindexに登録し、MaxFilesを超えた古いものを削除する </summary>
        public void AddIncident(SessionEntry session, IncidentEntry incident, int maxFiles, string activeSessionId)
        {
            session.incidents.Add(incident);
            TrimOldIncidents(maxFiles, activeSessionId);
            SaveIndex();
        }

        /// <summary> 指定IDのインシデントを削除する。dataOnlyなら.dataだけ消す。見つからなければfalse </summary>
        public bool DeleteIncident(int incidentId, bool dataOnly)
        {
            foreach (var session in Index.sessions)
            {
                var incident = session.incidents.FirstOrDefault(entry => entry.id == incidentId);
                if (incident == null)
                {
                    continue;
                }

                DeleteIncidentFiles(incident, dataOnly);
                incident.dataFile = "";
                if (!dataOnly)
                {
                    session.incidents.Remove(incident);
                }
                SaveIndex();
                return true;
            }
            return false;
        }

        /// <summary> セッションを丸ごと(dataOnlyなら.dataだけ)削除する。見つからなければfalse </summary>
        public bool DeleteSession(string sessionId, bool dataOnly)
        {
            var session = Index.sessions.FirstOrDefault(entry => entry.id == sessionId);
            if (session == null)
            {
                return false;
            }

            foreach (var incident in session.incidents.ToList())
            {
                DeleteIncident(incident.id, dataOnly);
            }
            if (!dataOnly)
            {
                // indexに載らない残骸が残っていてもセッションごと消す
                DeleteDirectory(session.directory);
                Index.sessions.Remove(session);
                SaveIndex();
            }
            return true;
        }

        /// <summary> 全セッションを削除する。除外IDのセッション(録画中)は残す。削除したセッション数を返す </summary>
        public int DeleteAll(bool dataOnly, string excludeSessionId)
        {
            var targets = Index.sessions.Where(session => session.id != excludeSessionId).Select(session => session.id).ToList();
            foreach (var sessionId in targets)
            {
                DeleteSession(sessionId, dataOnly);
            }
            if (!dataOnly)
            {
                DeleteOrphanSessionDirectories(excludeSessionId);
            }
            return targets.Count;
        }

        /// <summary> インシデントIDから所属セッションとインシデントを探す </summary>
        public bool TryFindIncident(int incidentId, out SessionEntry session, out IncidentEntry incident)
        {
            foreach (var candidate in Index.sessions)
            {
                var found = candidate.incidents.FirstOrDefault(entry => entry.id == incidentId);
                if (found != null)
                {
                    session = candidate;
                    incident = found;
                    return true;
                }
            }
            session = null;
            incident = null;
            return false;
        }

        /// <summary> index.jsonを書き出す </summary>
        public void SaveIndex()
        {
            var indexPath = GetIndexPath();
            Directory.CreateDirectory(Path.GetDirectoryName(indexPath));
            File.WriteAllText(indexPath, JsonUtility.ToJson(Index, true));
        }

        /// <summary> 全セッション合計でmaxFilesを超えたインシデントを、古い順に削除する </summary>
        private void TrimOldIncidents(int maxFiles, string activeSessionId)
        {
            var all = Index.sessions.SelectMany(session => session.incidents).OrderBy(incident => incident.id).ToList();
            var excess = all.Count - maxFiles;
            var affectedSessions = new List<SessionEntry>();
            for (var i = 0; i < excess; i++)
            {
                TryFindIncident(all[i].id, out var owner, out _);
                affectedSessions.Add(owner);
                DeleteIncident(all[i].id, false);
            }

            // 削除で空になった過去のセッションは片付ける。録画中のセッションは残す
            foreach (var empty in affectedSessions.Distinct().Where(session => session.incidents.Count == 0 && session.id != activeSessionId))
            {
                DeleteDirectoryIfEmpty(empty.directory);
                Index.sessions.Remove(empty);
            }
        }

        /// <summary>
        /// インシデントのファイルを削除する。ProfilerDriver.SaveProfileは.dataと同名の付随ファイル(.png/.bc7/.highlights)も作るため、
        /// サマリと同名のファイルをすべて対象にする。dataOnlyならサマリJSONだけ残す
        /// </summary>
        private void DeleteIncidentFiles(IncidentEntry incident, bool dataOnly)
        {
            DeleteFile(incident.dataFile);
            if (string.IsNullOrEmpty(incident.summaryFile))
            {
                return;
            }

            var summaryPath = ToAbsolute(incident.summaryFile);
            var directory = Path.GetDirectoryName(summaryPath);
            if (IsUnderOutputRoot(summaryPath) && Directory.Exists(directory))
            {
                var baseName = Path.GetFileNameWithoutExtension(summaryPath);
                foreach (var file in Directory.GetFiles(directory, baseName + ".*"))
                {
                    var isSummary = string.Equals(Path.GetExtension(file), ".json", StringComparison.OrdinalIgnoreCase);
                    if (!isSummary || !dataOnly)
                    {
                        File.Delete(file);
                    }
                }
            }
        }

        /// <summary> indexに載っていないセッションフォルダ(履歴から外れた残骸)を中身ごと削除する。除外IDのセッションは残す </summary>
        private void DeleteOrphanSessionDirectories(string excludeSessionId)
        {
            var root = ToAbsolute(outputDirectory);
            if (!Directory.Exists(root))
            {
                return;
            }

            var registered = Index.sessions.Select(session => session.id).ToHashSet();
            foreach (var directory in Directory.GetDirectories(root, "session_*"))
            {
                var name = Path.GetFileName(directory);
                if (!registered.Contains(name) && name != excludeSessionId)
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        /// <summary> 相対パスのファイルがあれば削除する </summary>
        private void DeleteFile(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
            {
                return;
            }

            var absolutePath = ToAbsolute(relativePath);
            if (IsUnderOutputRoot(absolutePath) && File.Exists(absolutePath))
            {
                File.Delete(absolutePath);
            }
        }

        /// <summary> 出力先の中のディレクトリを中身ごと削除する </summary>
        private void DeleteDirectory(string relativeDirectory)
        {
            var absolute = ToAbsolute(relativeDirectory);
            if (IsUnderOutputRoot(absolute) && Directory.Exists(absolute))
            {
                Directory.Delete(absolute, true);
            }
        }

        /// <summary> ディレクトリが空なら削除する </summary>
        private void DeleteDirectoryIfEmpty(string relativeDirectory)
        {
            var absolute = ToAbsolute(relativeDirectory);
            if (IsUnderOutputRoot(absolute) && Directory.Exists(absolute) && !Directory.EnumerateFileSystemEntries(absolute).Any())
            {
                Directory.Delete(absolute);
            }
        }

        /// <summary> indexに書かれたパスが手編集などで出力先の外を指していても、削除対象にしないための判定 </summary>
        private bool IsUnderOutputRoot(string absolutePath)
        {
            var root = Path.GetFullPath(ToAbsolute(outputDirectory)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(absolutePath).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary> index.jsonの絶対パスを返す </summary>
        private string GetIndexPath()
        {
            return Path.Combine(ToAbsolute(outputDirectory), IndexFileName);
        }

        /// <summary> ファイル名に使えない文字を「_」に置き換える </summary>
        private static string Sanitize(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return string.Concat((name ?? "").Select(character => invalid.Contains(character) || character == ' ' ? '_' : character));
        }
    }
}
