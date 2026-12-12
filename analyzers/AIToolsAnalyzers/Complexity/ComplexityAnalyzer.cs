using System.Collections.Immutable;
using System.Linq;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AITools.Analyzers.Complexity
{
    /// <summary> 関数の行数とネストの深さがしきい値を超えていないかを判定する。ローカル関数は別の関数として数える </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class ComplexityAnalyzer : DiagnosticAnalyzer
    {
        /// <summary> 本体の行数の上限（中括弧を含む） </summary>
        public const string MaxLinesKey = "ai_tools.complexity.max_lines";

        /// <summary> 制御構文のネストの上限 </summary>
        public const string MaxNestingKey = "ai_tools.complexity.max_nesting";

        /// <summary> max_lines が無いときの上限 </summary>
        private const int DefaultMaxLines = 80;

        /// <summary> max_nesting が無いときの上限 </summary>
        private const int DefaultMaxNesting = 4;

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Descriptors.MethodTooLong, Descriptors.NestingTooDeep);

        /// <summary> 本体を持つ関数の宣言ごとに解析を登録する </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSyntaxNodeAction(
                AnalyzeFunction,
                SyntaxKind.MethodDeclaration,
                SyntaxKind.ConstructorDeclaration,
                SyntaxKind.LocalFunctionStatement,
                SyntaxKind.OperatorDeclaration,
                SyntaxKind.GetAccessorDeclaration,
                SyntaxKind.SetAccessorDeclaration,
                SyntaxKind.InitAccessorDeclaration);
        }

        /// <summary> 1つの関数の行数とネストを測って、上限を超えていれば報告する </summary>
        private static void AnalyzeFunction(SyntaxNodeAnalysisContext context)
        {
            var tree = context.Node.SyntaxTree;
            if (!RuleOptions.IsEnabled(context.Options, tree))
            {
                return;
            }
            var body = GetBody(context.Node);
            if (body == null)
            {
                return;
            }

            var (name, location) = GetNameAndLocation(context.Node);
            var maxLines = RuleOptions.GetInt(context.Options, tree, MaxLinesKey, DefaultMaxLines);
            var lines = CountLines(body);
            if (lines > maxLines)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.MethodTooLong, location, name, lines, maxLines));
            }

            var maxNesting = RuleOptions.GetInt(context.Options, tree, MaxNestingKey, DefaultMaxNesting);
            var nesting = MeasureNesting(body, 0);
            if (nesting > maxNesting)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.NestingTooDeep, location, name, nesting, maxNesting));
            }
        }

        /// <summary> 関数の本体（ブロックか式）を返す。本体が無ければ null </summary>
        private static SyntaxNode GetBody(SyntaxNode node)
        {
            switch (node)
            {
                case BaseMethodDeclarationSyntax method:
                    return (SyntaxNode)method.Body ?? method.ExpressionBody;
                case LocalFunctionStatementSyntax localFunction:
                    return (SyntaxNode)localFunction.Body ?? localFunction.ExpressionBody;
                case AccessorDeclarationSyntax accessor:
                    return (SyntaxNode)accessor.Body ?? accessor.ExpressionBody;
                default:
                    return null;
            }
        }

        /// <summary> メッセージ用の名前と報告位置を返す </summary>
        private static (string Name, Location Location) GetNameAndLocation(SyntaxNode node)
        {
            switch (node)
            {
                case MethodDeclarationSyntax method:
                    return (method.Identifier.ValueText, method.Identifier.GetLocation());
                case ConstructorDeclarationSyntax constructor:
                    return (constructor.Identifier.ValueText, constructor.Identifier.GetLocation());
                case LocalFunctionStatementSyntax localFunction:
                    return (localFunction.Identifier.ValueText, localFunction.Identifier.GetLocation());
                case OperatorDeclarationSyntax @operator:
                    return ("operator " + @operator.OperatorToken.ValueText, @operator.OperatorToken.GetLocation());
                case AccessorDeclarationSyntax accessor:
                    var owner = accessor.Parent?.Parent is PropertyDeclarationSyntax property ? property.Identifier.ValueText : "this[]";
                    return (owner + "." + accessor.Keyword.ValueText, accessor.Keyword.GetLocation());
                default:
                    return (node.Kind().ToString(), node.GetLocation());
            }
        }

        /// <summary> 本体の行数から、中にあるローカル関数の行数を引いた値を返す </summary>
        private static int CountLines(SyntaxNode body)
        {
            var total = LineCount(body);
            var localFunctions = body.DescendantNodes(descendIntoChildren: node => node == body || !node.IsKind(SyntaxKind.LocalFunctionStatement))
                .OfType<LocalFunctionStatementSyntax>();
            return total - localFunctions.Sum(LineCount);
        }

        /// <summary> ノードが占める行数を返す </summary>
        private static int LineCount(SyntaxNode node)
        {
            var span = node.GetLocation().GetLineSpan();
            return span.EndLinePosition.Line - span.StartLinePosition.Line + 1;
        }

        /// <summary> 制御構文の最大の入れ子の深さを返す。else if は同じ深さとして数え、ローカル関数の中は数えない </summary>
        private static int MeasureNesting(SyntaxNode node, int depth)
        {
            var max = depth;
            foreach (var child in node.ChildNodes())
            {
                if (child.IsKind(SyntaxKind.LocalFunctionStatement))
                {
                    continue;
                }
                var childDepth = IsNestingStatement(child) ? depth + 1 : depth;
                var measured = MeasureNesting(child, childDepth);
                if (measured > max)
                {
                    max = measured;
                }
            }
            return max;
        }

        /// <summary> ネストを1段深くする文かを返す </summary>
        private static bool IsNestingStatement(SyntaxNode node)
        {
            switch (node.Kind())
            {
                case SyntaxKind.IfStatement:
                    return !node.Parent.IsKind(SyntaxKind.ElseClause);
                case SyntaxKind.ForStatement:
                case SyntaxKind.ForEachStatement:
                case SyntaxKind.ForEachVariableStatement:
                case SyntaxKind.WhileStatement:
                case SyntaxKind.DoStatement:
                case SyntaxKind.SwitchStatement:
                case SyntaxKind.TryStatement:
                case SyntaxKind.LockStatement:
                case SyntaxKind.UsingStatement:
                case SyntaxKind.FixedStatement:
                case SyntaxKind.CheckedStatement:
                case SyntaxKind.UncheckedStatement:
                case SyntaxKind.UnsafeStatement:
                    return true;
                default:
                    return false;
            }
        }
    }
}
