using System.Collections.Immutable;
using System.Linq;
using AITools.Analyzers.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace AITools.Analyzers.NullChecks
{
    /// <summary> [SerializeField] のフィールドを null と比べている箇所を候補として挙げる。任意参照かどうかは AI が判断する </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class SerializeFieldNullCheckAnalyzer : DiagnosticAnalyzer
    {
        /// <summary> 属性クラスの名前。テストで UnityEngine を参照しなくて済むよう名前だけで判定する </summary>
        private const string SerializeFieldAttributeName = "SerializeField";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Descriptors.SerializeFieldNullCheck);

        /// <summary> null と比べる書き方ごとに解析を登録する </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterOperationAction(AnalyzeBinary, OperationKind.Binary);
            context.RegisterOperationAction(AnalyzeIsPattern, OperationKind.IsPattern);
            context.RegisterOperationAction(AnalyzeConditionalAccess, OperationKind.ConditionalAccess);
            context.RegisterOperationAction(AnalyzeCoalesce, OperationKind.Coalesce);
            context.RegisterOperationAction(AnalyzeImplicitBoolConversion, OperationKind.Conversion);
        }

        /// <summary> field == null・field != null の比較を調べる </summary>
        private static void AnalyzeBinary(OperationAnalysisContext context)
        {
            var binary = (IBinaryOperation)context.Operation;
            if (binary.OperatorKind != BinaryOperatorKind.Equals && binary.OperatorKind != BinaryOperatorKind.NotEquals)
            {
                return;
            }
            if (IsNullLiteral(binary.RightOperand))
            {
                Report(context, binary.LeftOperand);
            }
            else if (IsNullLiteral(binary.LeftOperand))
            {
                Report(context, binary.RightOperand);
            }
        }

        /// <summary> field is null・field is not null のパターンを調べる </summary>
        private static void AnalyzeIsPattern(OperationAnalysisContext context)
        {
            var isPattern = (IIsPatternOperation)context.Operation;
            var pattern = isPattern.Pattern is INegatedPatternOperation negated ? negated.Pattern : isPattern.Pattern;
            if (pattern is IConstantPatternOperation constant && IsNullLiteral(constant.Value))
            {
                Report(context, isPattern.Value);
            }
        }

        /// <summary> field?.Member の null 条件アクセスを調べる </summary>
        private static void AnalyzeConditionalAccess(OperationAnalysisContext context)
        {
            Report(context, ((IConditionalAccessOperation)context.Operation).Operation);
        }

        /// <summary> field ?? other の null 合体を調べる </summary>
        private static void AnalyzeCoalesce(OperationAnalysisContext context)
        {
            Report(context, ((ICoalesceOperation)context.Operation).Value);
        }

        /// <summary> if (field) のような UnityEngine.Object の暗黙 bool 変換を調べる </summary>
        private static void AnalyzeImplicitBoolConversion(OperationAnalysisContext context)
        {
            var conversion = (IConversionOperation)context.Operation;
            if (conversion.OperatorMethod != null
                && conversion.OperatorMethod.Name == "op_Implicit"
                && conversion.Type?.SpecialType == SpecialType.System_Boolean)
            {
                Report(context, conversion.Operand);
            }
        }

        /// <summary> 比べている相手が [SerializeField] のフィールドなら報告する </summary>
        private static void Report(OperationAnalysisContext context, IOperation operand)
        {
            if (!RuleOptions.IsEnabled(context.Options, context.Operation.Syntax.SyntaxTree))
            {
                return;
            }
            if (Unwrap(operand) is IFieldReferenceOperation fieldReference && HasSerializeField(fieldReference.Field))
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.SerializeFieldNullCheck, context.Operation.Syntax.GetLocation(), fieldReference.Field.Name));
            }
        }

        /// <summary> 暗黙の型変換を剥がす </summary>
        private static IOperation Unwrap(IOperation operation)
        {
            while (operation is IConversionOperation conversion && conversion.IsImplicit)
            {
                operation = conversion.Operand;
            }
            return operation;
        }

        /// <summary> null リテラル（暗黙変換を含む）かを返す </summary>
        private static bool IsNullLiteral(IOperation operation)
        {
            var value = Unwrap(operation);
            return value is ILiteralOperation && value.ConstantValue.HasValue && value.ConstantValue.Value == null;
        }

        /// <summary> フィールドに SerializeField 属性が付いているかを返す </summary>
        private static bool HasSerializeField(IFieldSymbol field)
        {
            return field.GetAttributes().Any(attribute =>
                attribute.AttributeClass?.Name == SerializeFieldAttributeName
                || attribute.AttributeClass?.Name == SerializeFieldAttributeName + "Attribute");
        }
    }
}
