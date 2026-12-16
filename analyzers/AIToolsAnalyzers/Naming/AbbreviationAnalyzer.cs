using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AITools.Analyzers.Naming
{
    /// <summary> 宣言した名前に禁止略語の単語が含まれていれば候補として挙げる。一覧にない略語は AI が見る </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class AbbreviationAnalyzer : DiagnosticAnalyzer
    {
        /// <summary> 禁止略語（カンマ区切り、大文字小文字は区別しない）。未指定なら判定しない </summary>
        public const string BannedWordsKey = "ai_tools.naming.banned_words";

        /// <summary> 名前を単語に分ける（PascalCase・camelCase・連続大文字・数字） </summary>
        private static readonly Regex WordPattern = new Regex(@"[A-Z]?[a-z]+|[A-Z]+(?![a-z])|\d+", RegexOptions.Compiled);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Descriptors.BannedAbbreviation);

        /// <summary> 名前を持つ宣言ごとに解析を登録する </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSyntaxNodeAction(
                AnalyzeDeclaration,
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.InterfaceDeclaration,
                SyntaxKind.EnumDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration,
                SyntaxKind.DelegateDeclaration,
                SyntaxKind.EnumMemberDeclaration,
                SyntaxKind.MethodDeclaration,
                SyntaxKind.PropertyDeclaration,
                SyntaxKind.EventDeclaration,
                SyntaxKind.VariableDeclarator,
                SyntaxKind.Parameter,
                SyntaxKind.LocalFunctionStatement,
                SyntaxKind.ForEachStatement,
                SyntaxKind.SingleVariableDesignation,
                SyntaxKind.CatchDeclaration);
        }

        /// <summary> 宣言の名前を単語に分けて、禁止略語と一致するものを報告する </summary>
        private static void AnalyzeDeclaration(SyntaxNodeAnalysisContext context)
        {
            var tree = context.Node.SyntaxTree;
            if (!RuleOptions.IsEnabled(context.Options, tree) || IsNameFixedByBase(context.Node))
            {
                return;
            }
            var bannedWords = RuleOptions.GetList(context.Options, tree, BannedWordsKey, Array.Empty<string>());
            if (bannedWords.Count == 0)
            {
                return;
            }

            var identifier = GetIdentifier(context.Node);
            if (identifier.IsKind(SyntaxKind.None) || identifier.ValueText.Length == 0)
            {
                return;
            }
            var banned = new HashSet<string>(bannedWords, StringComparer.OrdinalIgnoreCase);
            var word = WordPattern.Matches(identifier.ValueText).Cast<Match>().Select(match => match.Value).FirstOrDefault(banned.Contains);
            if (word != null)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.BannedAbbreviation, identifier.GetLocation(), identifier.ValueText, word));
            }
        }

        /// <summary> override や明示的インターフェース実装のように、名前を基底側が決めているかを返す </summary>
        private static bool IsNameFixedByBase(SyntaxNode node)
        {
            var member = node is ParameterSyntax ? node.Parent?.Parent : node;
            switch (member)
            {
                case MethodDeclarationSyntax method:
                    return method.Modifiers.Any(SyntaxKind.OverrideKeyword) || method.ExplicitInterfaceSpecifier != null;
                case PropertyDeclarationSyntax property:
                    return property.Modifiers.Any(SyntaxKind.OverrideKeyword) || property.ExplicitInterfaceSpecifier != null;
                default:
                    return false;
            }
        }

        /// <summary> 宣言の名前のトークンを返す。名前が無い宣言なら default </summary>
        private static SyntaxToken GetIdentifier(SyntaxNode node)
        {
            switch (node)
            {
                case BaseTypeDeclarationSyntax type:
                    return type.Identifier;
                case DelegateDeclarationSyntax @delegate:
                    return @delegate.Identifier;
                case EnumMemberDeclarationSyntax enumMember:
                    return enumMember.Identifier;
                case MethodDeclarationSyntax method:
                    return method.Identifier;
                case PropertyDeclarationSyntax property:
                    return property.Identifier;
                case EventDeclarationSyntax @event:
                    return @event.Identifier;
                case VariableDeclaratorSyntax variable:
                    return variable.Identifier;
                case ParameterSyntax parameter:
                    return parameter.Identifier;
                case LocalFunctionStatementSyntax localFunction:
                    return localFunction.Identifier;
                case ForEachStatementSyntax forEach:
                    return forEach.Identifier;
                case SingleVariableDesignationSyntax designation:
                    return designation.Identifier;
                case CatchDeclarationSyntax @catch:
                    return @catch.Identifier;
                default:
                    return default;
            }
        }
    }
}
