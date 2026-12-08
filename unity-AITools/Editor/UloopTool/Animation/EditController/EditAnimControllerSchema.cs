using System.Collections.Generic;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using Newtonsoft.Json.Linq;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> edit-anim-controllerツールの操作種別 </summary>
    public enum ControllerAction
    {
        Create = 0,
        AddParameter = 1,
        RemoveParameter = 2,
        SetParameter = 3,
        AddLayer = 4,
        RemoveLayer = 5,
        SetLayer = 6,
        AddState = 7,
        RemoveState = 8,
        SetState = 9,
        SetDefaultState = 10,
        AddTransition = 11,
        RemoveTransition = 12,
        SetTransition = 13,
        AddAnyStateTransition = 14,
        AddEntryTransition = 15,
        AddSubStateMachine = 16,
        AddBlendTree = 17,
        CreateClip = 18,
        EmbedClip = 19,
        ExtractClip = 20,
        RemoveClip = 21,
    }

    /// <summary> edit-anim-controllerツールのパラメータ。操作はOperations / OperationsFile にJSON配列で渡す </summary>
    public class EditAnimControllerSchema : UnityCliLoopToolSchema
    {
        /// <summary> 操作に ControllerPath がないときに使うControllerのパス </summary>
        public string ControllerPath { get; set; } = "";

        /// <summary> 操作の配列（JSON）。1件でも失敗したら何も保存しない </summary>
        public string Operations { get; set; } = "";

        /// <summary> Operationsと同じJSONを書いたファイル（プロジェクトルートからの相対パス）。引用符のエスケープが不要なので推奨 </summary>
        public string OperationsFile { get; set; } = "";
    }

    /// <summary> 遷移の条件 </summary>
    public class ConditionSpec
    {
        public string Parameter { get; set; } = "";
        public AnimatorConditionMode Mode { get; set; } = AnimatorConditionMode.If;
        public float Threshold { get; set; }
    }

    /// <summary> BlendTreeの子Motion </summary>
    public class BlendChildSpec
    {
        /// <summary> Motionの指定（sub:名前 / asset:パス） </summary>
        public string Motion { get; set; } = "";

        /// <summary> Simple1Dのしきい値 </summary>
        public float Threshold { get; set; }

        /// <summary> 2Dの座標 [x, y] </summary>
        public float[] Position { get; set; }

        public float TimeScale { get; set; } = 1f;
    }

    /// <summary> 1件のController編集操作。使わない項目は省略できる（nullは「変更しない」） </summary>
    public class ControllerOperation
    {
        public ControllerAction Action { get; set; }

        public string ControllerPath { get; set; } = "";

        /// <summary> パラメータ・レイヤー・サブステートマシンの名前。ステートは State を使う </summary>
        public string Name { get; set; }

        /// <summary> Set系で名前を変更するときの新しい名前。EmbedClipでは取り込み後のサブアセット名 </summary>
        public string NewName { get; set; }

        public AnimatorControllerParameterType? Type { get; set; }

        /// <summary> パラメータの既定値 </summary>
        public JToken Value { get; set; }

        /// <summary> 対象レイヤー名。省略すると0番のレイヤー </summary>
        public string Layer { get; set; }

        public float? Weight { get; set; }
        public AnimatorLayerBlendingMode? BlendingMode { get; set; }

        /// <summary> アバターマスクのアセットパス。空文字で解除 </summary>
        public string AvatarMask { get; set; }

        /// <summary> ステートのパス（Sub/State、同名は State#1） </summary>
        public string State { get; set; }

        /// <summary> Motionの指定（sub:名前 / asset:パス / asset:パス#名前）。空文字で解除 </summary>
        public string Motion { get; set; }

        public float? Speed { get; set; }
        public string SpeedParameter { get; set; }
        public string Tag { get; set; }
        public bool? WriteDefaults { get; set; }
        public float? X { get; set; }
        public float? Y { get; set; }

        /// <summary> 遷移元。ステートのパス / AnyState / Entry </summary>
        public string From { get; set; }

        /// <summary> 遷移先。ステートのパス / Exit </summary>
        public string To { get; set; }

        public bool? HasExitTime { get; set; }
        public float? ExitTime { get; set; }
        public float? Duration { get; set; }
        public float? Offset { get; set; }
        public bool? HasFixedDuration { get; set; }
        public TransitionInterruptionSource? InterruptionSource { get; set; }
        public bool? OrderedInterruption { get; set; }
        public bool? CanTransitionToSelf { get; set; }

        /// <summary> 遷移条件。SetTransitionでは既存の条件をすべて置き換える。nullなら変更しない </summary>
        public List<ConditionSpec> Conditions { get; set; }

        /// <summary> 同じFrom/Toの遷移が複数あるときの番号（0始まり） </summary>
        public int Index { get; set; }

        /// <summary> サブアセットのClip名（CreateClip / ExtractClip / RemoveClip） </summary>
        public string Clip { get; set; }

        public bool? Loop { get; set; }
        public float? FrameRate { get; set; }

        /// <summary> EmbedClipで取り込む.animのパス </summary>
        public string Source { get; set; }

        /// <summary> EmbedClipで取り込む.animのパスを複数まとめて指定する </summary>
        public List<string> Sources { get; set; }

        /// <summary> EmbedClipで、このフォルダ直下の.animをすべて取り込む </summary>
        public string SourceDirectory { get; set; }

        /// <summary> EmbedClipで元の.animを残す </summary>
        public bool KeepSource { get; set; }

        /// <summary> EmbedClipで他のアセットから参照されていても元の.animを削除する（参照切れになる） </summary>
        public bool ForceDelete { get; set; }

        /// <summary> ExtractClipの書き出し先.animのパス。省略するとControllerと同じフォルダ </summary>
        public string OutputPath { get; set; }

        /// <summary> Create / ExtractClip で既存ファイルを上書きする </summary>
        public bool Overwrite { get; set; }

        public BlendTreeType? BlendType { get; set; }
        public string BlendParameter { get; set; }
        public string BlendParameterY { get; set; }
        public List<BlendChildSpec> Children { get; set; }
    }
}
