using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;
using Verifier = AITools.Analyzers.Tests.AnalyzerVerifier<AITools.Analyzers.Naming.AbbreviationAnalyzer>;

namespace AITools.Analyzers.Tests
{
    /// <summary> 禁止略語を単語単位で検出することを確かめる </summary>
    public class AbbreviationAnalyzerTests
    {
        /// <summary> mgr・btn・tmp を禁止する設定 </summary>
        private const string Options = "ai_tools.naming.banned_words = mgr,btn,tmp\n";

        /// <summary> 型・フィールド・メソッド・引数・ローカル変数の名前の単語を判定する </summary>
        [Fact]
        public async Task 禁止略語を含む名前を報告する()
        {
            const string source = @"
public class {|AIT6001:SoundMgr|}
{
    private int {|AIT6001:_btnCount|};

    public void {|AIT6001:OnBtnClick|}(int {|AIT6001:tmpValue|})
    {
        var {|AIT6001:tmp|} = tmpValue;
        foreach (var {|AIT6001:btn|} in new int[0]) { }
    }
}";
            await Verifier.VerifyAsync(Verifier.DefaultPath, source, Options, DocumentationMode.None);
        }

        /// <summary> 単語の一部に含まれるだけ（Temperature など）や、override で名前が決まっているものは対象外 </summary>
        [Fact]
        public async Task 単語の一部やoverrideは報告しない()
        {
            const string source = @"
public abstract class BaseSample
{
    public abstract void {|AIT6001:SetTmp|}(int {|AIT6001:tmpValue|});
}
public class Sample : BaseSample
{
    private int temperature;
    public override void SetTmp(int tmpValue) { }
}";
            await Verifier.VerifyAsync(Verifier.DefaultPath, source, Options, DocumentationMode.None);
        }
    }
}
