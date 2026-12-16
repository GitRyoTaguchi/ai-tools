using System;
using System.Collections.Generic;
using System.Linq;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;

namespace AITools.Analyzers.Namespaces
{
    /// <summary> フォルダ構成から期待される名前空間を決め、実際の名前空間との食い違いを診断にする </summary>
    internal sealed class NamespaceConvention
    {
        private readonly string[] rootSegments;
        private readonly HashSet<string> ignoreFolders;
        private readonly string editorFolder;
        private readonly string generatedSuffix;

        /// <summary> 判定に使う設定を受け取る </summary>
        public NamespaceConvention(string root, IReadOnlyList<string> ignoreFolders, string editorFolder, string generatedSuffix)
        {
            rootSegments = Split(root);
            this.ignoreFolders = new HashSet<string>(ignoreFolders, StringComparer.Ordinal);
            this.editorFolder = editorFolder;
            this.generatedSuffix = generatedSuffix;
        }

        /// <summary> 1つの名前空間を判定し、最初に見つかった違反を返す。違反が無ければ null </summary>
        public Diagnostic Check(string namespaceName, IReadOnlyList<string> folders, bool isGenerated, Location location)
        {
            var root = string.Join(".", rootSegments);
            var segments = Split(namespaceName);
            if (segments.Length < rootSegments.Length || !segments.Take(rootSegments.Length).SequenceEqual(rootSegments))
            {
                var shownName = namespaceName.Length == 0 ? "(なし)" : namespaceName;
                return Diagnostic.Create(Descriptors.RootNamespace, location, shownName, root);
            }

            var rest = segments.Skip(rootSegments.Length).ToList();
            var isEditorCode = folders.Contains(editorFolder);
            var startsWithEditor = rest.Count > 0 && rest[0] == editorFolder;
            if (isEditorCode && !startsWithEditor)
            {
                return Diagnostic.Create(Descriptors.EditorNamespace, location, namespaceName, $"Editor フォルダのコードは '{root}.{editorFolder}' で始める");
            }
            if (!isEditorCode && startsWithEditor)
            {
                return Diagnostic.Create(Descriptors.EditorNamespace, location, namespaceName, $"Editor フォルダ外のコードに '{root}.{editorFolder}' を使わない");
            }
            if (startsWithEditor)
            {
                rest.RemoveAt(0);
            }

            if (isGenerated)
            {
                if (rest.Count == 0 || rest[rest.Count - 1] != generatedSuffix)
                {
                    return Diagnostic.Create(Descriptors.GeneratedNamespace, location, namespaceName, generatedSuffix);
                }
                rest.RemoveAt(rest.Count - 1);
            }

            var ignoredFolder = rest.FirstOrDefault(ignoreFolders.Contains);
            if (ignoredFolder != null)
            {
                return Diagnostic.Create(Descriptors.IgnoredFolderInNamespace, location, namespaceName, ignoredFolder);
            }

            var feature = folders.FirstOrDefault(folder => !ignoreFolders.Contains(folder));
            // 自動生成コードを専用フォルダに置いた場合、そのフォルダ名は機能名ではない
            if (feature == null || (isGenerated && feature == generatedSuffix))
            {
                return null;
            }
            if (rest.Count == 0 || rest[0] != feature)
            {
                var expected = string.Join(".", rootSegments.Concat(startsWithEditor ? new[] { editorFolder } : Array.Empty<string>()).Concat(new[] { feature }));
                return Diagnostic.Create(Descriptors.FeatureNamespace, location, namespaceName, feature, expected);
            }
            return null;
        }

        /// <summary> ドット区切りの名前を要素に分ける </summary>
        private static string[] Split(string name)
        {
            return name.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries).Select(segment => segment.Trim()).ToArray();
        }
    }
}
