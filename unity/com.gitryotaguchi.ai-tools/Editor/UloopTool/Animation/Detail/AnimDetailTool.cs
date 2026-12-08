using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> AnimatorController・AnimationClipの構造をJSONで取得するuloopカスタムツール </summary>
    [UnityCliLoopTool]
    public class AnimDetailTool : UnityCliLoopTool<AnimDetailSchema, AnimDetailResponse>
    {
        private const string OutputDirectory = "AnimDetailResults";

        public override string ToolName => "anim-detail";

        /// <summary> 非同期処理は不要なので、同期処理の結果をそのままTaskで返す </summary>
        protected override Task<AnimDetailResponse> ExecuteAsync(AnimDetailSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(parameters));
        }

        /// <summary> 指定に応じた詳細をJSONにして、ファイルまたはレスポンスで返す </summary>
        private static AnimDetailResponse Execute(AnimDetailSchema parameters)
        {
            JToken token;
            string name;
            string error;
            if (!string.IsNullOrEmpty(parameters.BindingsRoot))
            {
                token = AnimDetailBuilder.BuildBindings(parameters.BindingsRoot, parameters.BindingsTarget, parameters.BindingsComponentType, out error);
                name = "Bindings";
            }
            else if (!string.IsNullOrEmpty(parameters.ClipPath) || !string.IsNullOrEmpty(parameters.Clip))
            {
                token = AnimDetailBuilder.BuildClip(parameters, out name, out error);
            }
            else if (!string.IsNullOrEmpty(parameters.ControllerPath))
            {
                token = AnimDetailBuilder.BuildController(parameters.ControllerPath, parameters.Layer, out error);
                name = Path.GetFileNameWithoutExtension(parameters.ControllerPath);
            }
            else
            {
                return new AnimDetailResponse(false, "ControllerPath、ClipPath、ControllerPath + Clip、BindingsRoot のいずれかを指定してください");
            }
            if (token == null)
            {
                return new AnimDetailResponse(false, error);
            }

            var json = token.ToString(Formatting.Indented);
            var response = new AnimDetailResponse(true, $"{name} の情報を取得しました");
            // OutputPathの指定はファイル保存の意思表示なので、Outputより優先する
            if (!string.IsNullOrEmpty(parameters.OutputPath))
            {
                response.OutputPath = OutputFileWriter.TryWriteTo(parameters.OutputPath, json, out var writeError);
                if (response.OutputPath == null)
                {
                    return new AnimDetailResponse(false, writeError);
                }
            }
            else if (parameters.Output == AnimDetailOutputMode.Inline)
            {
                response.Content = json;
            }
            else
            {
                response.OutputPath = OutputFileWriter.Write(OutputDirectory, name, json);
            }
            return response;
        }
    }
}
