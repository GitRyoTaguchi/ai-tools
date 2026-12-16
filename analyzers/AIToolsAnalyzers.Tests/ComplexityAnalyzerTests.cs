using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;
using Verifier = AITools.Analyzers.Tests.AnalyzerVerifier<AITools.Analyzers.Complexity.ComplexityAnalyzer>;

namespace AITools.Analyzers.Tests
{
    /// <summary> 関数の行数とネストの深さの判定を確かめる </summary>
    public class ComplexityAnalyzerTests
    {
        /// <summary> 行数の上限を小さくした設定 </summary>
        private const string LineOptions = "ai_tools.complexity.max_lines = 5\n";

        /// <summary> ネストの上限を小さくした設定 </summary>
        private const string NestingOptions = "ai_tools.complexity.max_nesting = 2\n";

        /// <summary> 本体が上限の行数を超えた関数を報告する。中のローカル関数の行は数えない </summary>
        [Fact]
        public async Task 長い関数を報告する()
        {
            var longBody = string.Concat(Enumerable.Repeat("        Step();\n", 4));
            var source = @"
public class Sample
{
    public void {|AIT8001:Long|}()
    {
" + longBody + @"    }

    public void WithLocalFunction()
    {
        Step();
        void {|AIT8001:Helper|}()
        {
" + longBody + @"        }
    }

    private void Step() { }
}";
            await Verifier.VerifyAsync(Verifier.DefaultPath, source, LineOptions, DocumentationMode.None);
        }

        /// <summary> 上限を超えるネストを報告する。else if は深さを増やさない </summary>
        [Fact]
        public async Task 深いネストを報告する()
        {
            const string source = @"
public class Sample
{
    public void {|AIT8002:Deep|}(int[] values)
    {
        foreach (var value in values)
        {
            if (value > 0)
            {
                while (true) { break; }
            }
        }
    }

    public void ElseIf(int value)
    {
        if (value > 0) { }
        else if (value < 0)
        {
            if (value < -1) { }
        }
        else if (value == 0) { }
    }
}";
            await Verifier.VerifyAsync(Verifier.DefaultPath, source, NestingOptions, DocumentationMode.None);
        }
    }
}
