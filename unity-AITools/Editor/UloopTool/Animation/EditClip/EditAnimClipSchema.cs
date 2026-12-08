using System.Collections.Generic;
using io.github.hatayama.UnityCliLoop.ToolContracts;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> edit-anim-clipツールの操作種別 </summary>
    public enum ClipAction
    {
        Create = 0,
        SetSettings = 1,
        SetCurve = 2,
        AddKey = 3,
        SetKey = 4,
        RemoveKey = 5,
        RemoveCurve = 6,
        ClearCurves = 7,
        SetSpriteFrames = 8,
        SetEvents = 9,
        AddEvent = 10,
        RemoveEvent = 11,
        Duplicate = 12,
        Remove = 13,
    }

    /// <summary> キーの補間 </summary>
    public enum KeyInterpolation
    {
        Smooth = 0,
        Linear = 1,
        Constant = 2,
        Free = 3,
    }

    /// <summary> edit-anim-clipツールのパラメータ。操作はOperations / OperationsFile にJSON配列で渡す </summary>
    public class EditAnimClipSchema : UnityCliLoopToolSchema
    {
        /// <summary> 操作に ClipPath がないときに使う独立した.animのパス </summary>
        public string ClipPath { get; set; } = "";

        /// <summary> 操作に ControllerPath がないときに使うControllerのパス（サブアセットのClipを編集するとき） </summary>
        public string ControllerPath { get; set; } = "";

        /// <summary> 操作に Clip がないときに使うサブアセットのClip名 </summary>
        public string Clip { get; set; } = "";

        /// <summary> 操作の配列（JSON）。1件でも失敗したら何も保存しない </summary>
        public string Operations { get; set; } = "";

        /// <summary> Operationsと同じJSONを書いたファイル（プロジェクトルートからの相対パス）。引用符のエスケープが不要なので推奨 </summary>
        public string OperationsFile { get; set; } = "";
    }

    /// <summary> カーブのキー1件 </summary>
    public class KeySpec
    {
        public float Time { get; set; }

        /// <summary> 数値、またはbool。Transformの position / rotation / scale 略記では [x, y, z] </summary>
        public JToken Value { get; set; }

        public KeyInterpolation Interpolation { get; set; } = KeyInterpolation.Smooth;

        /// <summary> Free のときの入りの傾き </summary>
        public float InTangent { get; set; }

        /// <summary> Free のときの出の傾き </summary>
        public float OutTangent { get; set; }
    }

    /// <summary> AnimationEvent1件 </summary>
    public class EventSpec
    {
        public float Time { get; set; }
        public string FunctionName { get; set; } = "";
        public int IntParameter { get; set; }
        public float FloatParameter { get; set; }
        public string StringParameter { get; set; } = "";

        /// <summary> オブジェクト引数のアセットパス </summary>
        public string ObjectParameter { get; set; }
    }

    /// <summary> スプライトシートの中のスプライトをまとめて指定する </summary>
    public class SpritesFromSpec
    {
        /// <summary> スプライトシートのアセットパス </summary>
        public string Asset { get; set; } = "";

        /// <summary> スプライト名の正規表現。省略すると全て </summary>
        public string Pattern { get; set; }
    }

    /// <summary> 1件のClip編集操作。使わない項目は省略できる（nullは「変更しない」） </summary>
    public class ClipOperation
    {
        public ClipAction Action { get; set; }

        /// <summary> 独立した.animのパス </summary>
        public string ClipPath { get; set; } = "";

        /// <summary> サブアセットのClipを編集するときのControllerのパス </summary>
        public string ControllerPath { get; set; } = "";

        /// <summary> サブアセットのClip名 </summary>
        public string Clip { get; set; } = "";

        public float? FrameRate { get; set; }
        public bool? Loop { get; set; }
        public bool? LoopPose { get; set; }
        public WrapMode? WrapMode { get; set; }
        public bool? Mirror { get; set; }
        public float? CycleOffset { get; set; }

        /// <summary> カーブの対象オブジェクトのAnimatorからの相対パス。ルートは空 </summary>
        public string Path { get; set; } = "";

        /// <summary> カーブの対象コンポーネント型（例: Transform, SpriteRenderer, Image, GameObject） </summary>
        public string ComponentType { get; set; }

        /// <summary> プロパティ名（例: m_LocalPosition.x, m_Color.a, m_IsActive）。Transformでは position / rotation / scale も指定できる </summary>
        public string Property { get; set; }

        /// <summary> SetCurve / AddKey のキー </summary>
        public List<KeySpec> Keys { get; set; }

        /// <summary> AddKey / SetKey のキー1件 </summary>
        public KeySpec Key { get; set; }

        /// <summary> SetKey / RemoveKey で対象のキーを番号で指す </summary>
        public int? KeyIndex { get; set; }

        /// <summary> SetKey / RemoveKey で対象のキーを時間で指す </summary>
        public float? KeyTime { get; set; }

        /// <summary> SetSpriteFrames のスプライト。「asset:パス#名前」または「asset:パス」 </summary>
        public List<string> Sprites { get; set; }

        /// <summary> SetSpriteFrames でスプライトシートの中身をまとめて指定する </summary>
        public SpritesFromSpec SpritesFrom { get; set; }

        public List<EventSpec> Events { get; set; }
        public EventSpec Event { get; set; }

        /// <summary> RemoveEvent で番号を指す </summary>
        public int? EventIndex { get; set; }

        /// <summary> Duplicate の複製先（独立した.anim） </summary>
        public string DestinationPath { get; set; }

        /// <summary> Duplicate の複製先Controller（サブアセットとして複製） </summary>
        public string DestinationController { get; set; }

        /// <summary> Duplicate のサブアセット名 </summary>
        public string NewName { get; set; }

        public bool Overwrite { get; set; }

        /// <summary> Remove で他のアセットから参照されていても削除する（参照切れになる） </summary>
        public bool ForceDelete { get; set; }
    }
}
