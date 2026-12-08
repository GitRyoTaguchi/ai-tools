using System;
using System.IO;
using System.Linq;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using UnityEngine;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> 大きな結果をレスポンスに載せずにファイルへ保存し、AIには必要な部分だけ読ませる </summary>
    public static class OutputFileWriter
    {
        // 出力が溜まり続けないよう、ディレクトリごとに新しいものだけ残す
        private const int MaxFilesPerDirectory = 20;

        /// <summary> プロジェクトルートからの相対パスを返す </summary>
        public static string Write(string directoryName, string fileNamePrefix, string content)
        {
            var relativeDirectory = Path.Combine(UnityCliLoopConstants.OUTPUT_ROOT_DIR, directoryName);
            var directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), relativeDirectory);
            Directory.CreateDirectory(directory);

            var fileName = $"{Sanitize(fileNamePrefix)}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.json";
            File.WriteAllText(Path.Combine(directory, fileName), content);
            DeleteOldFiles(directory);
            return Path.Combine(relativeDirectory, fileName).Replace('\\', '/');
        }

        /// <summary> 指定したパスのファイルへ保存する。既存のファイルは上書きし、自動削除の対象にはしない。プロジェクトルートからの相対パスを返す </summary>
        public static string WriteTo(string outputPath, string content)
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath);
            // outputPathが絶対パスならそのまま使われる
            var fullPath = Path.GetFullPath(Path.Combine(projectRoot, outputPath));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, content);
            return Path.GetRelativePath(projectRoot, fullPath).Replace('\\', '/');
        }

        /// <summary> WriteToで保存する。保存できなければnullとerrorを返す </summary>
        public static string TryWriteTo(string outputPath, string content, out string error)
        {
            error = null;
            try
            {
                return WriteTo(outputPath, content);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is ArgumentException || exception is NotSupportedException)
            {
                error = $"出力できません: {outputPath}（{exception.Message}）。ファイルのパスを指定してください";
                return null;
            }
        }

        /// <summary> 古い出力ファイルを削除する </summary>
        private static void DeleteOldFiles(string directory)
        {
            var staleFiles = new DirectoryInfo(directory).GetFiles("*.json")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Skip(MaxFilesPerDirectory);
            foreach (var file in staleFiles)
            {
                file.Delete();
            }
        }

        /// <summary> ファイル名に使えない文字を「_」に置き換える </summary>
        private static string Sanitize(string name)
        {
            return string.Concat(name.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        }
    }
}
