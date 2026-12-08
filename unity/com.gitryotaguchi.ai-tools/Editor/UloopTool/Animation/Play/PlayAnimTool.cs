using System.Threading;
using System.Threading.Tasks;
using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> アニメーションを再生・サンプリングして動作を確認するuloopカスタムツール。アセットは変更しない </summary>
    [UnityCliLoopTool]
    public class PlayAnimTool : UnityCliLoopTool<PlayAnimSchema, PlayAnimResponse>
    {
        public override string ToolName => "play-anim";

        /// <summary> WaitStateだけは待機が必要なので非同期、それ以外は同期処理の結果をそのまま返す </summary>
        protected override Task<PlayAnimResponse> ExecuteAsync(PlayAnimSchema parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            switch (parameters.Action)
            {
                case PlayAnimAction.Sample:
                    return Task.FromResult(EditModePreview.Sample(parameters));
                case PlayAnimAction.SampleSequence:
                    return Task.FromResult(EditModePreview.SampleSequence(parameters));
                case PlayAnimAction.StateSample:
                    return Task.FromResult(EditModePreview.StateSample(parameters));
                case PlayAnimAction.Stop:
                    return Task.FromResult(EditModePreview.Stop());
                case PlayAnimAction.WaitState:
                    return PlayModeAnimator.WaitStateAsync(parameters, ct);
                default:
                    return Task.FromResult(PlayModeAnimator.Execute(parameters));
            }
        }
    }
}
