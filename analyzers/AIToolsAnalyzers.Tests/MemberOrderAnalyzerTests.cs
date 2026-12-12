using System.Threading.Tasks;
using Xunit;
using Verifier = AITools.Analyzers.Tests.AnalyzerVerifier<AITools.Analyzers.Ordering.MemberOrderAnalyzer>;

namespace AITools.Analyzers.Tests
{
    /// <summary> フィールド・プロパティがメソッドより前にあるかの判定を確かめる </summary>
    public class MemberOrderAnalyzerTests
    {
        /// <summary> データメンバーが先頭にまとまっていれば、入れ子の型がどこにあってもよい </summary>
        [Fact]
        public async Task 先頭にまとまっていれば報告しない()
        {
            const string source = @"
public class Sample
{
    private int count;
    public int Count => count;
    public event System.Action Changed;

    public Sample() { }

    private class Nested { }

    public void Run() { }
}";
            await Verifier.VerifyAsync(source);
        }

        /// <summary> メソッドやコンストラクタの後ろのフィールド・プロパティ・イベント・インデクサーを報告する </summary>
        [Fact]
        public async Task メソッドより後ろのデータメンバーを報告する()
        {
            const string source = @"
public class Sample
{
    public Sample() { }

    private int {|AIT3001:count|};

    public void Run() { }

    public int {|AIT3001:Count|} => count;

    public event System.Action {|AIT3001:Changed|};

    public int {|AIT3001:this|}[int index] => index;
}";
            await Verifier.VerifyAsync(source);
        }
    }
}
