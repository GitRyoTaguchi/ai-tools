using System;
using System.Collections.Generic;
using AITools.Editor.ObjectEdit;
using UnityEditor;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> バッチの実行結果 </summary>
    public class AnimBatchResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public List<string> Results { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary> 操作を順に実行し、全て成功したときだけ保存する。1件でも失敗したら元に戻す </summary>
    public static class AnimBatchRunner
    {
        /// <summary> applyは操作と編集セッションを受け取り、結果を返す。validateは保存前に警告を集める </summary>
        public static AnimBatchResult Run<TOperation>(
            IReadOnlyList<TOperation> operations,
            Func<TOperation, AnimBatchSession, OperationResult> apply,
            Func<AnimBatchSession, List<string>> validate = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return new AnimBatchResult { Success = false, Message = "PlayMode中はアセットを編集できません。先にStopしてください" };
            }

            var session = new AnimBatchSession();
            var result = new AnimBatchResult();
            for (var index = 0; index < operations.Count; index++)
            {
                OperationResult operationResult;
                try
                {
                    operationResult = apply(operations[index], session);
                }
                catch (Exception exception)
                {
                    operationResult = OperationResult.Fail($"例外: {exception.Message}");
                }

                if (!operationResult.Success)
                {
                    session.Rollback();
                    result.Success = false;
                    result.Message = $"[{index}] {operationResult.Message}（何も保存していません）";
                    return result;
                }
                result.Results.Add($"[{index}] {operationResult.Message}");
            }

            try
            {
                session.Commit();
                if (validate != null)
                {
                    result.Warnings = validate(session);
                }
            }
            catch (Exception exception)
            {
                // 保存の途中で失敗した場合は、一部のアセットだけ保存済みの可能性がある
                return new AnimBatchResult { Success = false, Message = $"保存中に例外が発生しました（一部のアセットが保存済みの可能性があります）: {exception.Message}" };
            }
            result.Success = true;
            result.Message = operations.Count == 1 ? result.Results[0] : $"{operations.Count}件の操作を実行しました";
            return result;
        }
    }
}
