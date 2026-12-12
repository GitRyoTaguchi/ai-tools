using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;
using UnusedMemberVerifier = AITools.Analyzers.Tests.AnalyzerVerifier<AITools.Analyzers.UnusedCode.UnusedPrivateMemberAnalyzer>;
using UnusedUsingVerifier = AITools.Analyzers.Tests.AnalyzerVerifier<AITools.Analyzers.UnusedCode.UnusedUsingAnalyzer>;

namespace AITools.Analyzers.Tests
{
    /// <summary> 未使用の using と private メンバーの検出を確かめる </summary>
    public class UnusedCodeAnalyzerTests
    {
        /// <summary> ドキュメントコメントの解析モードに関係なく、使われていない using を報告する </summary>
        [Theory]
        [InlineData(DocumentationMode.None)]
        [InlineData(DocumentationMode.Diagnose)]
        public async Task 未使用のusingを報告する(DocumentationMode mode)
        {
            const string source = @"
{|AIT9001:using System.Text;|}
using System.Collections.Generic;
public class Sample
{
    public List<int> Values = new List<int>();
}";
            await UnusedUsingVerifier.VerifyAsync(UnusedUsingVerifier.DefaultPath, source, string.Empty, mode);
        }

        /// <summary> Unity と同じくドキュメントコメントを解析しないモードでも、cref だけで使う using は報告しない </summary>
        [Fact]
        public async Task crefで使うusingは報告しない()
        {
            const string source = @"
using System.Text;
/// <summary> <see cref=""StringBuilder""/> の説明 </summary>
public class Sample
{
}";
            await UnusedUsingVerifier.VerifyAsync(source);
        }

        /// <summary> 参照の無い private のフィールド・メソッド・プロパティを報告する </summary>
        [Fact]
        public async Task 未使用のprivateメンバーを報告する()
        {
            const string source = @"
public class Sample
{
    private int used;
    private int {|AIT9002:unused|};
    private int {|AIT9002:UnusedProperty|} => 0;

    public int Run() => used + Helper() + Nested.Value;

    private int Helper() => 0;

    private void {|AIT9002:Unused|}() { }

    private static class Nested
    {
        public const int Value = 0;
        private static int {|AIT9002:hidden|};
    }
}";
            await UnusedMemberVerifier.VerifyAsync(source);
        }

        /// <summary> 属性付き・Unity のメッセージ関数・partial 型は、外から使われうるので対象外 </summary>
        [Fact]
        public async Task 外から使われうるメンバーは報告しない()
        {
            const string source = @"
public class Behaviour { }
public class Sample : Behaviour
{
    [System.NonSerialized] private int marked;

    private void Awake() { }
    private void OnDestroy() { }
}
public partial class PartialSample
{
    private int maybeUsedElsewhere;
}";
            await UnusedMemberVerifier.VerifyAsync(source);
        }
    }
}
