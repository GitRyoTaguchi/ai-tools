using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AITools.Editor.AIBridge
{
    /// <summary> AI実行の差し替え口。Claude CLI以外(別CLI・API直叩き・テスト用スタブ)へ切り替える時に実装する </summary>
    public interface IAIProvider
    {
        /// <summary> AIRequest.Modelへ指定できるモデル名の一覧。既定モデル(空文字)は含めない </summary>
        IReadOnlyList<string> GetAvailableModels();

        Task<AIResponse> RequestAsync(AIRequest request, CancellationToken cancellationToken);
    }
}
