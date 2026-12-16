using Microsoft.CodeAnalysis;

namespace AITools.Analyzers.Common
{
    /// <summary> 全ルールの診断定義。重大度の既定値は、静的判定が Warning、候補（AI が採否を決める）が Info </summary>
    internal static class Descriptors
    {
        /// <summary> 診断のカテゴリ名 </summary>
        private const string Category = "AITools";

        public static readonly DiagnosticDescriptor SummaryMissing = Create(
            "AIT1001", "summary がない", "{0} '{1}' に /// <summary> がない", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor SummaryFormat = Create(
            "AIT1002", "summary は1行・日本語で書く", "'{0}' の summary: {1}", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor DescriptionByLineComment = Create(
            "AIT1003", "関数・型の説明を // で書かない", "'{0}' の説明が // コメントになっている。/// <summary> にする", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor RootNamespace = Create(
            "AIT2001", "ルート名前空間に従う", "名前空間 '{0}' がルート名前空間 '{1}' で始まっていない", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor FeatureNamespace = Create(
            "AIT2002", "名前空間を機能フォルダと一致させる", "名前空間 '{0}' が機能フォルダ '{1}' と一致しない（期待: '{2}'）", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor EditorNamespace = Create(
            "AIT2003", "Editor コードは <Root>.Editor.<機能> にする", "名前空間 '{0}': {1}", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor IgnoredFolderInNamespace = Create(
            "AIT2004", "Runtime / Editor などのフォルダ名を名前空間に含めない", "名前空間 '{0}' にフォルダ名 '{1}' が含まれている", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor GeneratedNamespace = Create(
            "AIT2005", "自動生成コードの名前空間は末尾を Generated にする", "自動生成コードの名前空間 '{0}' の末尾が '{1}' ではない", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor MemberOrder = Create(
            "AIT3001", "フィールド・プロパティはメソッドより前に置く", "'{0}' がメソッド '{1}' より後ろにある。フィールド・プロパティは型の先頭にまとめる", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor SerializeFieldNullCheck = Create(
            "AIT4001", "[SerializeField] に Null チェックを書かない（候補）", "[SerializeField] のフィールド '{0}' を null と比較している。任意参照でなければ不要", DiagnosticSeverity.Info);

        public static readonly DiagnosticDescriptor BannedApi = Create(
            "AIT5001", "禁止 API を使わない", "'{0}' は使用禁止: {1}", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor BannedAbbreviation = Create(
            "AIT6001", "省略形・略語を避ける（候補）", "'{0}' に略語 '{1}' が含まれている。意図が伝わる名前にする", DiagnosticSeverity.Info);

        public static readonly DiagnosticDescriptor MagicNumber = Create(
            "AIT7001", "マジックナンバーを避ける（候補）", "数値 {0} が直接書かれている。変更しうる値なら const・設定値にする", DiagnosticSeverity.Info);

        public static readonly DiagnosticDescriptor MethodTooLong = Create(
            "AIT8001", "関数を長くしすぎない", "'{0}' が {1} 行ある（上限 {2} 行）", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor NestingTooDeep = Create(
            "AIT8002", "ネストを深くしすぎない", "'{0}' のネストが {1} 段ある（上限 {2} 段）", DiagnosticSeverity.Warning);

        public static readonly DiagnosticDescriptor UnusedUsing = Create(
            "AIT9001", "未使用の using（削除前にユーザーに確認）", "using '{0}' は使われていない", DiagnosticSeverity.Info);

        public static readonly DiagnosticDescriptor UnusedPrivateMember = Create(
            "AIT9002", "未使用の private メンバー（候補。削除前にユーザーに確認）", "private メンバー '{0}' は型の中で参照されていない", DiagnosticSeverity.Info);

        /// <summary> カテゴリと既定の有効化を揃えて診断定義を作る </summary>
        private static DiagnosticDescriptor Create(string id, string title, string messageFormat, DiagnosticSeverity severity)
        {
            return new DiagnosticDescriptor(id, title, messageFormat, Category, severity, isEnabledByDefault: true);
        }
    }
}
