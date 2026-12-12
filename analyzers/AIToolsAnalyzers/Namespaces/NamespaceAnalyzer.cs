using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AITools.Analyzers.Namespaces
{
    /// <summary> 名前空間がルート・機能フォルダ・Editor・自動生成の規約に合っているかを判定する </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class NamespaceAnalyzer : DiagnosticAnalyzer
    {
        /// <summary> ルート名前空間。未指定なら名前空間の規約は判定しない </summary>
        public const string RootKey = "ai_tools.namespace.root";

        /// <summary> 機能フォルダを探すときに読み飛ばすフォルダ名（カンマ区切り） </summary>
        public const string IgnoreFoldersKey = "ai_tools.namespace.ignore_folders";

        /// <summary> Editor コードとみなすフォルダ名 </summary>
        public const string EditorFolderKey = "ai_tools.namespace.editor_folder";

        /// <summary> 自動生成コードの名前空間の末尾 </summary>
        public const string GeneratedSuffixKey = "ai_tools.namespace.generated_suffix";

        /// <summary> フォルダ階層の起点にするフォルダ名 </summary>
        private const string AssetsFolder = "Assets";

        /// <summary> ignore_folders が無いときに読み飛ばすフォルダ名 </summary>
        private static readonly IReadOnlyList<string> DefaultIgnoreFolders = new[] { "Scripts", "Runtime", "Editor" };

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
            Descriptors.RootNamespace,
            Descriptors.FeatureNamespace,
            Descriptors.EditorNamespace,
            Descriptors.IgnoredFolderInNamespace,
            Descriptors.GeneratedNamespace);

        /// <summary> ファイル単位の解析を登録する。自動生成コードも末尾の規約を見るため対象に含める </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
            context.RegisterSyntaxTreeAction(AnalyzeTree);
        }

        /// <summary> ファイル内の型を直接持つ名前空間（またはグローバル）ごとに規約を判定する </summary>
        private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
        {
            var tree = context.Tree;
            if (!RuleOptions.IsEnabled(context.Options, tree))
            {
                return;
            }
            var root = RuleOptions.GetString(context.Options, tree, RootKey, null);
            if (root == null)
            {
                return;
            }

            var convention = new NamespaceConvention(
                root,
                RuleOptions.GetList(context.Options, tree, IgnoreFoldersKey, DefaultIgnoreFolders),
                RuleOptions.GetString(context.Options, tree, EditorFolderKey, "Editor"),
                RuleOptions.GetString(context.Options, tree, GeneratedSuffixKey, "Generated"));
            var folders = GetFoldersUnderAssets(tree.FilePath);
            var isGenerated = RuleOptions.IsGeneratedCode(context.Options, tree);

            foreach (var (namespaceName, location) in CollectTypeContainers(tree.GetRoot(context.CancellationToken)))
            {
                var diagnostic = convention.Check(namespaceName, folders, isGenerated, location);
                if (diagnostic != null)
                {
                    context.ReportDiagnostic(diagnostic);
                }
            }
        }

        /// <summary> 型を直接含む名前空間の完全名と報告位置を返す。名前空間の外の型は空文字の名前で返す </summary>
        private static IEnumerable<(string Name, Location Location)> CollectTypeContainers(SyntaxNode root)
        {
            var compilationUnit = (CompilationUnitSyntax)root;
            foreach (var globalType in compilationUnit.Members.OfType<BaseTypeDeclarationSyntax>())
            {
                yield return (string.Empty, globalType.Identifier.GetLocation());
            }
            foreach (var globalDelegate in compilationUnit.Members.OfType<DelegateDeclarationSyntax>())
            {
                yield return (string.Empty, globalDelegate.Identifier.GetLocation());
            }

            foreach (var declaration in root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>())
            {
                var hasTypes = declaration.Members.Any(member => member is BaseTypeDeclarationSyntax || member is DelegateDeclarationSyntax);
                if (hasTypes)
                {
                    yield return (GetFullName(declaration), declaration.Name.GetLocation());
                }
            }
        }

        /// <summary> 入れ子の名前空間宣言を外側から連結した完全名を返す </summary>
        private static string GetFullName(BaseNamespaceDeclarationSyntax declaration)
        {
            var names = declaration.AncestorsAndSelf()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Select(item => item.Name.ToString())
                .Reverse();
            return string.Join(".", names);
        }

        /// <summary> パスの Assets フォルダより下のフォルダ名を返す。Assets が無ければ空 </summary>
        private static IReadOnlyList<string> GetFoldersUnderAssets(string filePath)
        {
            var segments = (filePath ?? string.Empty).Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var assetsIndex = Array.LastIndexOf(segments, AssetsFolder);
            if (assetsIndex < 0)
            {
                return Array.Empty<string>();
            }
            var fileNameIndex = segments.Length - 1;
            return segments.Skip(assetsIndex + 1).Take(fileNameIndex - assetsIndex - 1).ToArray();
        }
    }
}
