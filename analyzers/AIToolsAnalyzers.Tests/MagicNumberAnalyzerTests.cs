using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;
using Verifier = AITools.Analyzers.Tests.AnalyzerVerifier<AITools.Analyzers.MagicNumbers.MagicNumberAnalyzer>;

namespace AITools.Analyzers.Tests
{
    /// <summary> 名前の付いていない数値リテラルを候補として挙げることを確かめる </summary>
    public class MagicNumberAnalyzerTests
    {
        /// <summary> 処理の中の 0・1・-1 以外の数値を報告する </summary>
        [Fact]
        public async Task 処理中の数値を報告する()
        {
            const string source = @"
public class Sample
{
    private float speed = {|AIT7001:2.5f|};

    public int Run(int value)
    {
        var a = value * {|AIT7001:60|};
        var b = value - 1 + 0;
        var c = {|AIT7001:-5|};
        return a + b + c - 1;
    }
}";
            await Verifier.VerifyAsync(source);
        }

        /// <summary> const・readonly・属性・enum 値・既定引数の中は名前が付いているので対象外 </summary>
        [Fact]
        public async Task 定数の定義は報告しない()
        {
            const string source = @"
[System.AttributeUsage(System.AttributeTargets.All)]
public class RangeAttribute : System.Attribute { public RangeAttribute(int min, int max) { } }
public enum Kind { A = 10, B = 20 }
public class Sample
{
    private const int Max = 100;
    private static readonly int[] Steps = { 2, 4, 8 };
    [Range(5, 10)] public int Value;

    public int Run(int value = 30)
    {
        const int local = 50;
        return value + local;
    }
}";
            await Verifier.VerifyAsync(source);
        }

        /// <summary> allowed で許す数値を変えられる </summary>
        [Fact]
        public async Task 許可する数値を設定できる()
        {
            const string source = @"
public class Sample
{
    public int Run(int value) => value * 2 + {|AIT7001:3|};
}";
            await Verifier.VerifyAsync(Verifier.DefaultPath, source, "ai_tools.magic_number.allowed = 0,1,2\n", DocumentationMode.None);
        }
    }
}
