using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace AITools.Analyzers.BannedApi
{
    /// <summary> 規約ファイルで禁止した型・メンバーの使用を検出する </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class BannedApiAnalyzer : DiagnosticAnalyzer
    {
        /// <summary> 「完全名=理由」を | で区切った一覧。理由は省略できる。.editorconfig の値に ; と # は書けない </summary>
        public const string SymbolsKey = "ai_tools.banned_api.symbols";

        /// <summary> 理由を省略したときのメッセージ </summary>
        private const string DefaultReason = "プロジェクトの規約で禁止されている";

        /// <summary> 型名をジェネリクスなしの完全名で表示する書式 </summary>
        private static readonly SymbolDisplayFormat TypeNameFormat = new SymbolDisplayFormat(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.None);

        /// <summary> 設定値ごとの解析結果。操作のたびに文字列を分解しないためのもの </summary>
        private static readonly ConcurrentDictionary<string, Dictionary<string, string>> ParsedCache = new ConcurrentDictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Descriptors.BannedApi);

        /// <summary> メンバーの使用・型の生成ごとに解析を登録する </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterOperationAction(
                AnalyzeOperation,
                OperationKind.Invocation,
                OperationKind.PropertyReference,
                OperationKind.FieldReference,
                OperationKind.EventReference,
                OperationKind.MethodReference,
                OperationKind.ObjectCreation);
        }

        /// <summary> 使われたシンボルとその型が禁止一覧にあれば報告する </summary>
        private static void AnalyzeOperation(OperationAnalysisContext context)
        {
            var tree = context.Operation.Syntax.SyntaxTree;
            if (!RuleOptions.IsEnabled(context.Options, tree))
            {
                return;
            }
            var setting = RuleOptions.GetString(context.Options, tree, SymbolsKey, null);
            if (setting == null)
            {
                return;
            }
            var banned = ParsedCache.GetOrAdd(setting, ParseBannedSymbols);

            var symbol = GetUsedSymbol(context.Operation);
            if (symbol?.ContainingType == null)
            {
                return;
            }
            var typeName = symbol.ContainingType.OriginalDefinition.ToDisplayString(TypeNameFormat);
            var memberName = typeName + "." + symbol.Name;
            if (banned.TryGetValue(memberName, out var reason))
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.BannedApi, context.Operation.Syntax.GetLocation(), memberName, reason));
            }
            else if (banned.TryGetValue(typeName, out reason))
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.BannedApi, context.Operation.Syntax.GetLocation(), typeName, reason));
            }
        }

        /// <summary> 操作が使っているメンバーを返す。対象外の操作なら null </summary>
        private static ISymbol GetUsedSymbol(IOperation operation)
        {
            switch (operation)
            {
                case IInvocationOperation invocation:
                    return invocation.TargetMethod;
                case IMemberReferenceOperation memberReference:
                    return memberReference.Member;
                case IObjectCreationOperation creation:
                    return creation.Constructor;
                default:
                    return null;
            }
        }

        /// <summary> 「完全名=理由|完全名=理由」を辞書にする </summary>
        private static Dictionary<string, string> ParseBannedSymbols(string value)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in value.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = entry.IndexOf('=');
                var symbol = (separator < 0 ? entry : entry.Substring(0, separator)).Trim();
                var reason = separator < 0 ? DefaultReason : entry.Substring(separator + 1).Trim();
                if (symbol.Length > 0)
                {
                    result[symbol] = reason.Length > 0 ? reason : DefaultReason;
                }
            }
            return result;
        }
    }
}
