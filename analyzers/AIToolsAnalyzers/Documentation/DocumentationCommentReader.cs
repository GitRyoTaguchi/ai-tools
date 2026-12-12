using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AITools.Analyzers.Documentation
{
    /// <summary> 宣言の直前にあるコメント行のまとまり。/// と // を分けて持つ </summary>
    internal sealed class LeadingCommentBlock
    {
        /// <summary> /// の後ろの本文（上から順） </summary>
        public List<string> DocumentationLines { get; } = new List<string>();

        /// <summary> // の後ろの本文（上から順） </summary>
        public List<string> LineComments { get; } = new List<string>();
    }

    /// <summary> 宣言の直前のコメントを、ドキュメントコメントの解析モードに関係なく文字列として読む </summary>
    internal static class DocumentationCommentReader
    {
        /// <summary> ドキュメントコメントの書き出し </summary>
        private const string DocumentationPrefix = "///";

        /// <summary> 1行コメントの書き出し </summary>
        private const string LineCommentPrefix = "//";

        /// <summary> この数だけ改行が続いたら空行があるとみなし、そこで打ち切る </summary>
        private const int BlankLineBreakCount = 2;

        /// <summary> 宣言の直前に空行を挟まず続くコメント行を集める。プリプロセッサ指令や空行で打ち切る </summary>
        public static LeadingCommentBlock Read(SyntaxNode declaration)
        {
            // Unity は /doc を付けずにコンパイルするため /// が構造化トリビアにならない。文字列で扱えば両方に対応できる
            var lines = new List<string>();
            var trivia = declaration.GetFirstToken().LeadingTrivia;
            var consecutiveLineBreaks = 0;
            for (var index = trivia.Count - 1; index >= 0; index--)
            {
                var item = trivia[index];
                if (item.IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    continue;
                }
                if (item.IsKind(SyntaxKind.EndOfLineTrivia))
                {
                    consecutiveLineBreaks++;
                    if (consecutiveLineBreaks >= BlankLineBreakCount)
                    {
                        break;
                    }
                    continue;
                }
                if (!IsComment(item))
                {
                    break;
                }

                consecutiveLineBreaks = 0;
                var commentLines = item.ToFullString().Replace("\r", string.Empty).Split('\n')
                    .Select(line => line.Trim())
                    .Where(line => line.Length > 0)
                    .Reverse();
                lines.AddRange(commentLines);
            }

            lines.Reverse();
            var block = new LeadingCommentBlock();
            foreach (var line in lines)
            {
                if (line.StartsWith(DocumentationPrefix))
                {
                    block.DocumentationLines.Add(line.Substring(DocumentationPrefix.Length).Trim());
                }
                else if (line.StartsWith(LineCommentPrefix))
                {
                    block.LineComments.Add(line.Substring(LineCommentPrefix.Length).Trim());
                }
            }
            return block;
        }

        /// <summary> 1行コメント・ドキュメントコメントのトリビアかを返す（ブロックコメントは対象外） </summary>
        private static bool IsComment(SyntaxTrivia trivia)
        {
            return trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
                || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia);
        }
    }
}
