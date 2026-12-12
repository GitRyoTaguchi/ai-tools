using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;
using Verifier = AITools.Analyzers.Tests.AnalyzerVerifier<AITools.Analyzers.BannedApi.BannedApiAnalyzer>;

namespace AITools.Analyzers.Tests
{
    /// <summary> 禁止 API の一覧（メンバー単位・型単位）による検出を確かめる </summary>
    public class BannedApiAnalyzerTests
    {
        /// <summary> UnityEngine.Debug の代わりに使う最小の定義 </summary>
        private const string DebugStub = @"
namespace UnityEngine
{
    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
    }
}
namespace Legacy
{
    public class OldTimer
    {
        public static int Now => 0;
    }
}";

        /// <summary> メンバー指定はそのメンバーだけ、型指定はその型のすべてのメンバーと生成を報告する </summary>
        [Fact]
        public async Task 禁止したメンバーと型を報告する()
        {
            const string source = @"
public class Sample
{
    public void Run()
    {
        {|AIT5001:UnityEngine.Debug.Log(""a"")|};
        UnityEngine.Debug.LogWarning(""b"");
        var now = {|AIT5001:Legacy.OldTimer.Now|};
        var timer = {|AIT5001:new Legacy.OldTimer()|};
    }
}" + DebugStub;
            const string options = "ai_tools.banned_api.symbols = UnityEngine.Debug.Log=共通ロガーを使う|Legacy.OldTimer\n";
            await Verifier.VerifyAsync(Verifier.DefaultPath, source, options, DocumentationMode.None);
        }

        /// <summary> 一覧が無ければ何も報告しない </summary>
        [Fact]
        public async Task 一覧が無ければ報告しない()
        {
            const string source = @"
public class Sample
{
    public void Run() => UnityEngine.Debug.Log(""a"");
}" + DebugStub;
            await Verifier.VerifyAsync(source);
        }
    }
}
