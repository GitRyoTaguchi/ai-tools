using System.Threading.Tasks;
using Xunit;
using Verifier = AITools.Analyzers.Tests.AnalyzerVerifier<AITools.Analyzers.NullChecks.SerializeFieldNullCheckAnalyzer>;

namespace AITools.Analyzers.Tests
{
    /// <summary> [SerializeField] のフィールドへの Null チェックを候補として挙げることを確かめる </summary>
    public class SerializeFieldNullCheckAnalyzerTests
    {
        /// <summary> UnityEngine の代わりに使う最小の定義 </summary>
        private const string UnityStub = @"
namespace UnityEngine
{
    public class SerializeField : System.Attribute { }
    public class Object
    {
        public static implicit operator bool(Object value) => value != null;
        public string name;
    }
}";

        /// <summary> null との比較・パターン・?.・??・暗黙 bool 変換を報告する </summary>
        [Fact]
        public async Task SerializeFieldのNullチェックを報告する()
        {
            const string source = @"
using UnityEngine;
public class Sample
{
    [SerializeField] private Object target;
    [SerializeField] private string label;

    public void Run()
    {
        if ({|AIT4001:target == null|}) { }
        if ({|AIT4001:null != target|}) { }
        if ({|AIT4001:label is null|}) { }
        if ({|AIT4001:label is not null|}) { }
        var name = {|AIT4001:target?.name|};
        var text = {|AIT4001:label ?? """"|};
        if ({|AIT4001:target|}) { }
    }
}" + UnityStub;
            await Verifier.VerifyAsync(source);
        }

        /// <summary> SerializeField の無いフィールドやローカル変数は対象外 </summary>
        [Fact]
        public async Task SerializeFieldでなければ報告しない()
        {
            const string source = @"
public class Sample
{
    private string label;

    public void Run(string argument)
    {
        if (label == null) { }
        if (argument is null) { }
    }
}" + UnityStub;
            await Verifier.VerifyAsync(source);
        }
    }
}
