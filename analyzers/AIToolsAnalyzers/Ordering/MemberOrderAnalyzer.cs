using System.Collections.Immutable;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AITools.Analyzers.Ordering
{
    /// <summary> メソッドより後ろに置かれたフィールド・プロパティを検出する。入れ子の型の位置は問わない </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class MemberOrderAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Descriptors.MemberOrder);

        /// <summary> メンバーを持つ型の宣言ごとに解析を登録する </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSyntaxNodeAction(
                AnalyzeType,
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration,
                SyntaxKind.InterfaceDeclaration);
        }

        /// <summary> 型のメンバーを宣言順に見て、メソッドの後ろに来たデータメンバーを報告する </summary>
        private static void AnalyzeType(SyntaxNodeAnalysisContext context)
        {
            if (!RuleOptions.IsEnabled(context.Options, context.Node.SyntaxTree))
            {
                return;
            }

            string firstMethodName = null;
            foreach (var member in ((TypeDeclarationSyntax)context.Node).Members)
            {
                var methodName = GetMethodLikeName(member);
                if (methodName != null)
                {
                    firstMethodName = firstMethodName ?? methodName;
                    continue;
                }
                if (firstMethodName == null)
                {
                    continue;
                }

                var dataMember = GetDataMemberIdentifier(member);
                if (dataMember.HasValue)
                {
                    var identifier = dataMember.Value;
                    context.ReportDiagnostic(Diagnostic.Create(Descriptors.MemberOrder, identifier.GetLocation(), identifier.ValueText, firstMethodName));
                }
            }
        }

        /// <summary> メソッド類（コンストラクタ・演算子を含む）なら名前を返す。それ以外は null </summary>
        private static string GetMethodLikeName(MemberDeclarationSyntax member)
        {
            switch (member)
            {
                case MethodDeclarationSyntax method:
                    return method.Identifier.ValueText;
                case ConstructorDeclarationSyntax constructor:
                    return constructor.Identifier.ValueText;
                case DestructorDeclarationSyntax destructor:
                    return "~" + destructor.Identifier.ValueText;
                case OperatorDeclarationSyntax @operator:
                    return "operator " + @operator.OperatorToken.ValueText;
                case ConversionOperatorDeclarationSyntax conversion:
                    return "operator " + conversion.Type;
                default:
                    return null;
            }
        }

        /// <summary> フィールド・プロパティ・イベント・インデクサーなら報告位置の名前を返す </summary>
        private static SyntaxToken? GetDataMemberIdentifier(MemberDeclarationSyntax member)
        {
            switch (member)
            {
                case BaseFieldDeclarationSyntax field:
                    return field.Declaration.Variables[0].Identifier;
                case PropertyDeclarationSyntax property:
                    return property.Identifier;
                case EventDeclarationSyntax @event:
                    return @event.Identifier;
                case IndexerDeclarationSyntax indexer:
                    return indexer.ThisKeyword;
                default:
                    return null;
            }
        }
    }
}
