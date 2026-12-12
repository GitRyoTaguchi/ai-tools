using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AITools.Analyzers.UnusedCode
{
    /// <summary> 型の中で一度も参照されない private メンバーを候補として挙げる。partial 型と Unity のメッセージ関数は対象外 </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class UnusedPrivateMemberAnalyzer : DiagnosticAnalyzer
    {
        /// <summary> Unity が名前で呼ぶため参照が無くても使われている関数（On で始まるものは別に判定する） </summary>
        private static readonly HashSet<string> UnityMessageNames = new HashSet<string>
        {
            "Awake", "Start", "Update", "FixedUpdate", "LateUpdate", "Reset",
        };

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Descriptors.UnusedPrivateMember);

        /// <summary> 一番外側の型の宣言ごとに解析を登録する </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSyntaxNodeAction(
                AnalyzeType,
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration);
        }

        /// <summary> private メンバーを集め、型の中の参照で使われたものを除いて報告する </summary>
        private static void AnalyzeType(SyntaxNodeAnalysisContext context)
        {
            var type = (TypeDeclarationSyntax)context.Node;
            // 入れ子の型の private メンバーは外側の型からも使えるので、一番外側の型でまとめて調べる
            if (type.Parent is TypeDeclarationSyntax || !RuleOptions.IsEnabled(context.Options, type.SyntaxTree))
            {
                return;
            }
            if (type.DescendantNodesAndSelf().OfType<TypeDeclarationSyntax>().Any(item => item.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                return;
            }

            var model = context.SemanticModel;
            var candidates = new Dictionary<ISymbol, SyntaxToken>(SymbolEqualityComparer.Default);
            foreach (var member in type.DescendantNodes().OfType<MemberDeclarationSyntax>())
            {
                foreach (var (symbol, identifier) in GetDeclaredSymbols(model, member, context.CancellationToken))
                {
                    if (IsCandidate(symbol))
                    {
                        candidates[symbol] = identifier;
                    }
                }
            }
            if (candidates.Count == 0)
            {
                return;
            }

            foreach (var name in type.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                var info = model.GetSymbolInfo(name, context.CancellationToken);
                foreach (var symbol in info.CandidateSymbols.Add(info.Symbol))
                {
                    if (symbol != null)
                    {
                        candidates.Remove(symbol.OriginalDefinition);
                    }
                }
            }

            foreach (var pair in candidates)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.UnusedPrivateMember, pair.Value.GetLocation(), pair.Key.Name));
            }
        }

        /// <summary> メンバー宣言が定義するシンボルと名前のトークンを返す </summary>
        private static IEnumerable<(ISymbol Symbol, SyntaxToken Identifier)> GetDeclaredSymbols(SemanticModel model, MemberDeclarationSyntax member, CancellationToken cancellationToken)
        {
            switch (member)
            {
                case BaseFieldDeclarationSyntax field:
                    foreach (var variable in field.Declaration.Variables)
                    {
                        yield return (model.GetDeclaredSymbol(variable, cancellationToken), variable.Identifier);
                    }
                    break;
                case MethodDeclarationSyntax method:
                    yield return (model.GetDeclaredSymbol(method, cancellationToken), method.Identifier);
                    break;
                case PropertyDeclarationSyntax property:
                    yield return (model.GetDeclaredSymbol(property, cancellationToken), property.Identifier);
                    break;
            }
        }

        /// <summary> 未使用の候補にしてよい private メンバーかを返す </summary>
        private static bool IsCandidate(ISymbol symbol)
        {
            if (symbol == null || symbol.DeclaredAccessibility != Accessibility.Private || symbol.IsImplicitlyDeclared)
            {
                return false;
            }
            // 属性付き（SerializeField・ContextMenu など）はエンジンやツールが使う
            if (symbol.GetAttributes().Length > 0)
            {
                return false;
            }
            if (symbol is IMethodSymbol method)
            {
                return method.MethodKind == MethodKind.Ordinary
                    && method.ExplicitInterfaceImplementations.Length == 0
                    && !IsUnityMessage(method);
            }
            return true;
        }

        /// <summary> 派生クラスにある Unity のメッセージ関数らしい名前かを返す </summary>
        private static bool IsUnityMessage(IMethodSymbol method)
        {
            var hasBaseClass = method.ContainingType.BaseType != null && method.ContainingType.BaseType.SpecialType != SpecialType.System_Object;
            return hasBaseClass && (UnityMessageNames.Contains(method.Name) || method.Name.StartsWith("On"));
        }
    }
}
