using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace AITools.Editor.AIBridge
{
    /// <summary> UnityのEditorツールからAIを呼び出す窓口。依頼(Unity→AI)と構造化された返答(AI→Unity)を型付きで往復させる </summary>
    public static class AIClient
    {
        /// <summary> 実行先。テストや別AIへの切り替え時に差し替える </summary>
        public static IAIProvider Provider { get; set; } = new ClaudeCliProvider();

        /// <summary> 利用可能なAIモデル名の一覧を返す </summary>
        public static IReadOnlyList<string> GetAvailableModels()
        {
            return Provider.GetAvailableModels();
        }

        /// <summary> AIへリクエストを送り、応答を非同期で返す </summary>
        public static Task<AIResponse> RequestAsync(AIRequest request, CancellationToken cancellationToken = default)
        {
            return Provider.RequestAsync(request, cancellationToken);
        }

        /// <summary> JSON Schemaで縛った返答をTへ変換して返す。request.JsonSchemaが空ならTから生成せず失敗扱いにする </summary>
        public static async Task<AIResponse<T>> RequestAsync<T>(AIRequest request, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(request.JsonSchema))
            {
                return new AIResponse<T> { ErrorMessage = "型付きで受け取るにはJsonSchemaの指定が必要です" };
            }

            var response = await Provider.RequestAsync(request, cancellationToken);
            if (!response.IsSuccess)
            {
                return new AIResponse<T> { ErrorMessage = response.ErrorMessage };
            }

            try
            {
                return new AIResponse<T> { IsSuccess = true, Value = JsonConvert.DeserializeObject<T>(response.Content) };
            }
            catch (Exception exception)
            {
                return new AIResponse<T> { ErrorMessage = $"AIの返答をデシリアライズできません: {exception.Message}\n{response.Content}" };
            }
        }
    }
}
