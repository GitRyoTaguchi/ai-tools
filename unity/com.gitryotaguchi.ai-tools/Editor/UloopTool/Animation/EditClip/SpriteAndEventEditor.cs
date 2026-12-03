using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Clipのスプライトフレームとイベントの編集 </summary>
    public static class SpriteAndEventEditor
    {
        private const string AssetPrefix = "asset:";
        private const string DefaultSpriteProperty = "m_Sprite";

        // 末尾の連番を持つスプライト名（Idle_0, Idle_1 ...）を数値順に並べるため
        private static readonly Regex TrailingNumber = new Regex(@"^(.*?)(\d+)$");

        /// <summary> スプライトのフレーム列をカーブとして設定する。時間は 番号 / FrameRate </summary>
        public static OperationResult SetSpriteFrames(AnimationClip clip, ClipOperation operation)
        {
            var sprites = CollectSprites(operation, out var error);
            if (sprites == null)
            {
                return OperationResult.Fail(error);
            }
            if (sprites.Count == 0)
            {
                return OperationResult.Fail("Sprites または SpritesFrom でスプライトを1つ以上指定してください");
            }

            var type = CurveBindingParser.ResolveType(string.IsNullOrEmpty(operation.ComponentType) ? nameof(SpriteRenderer) : operation.ComponentType, out error);
            if (type == null)
            {
                return OperationResult.Fail(error);
            }
            if (operation.FrameRate.HasValue)
            {
                clip.frameRate = operation.FrameRate.Value;
            }

            var binding = EditorCurveBinding.PPtrCurve(operation.Path ?? "", type, string.IsNullOrEmpty(operation.Property) ? DefaultSpriteProperty : operation.Property);
            var keyframes = sprites
                .Select((sprite, index) => new ObjectReferenceKeyframe { time = index / clip.frameRate, value = sprite })
                .ToArray();
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keyframes);
            return OperationResult.Ok($"スプライト{sprites.Count}フレームを設定しました（{clip.frameRate}fps、長さ {keyframes[keyframes.Length - 1].time:0.###}秒）");
        }

        /// <summary> イベントを丸ごと置き換える </summary>
        public static OperationResult SetEvents(AnimationClip clip, ClipOperation operation)
        {
            var specs = operation.Events ?? new List<EventSpec>();
            var events = new List<AnimationEvent>();
            foreach (var spec in specs)
            {
                var animationEvent = ToEvent(spec, out var error);
                if (animationEvent == null)
                {
                    return OperationResult.Fail(error);
                }
                events.Add(animationEvent);
            }
            AnimationUtility.SetAnimationEvents(clip, events.ToArray());
            return OperationResult.Ok($"イベントを{events.Count}件に置き換えました");
        }

        /// <summary> イベントを1件追加する </summary>
        public static OperationResult AddEvent(AnimationClip clip, ClipOperation operation)
        {
            if (operation.Event == null)
            {
                return OperationResult.Fail("Event にイベントを指定してください");
            }
            var animationEvent = ToEvent(operation.Event, out var error);
            if (animationEvent == null)
            {
                return OperationResult.Fail(error);
            }
            var events = AnimationUtility.GetAnimationEvents(clip).Append(animationEvent).ToArray();
            AnimationUtility.SetAnimationEvents(clip, events);
            return OperationResult.Ok($"イベント {animationEvent.functionName}@{animationEvent.time} を追加しました");
        }

        /// <summary> EventIndex の番号、または Event の FunctionName(と Time) が一致するイベントを削除する </summary>
        public static OperationResult RemoveEvent(AnimationClip clip, ClipOperation operation)
        {
            var events = AnimationUtility.GetAnimationEvents(clip).ToList();
            int index;
            if (operation.EventIndex.HasValue)
            {
                index = operation.EventIndex.Value;
            }
            else if (operation.Event != null)
            {
                index = events.FindIndex(candidate => candidate.functionName == operation.Event.FunctionName
                    && (operation.Event.Time <= 0f || Mathf.Abs(candidate.time - operation.Event.Time) < 1e-4f));
            }
            else
            {
                return OperationResult.Fail("EventIndex、または Event(FunctionName, Time) でイベントを指定してください");
            }
            if (index < 0 || index >= events.Count)
            {
                return OperationResult.Fail($"イベントが見つかりません（イベント数 {events.Count}）");
            }

            events.RemoveAt(index);
            AnimationUtility.SetAnimationEvents(clip, events.ToArray());
            return OperationResult.Ok($"イベントを削除しました（残り{events.Count}件）");
        }

        /// <summary> Settings系の項目をClipに反映する </summary>
        public static OperationResult SetSettings(AnimationClip clip, ClipOperation operation)
        {
            if (operation.FrameRate.HasValue)
            {
                clip.frameRate = operation.FrameRate.Value;
            }
            if (operation.WrapMode.HasValue)
            {
                clip.wrapMode = operation.WrapMode.Value;
            }

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            if (operation.Loop.HasValue)
            {
                settings.loopTime = operation.Loop.Value;
            }
            if (operation.LoopPose.HasValue)
            {
                settings.loopBlend = operation.LoopPose.Value;
            }
            if (operation.Mirror.HasValue)
            {
                settings.mirror = operation.Mirror.Value;
            }
            if (operation.CycleOffset.HasValue)
            {
                settings.cycleOffset = operation.CycleOffset.Value;
            }
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return OperationResult.Ok("Clipの設定を更新しました");
        }

        /// <summary> SpritesとSpritesFromのスプライトを順に集める。解決できなければnullとerror </summary>
        private static List<Sprite> CollectSprites(ClipOperation operation, out string error)
        {
            error = null;
            var sprites = new List<Sprite>();
            if (operation.SpritesFrom != null)
            {
                var sheet = AssetDatabase.LoadAllAssetsAtPath(operation.SpritesFrom.Asset).OfType<Sprite>();
                if (!string.IsNullOrEmpty(operation.SpritesFrom.Pattern))
                {
                    var pattern = new Regex(operation.SpritesFrom.Pattern);
                    sheet = sheet.Where(sprite => pattern.IsMatch(sprite.name));
                }
                sprites.AddRange(sheet.OrderBy(NaturalPrefix).ThenBy(NaturalNumber));
                if (sprites.Count == 0)
                {
                    error = $"SpritesFrom に一致するスプライトがありません: {operation.SpritesFrom.Asset}";
                    return null;
                }
            }

            if (operation.Sprites != null)
            {
                foreach (var spec in operation.Sprites)
                {
                    var sprite = LoadSprite(spec);
                    if (sprite == null)
                    {
                        error = $"スプライトが見つかりません: {spec}";
                        return null;
                    }
                    sprites.Add(sprite);
                }
            }
            return sprites;
        }

        /// <summary> 「asset:パス#名前」「asset:パス」「パス#名前」からスプライトを読み込む </summary>
        private static Sprite LoadSprite(string spec)
        {
            var text = spec.StartsWith(AssetPrefix) ? spec.Substring(AssetPrefix.Length) : spec;
            var separatorIndex = text.IndexOf('#');
            if (separatorIndex < 0)
            {
                return AssetDatabase.LoadAssetAtPath<Sprite>(text);
            }
            var name = text.Substring(separatorIndex + 1);
            return AssetDatabase.LoadAllAssetsAtPath(text.Substring(0, separatorIndex)).OfType<Sprite>().FirstOrDefault(sprite => sprite.name == name);
        }

        /// <summary> 末尾の連番を除いた名前 </summary>
        private static string NaturalPrefix(Sprite sprite)
        {
            var match = TrailingNumber.Match(sprite.name);
            return match.Success ? match.Groups[1].Value : sprite.name;
        }

        /// <summary> 末尾の連番。無ければ0 </summary>
        private static int NaturalNumber(Sprite sprite)
        {
            var match = TrailingNumber.Match(sprite.name);
            return match.Success && int.TryParse(match.Groups[2].Value, out var number) ? number : 0;
        }

        /// <summary> EventSpecをAnimationEventにする。オブジェクト引数が解決できなければnullとerror </summary>
        private static AnimationEvent ToEvent(EventSpec spec, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(spec.FunctionName))
            {
                error = "イベントの FunctionName を指定してください";
                return null;
            }
            var animationEvent = new AnimationEvent
            {
                time = spec.Time,
                functionName = spec.FunctionName,
                intParameter = spec.IntParameter,
                floatParameter = spec.FloatParameter,
                stringParameter = spec.StringParameter,
            };
            if (!string.IsNullOrEmpty(spec.ObjectParameter))
            {
                animationEvent.objectReferenceParameter = AssetDatabase.LoadAssetAtPath<Object>(spec.ObjectParameter);
                if (animationEvent.objectReferenceParameter == null)
                {
                    error = $"ObjectParameter のアセットが見つかりません: {spec.ObjectParameter}";
                    return null;
                }
            }
            return animationEvent;
        }
    }
}
