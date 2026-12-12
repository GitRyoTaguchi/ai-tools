using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AITools.Analyzers.MagicNumbers
{
    /// <summary> const・readonly・属性・enum 値・既定引数の外に直接書かれた数値リテラルを候補として挙げる </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class MagicNumberAnalyzer : DiagnosticAnalyzer
    {
        /// <summary> 直接書いてよい数値（カンマ区切り） </summary>
        public const string AllowedKey = "ai_tools.magic_number.allowed";

        /// <summary> allowed が無いときに許す数値 </summary>
        private static readonly IReadOnlyList<string> DefaultAllowed = new[] { "0", "1", "-1" };

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Descriptors.MagicNumber);

        /// <summary> 数値リテラルごとに解析を登録する </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSyntaxNodeAction(AnalyzeLiteral, SyntaxKind.NumericLiteralExpression);
        }

        /// <summary> 許可されていない数値が定数の外にあれば報告する </summary>
        private static void AnalyzeLiteral(SyntaxNodeAnalysisContext context)
        {
            var tree = context.Node.SyntaxTree;
            if (!RuleOptions.IsEnabled(context.Options, tree))
            {
                return;
            }

            var literal = (LiteralExpressionSyntax)context.Node;
            var isNegative = literal.Parent.IsKind(SyntaxKind.UnaryMinusExpression);
            var target = isNegative ? literal.Parent : literal;
            if (IsInDefinitionContext(target))
            {
                return;
            }

            var value = Convert.ToDouble(literal.Token.Value, CultureInfo.InvariantCulture) * (isNegative ? -1 : 1);
            var allowed = RuleOptions.GetList(context.Options, tree, AllowedKey, DefaultAllowed)
                .Select(text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN);
            if (allowed.Contains(value))
            {
                return;
            }
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.MagicNumber, target.GetLocation(), target.ToString()));
        }

        /// <summary> 値に名前を付ける場所（const・readonly 初期化子・属性・enum 値・既定引数）の中かを返す </summary>
        private static bool IsInDefinitionContext(SyntaxNode node)
        {
            foreach (var ancestor in node.Ancestors())
            {
                switch (ancestor)
                {
                    case AttributeArgumentSyntax _:
                    case EnumMemberDeclarationSyntax _:
                        return true;
                    case EqualsValueClauseSyntax equalsValue when equalsValue.Parent is ParameterSyntax:
                        return true;
                    case FieldDeclarationSyntax field:
                        return field.Modifiers.Any(SyntaxKind.ConstKeyword) || field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword);
                    case LocalDeclarationStatementSyntax local:
                        return local.IsConst;
                    case MemberDeclarationSyntax _:
                        return false;
                }
            }
            return false;
        }
    }
}
