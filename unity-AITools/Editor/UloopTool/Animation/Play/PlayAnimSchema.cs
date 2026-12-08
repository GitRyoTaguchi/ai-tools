using io.github.hatayama.UnityCliLoop.ToolContracts;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> play-animツールの操作種別 </summary>
    public enum PlayAnimAction
    {
        Sample = 0,
        SampleSequence = 1,
        StateSample = 2,
        Stop = 3,
        SetBool = 4,
        SetInt = 5,
        SetFloat = 6,
        SetTrigger = 7,
        ResetTrigger = 8,
        Play = 9,
        CrossFade = 10,
        Status = 11,
        WaitState = 12,
    }

    /// <summary> WaitStateで待つ条件 </summary>
    public enum WaitCondition
    {
        Enter = 0,
        Finish = 1,
    }

    /// <summary>
    /// play-animツールのパラメータ。
    /// Sample / SampleSequence / StateSample / Stop は PlayModeに入らずAnimationModeでポーズを確認する。
    /// それ以外はPlayMode中のAnimatorを操作する
    /// </summary>
    public class PlayAnimSchema : UnityCliLoopToolSchema
    {
        public PlayAnimAction Action { get; set; } = PlayAnimAction.Status;

        /// <summary> 対象のAnimatorを持つシーン上のオブジェクトの階層パス </summary>
        public string ObjectPath { get; set; } = "";

        /// <summary> Sample / SampleSequence で再生する独立した.animのパス </summary>
        public string ClipPath { get; set; } = "";

        /// <summary> Controllerのパス。StateSampleではステートのMotionを、ClipにはサブアセットClipを引くために使う </summary>
        public string ControllerPath { get; set; } = "";

        /// <summary> サブアセットのClip名（ControllerPathと併用） </summary>
        public string Clip { get; set; } = "";

        /// <summary> ステート名（StateSample / Play / CrossFade / WaitState） </summary>
        public string State { get; set; } = "";

        /// <summary> レイヤー名またはStateSampleの対象レイヤー。省略すると0番 </summary>
        public string Layer { get; set; } = "";

        /// <summary> Sampleで反映する時刻（秒） </summary>
        public float Time { get; set; } = 0f;

        /// <summary> 0〜1の正規化時刻。Timeより優先する。Play / CrossFadeでは開始位置、StateSampleでは必須 </summary>
        public float NormalizedTime { get; set; } = -1f;

        /// <summary> SampleSequenceで撮る時刻（秒）のカンマ区切り。省略すると0〜長さを Frames 等分する </summary>
        public string Times { get; set; } = "";

        /// <summary> SampleSequenceでTimesを省略したときの撮影枚数 </summary>
        public int Frames { get; set; } = 5;

        /// <summary> パラメータ名（SetBool / SetInt / SetFloat / SetTrigger / ResetTrigger） </summary>
        public string Name { get; set; } = "";

        /// <summary> パラメータの値（SetBool: true/false、SetInt/SetFloat: 数値） </summary>
        public string Value { get; set; } = "";

        /// <summary> CrossFadeのフェード時間（秒） </summary>
        public float Duration { get; set; } = 0.25f;

        /// <summary> WaitStateで、ステートに入るまで(Enter)か、再生が終わるまで(Finish)か </summary>
        public WaitCondition WaitFor { get; set; } = WaitCondition.Enter;

        /// <summary> WaitStateの待機上限（秒） </summary>
        public float TimeoutSeconds { get; set; } = 10f;

        /// <summary> スクリーンショットを撮るカメラの階層パス。省略するとMainCamera </summary>
        public string CameraPath { get; set; } = "";

        /// <summary> スクリーンショットの幅 </summary>
        public int Width { get; set; } = 512;

        /// <summary> スクリーンショットの高さ </summary>
        public int Height { get; set; } = 512;

        /// <summary> Sample / StateSample でも画像を保存するか（SampleSequenceは常に保存） </summary>
        public bool Capture { get; set; } = false;
    }
}
