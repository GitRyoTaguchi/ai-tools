using System.Collections.Immutable;
using System.Threading;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AITools.Analyzers.UnusedCode
{
    /// <summary> コンパイラが不要と判定した using（CS8019）を、Unity の Console にも出るよう報告し直す </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class UnusedUsingAnalyzer : DiagnosticAnalyzer
    {
        /// <summary> コンパイラの「不要な using」診断 </summary>
        private const string UnnecessaryUsingCompilerId = "CS8019";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Descriptors.UnusedUsing);

        /// <summary> ファイルの意味解析の完了ごとに解析を登録する </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSemanticModelAction(AnalyzeSemanticModel);
        }

        /// <summary> CS8019 を同じ位置の AIT9001 として報告する </summary>
        private static void AnalyzeSemanticModel(SemanticModelAnalysisContext context)
        {
            var tree = context.SemanticModel.SyntaxTree;
            if (!RuleOptions.IsEnabled(context.Options, tree))
            {
                return;
            }

            var model = GetModelWithDocumentationComments(context.SemanticModel, context.CancellationToken);
            var root = model.SyntaxTree.GetRoot(context.CancellationToken);
            // CS8019 は既定で非表示のため、Unity の Console にも VSCode にも出ない
            foreach (var diagnostic in model.GetDiagnostics(cancellationToken: context.CancellationToken))
            {
                if (diagnostic.Id != UnnecessaryUsingCompilerId)
                {
                    continue;
                }
                var span = diagnostic.Location.SourceSpan;
                var node = root.FindNode(span);
                var name = node is UsingDirectiveSyntax usingDirective ? usingDirective.Name?.ToString() : node.ToString();
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.UnusedUsing, Location.Create(tree, span), name));
            }
        }

        /// <summary> ドキュメントコメントを解析した状態の意味モデルを返す。元から解析済みならそのまま返す </summary>
        private static SemanticModel GetModelWithDocumentationComments(SemanticModel model, CancellationToken cancellationToken)
        {
            var tree = model.SyntaxTree;
            var parseOptions = (CSharpParseOptions)tree.Options;
            if (parseOptions.DocumentationMode != DocumentationMode.None)
            {
                return model;
            }

            // Unity は /doc なしでコンパイルするので、そのままでは CS8019 が出ない。cref で使う using を誤検出しないよう構文から解析し直す
            var reparsed = CSharpSyntaxTree.ParseText(
                tree.GetText(cancellationToken),
                parseOptions.WithDocumentationMode(DocumentationMode.Parse),
                tree.FilePath,
                cancellationToken: cancellationToken);
#pragma warning disable RS1030 // 差し替えたコンパイルの意味モデルが必要で、context から取る手段がない
            return model.Compilation.ReplaceSyntaxTree(tree, reparsed).GetSemanticModel(reparsed);
#pragma warning restore RS1030
        }
    }
}
