using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace AITools.Analyzers.Tests
{
    /// <summary> .editorconfig とファイルパスを指定してアナライザを実行し、{|ID:...|} のマークアップと診断を突き合わせる </summary>
    internal static class AnalyzerVerifier<TAnalyzer> where TAnalyzer : DiagnosticAnalyzer, new()
    {
        /// <summary> 機能フォルダ Sample の Runtime コードとして扱うパス </summary>
        public const string DefaultPath = "/0/Assets/Scripts/Runtime/Sample/Sample.cs";

        /// <summary> 既定のパスで、Unity と同じくドキュメントコメントを解析しないモードで検証する </summary>
        public static Task VerifyAsync(string source, string options = "")
        {
            return VerifyAsync(DefaultPath, source, options, DocumentationMode.None);
        }

        /// <summary> パス・オプション・ドキュメントコメントの解析モードを指定して検証する。options は [*.cs] セクションに追記される </summary>
        public static Task VerifyAsync(string path, string source, string options, DocumentationMode documentationMode)
        {
            var test = new CSharpAnalyzerTest<TAnalyzer, DefaultVerifier>
            {
                ReferenceAssemblies = ReferenceAssemblies.NetStandard.NetStandard20,
            };
            test.TestState.Sources.Add((path, source));
            test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", "root = true\n\n[*.cs]\nai_tools.enabled = true\n" + options));
            test.SolutionTransforms.Add((solution, projectId) =>
            {
                var parseOptions = (CSharpParseOptions)solution.GetProject(projectId).ParseOptions;
                return solution.WithProjectParseOptions(projectId, parseOptions.WithDocumentationMode(documentationMode));
            });
            return test.RunAsync();
        }

        /// <summary> ai_tools.enabled を書かない（解析対象外の）ファイルとして検証する </summary>
        public static Task VerifyDisabledAsync(string source)
        {
            var test = new CSharpAnalyzerTest<TAnalyzer, DefaultVerifier>
            {
                ReferenceAssemblies = ReferenceAssemblies.NetStandard.NetStandard20,
            };
            test.TestState.Sources.Add((DefaultPath, source));
            return test.RunAsync();
        }
    }
}
