using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Clipのプロパティカーブ(float)の編集 </summary>
    public static class CurveEditor
    {
        // 同じ時刻のキーとみなす許容誤差
        private const float TimeEpsilon = 1e-4f;

        /// <summary> カーブをキー配列で丸ごと設定する </summary>
        public static OperationResult SetCurve(AnimationClip clip, ClipOperation operation)
        {
            var keys = CollectKeys(operation);
            if (keys.Count == 0)
            {
                return OperationResult.Fail("Keys にキーを1つ以上指定してください");
            }
            var targets = CurveBindingParser.Parse(operation.Path, operation.ComponentType, operation.Property, out var error);
            if (targets == null)
            {
                return OperationResult.Fail(error);
            }

            foreach (var target in targets)
            {
                var curve = new AnimationCurve();
                if (!TryAddKeys(curve, keys, target.Component, out error))
                {
                    return OperationResult.Fail(error);
                }
                AnimationUtility.SetEditorCurve(clip, target.Binding, curve);
            }
            return OperationResult.Ok($"{Describe(operation)} のカーブを設定しました（キー{keys.Count}件）");
        }

        /// <summary> 既存のカーブ（なければ新規）にキーを追加する。同時刻のキーは置き換える </summary>
        public static OperationResult AddKey(AnimationClip clip, ClipOperation operation)
        {
            var keys = CollectKeys(operation);
            if (keys.Count == 0)
            {
                return OperationResult.Fail("Key または Keys にキーを指定してください");
            }
            var targets = CurveBindingParser.Parse(operation.Path, operation.ComponentType, operation.Property, out var error);
            if (targets == null)
            {
                return OperationResult.Fail(error);
            }

            foreach (var target in targets)
            {
                var curve = AnimationUtility.GetEditorCurve(clip, target.Binding) ?? new AnimationCurve();
                foreach (var key in keys)
                {
                    RemoveKeyAtTime(curve, key.Time);
                }
                if (!TryAddKeys(curve, keys, target.Component, out error))
                {
                    return OperationResult.Fail(error);
                }
                AnimationUtility.SetEditorCurve(clip, target.Binding, curve);
            }
            return OperationResult.Ok($"{Describe(operation)} にキーを{keys.Count}件追加しました");
        }

        /// <summary> KeyIndex または KeyTime で指したキーを Key の内容に置き換える </summary>
        public static OperationResult SetKey(AnimationClip clip, ClipOperation operation)
        {
            if (operation.Key == null)
            {
                return OperationResult.Fail("Key に新しいキーを指定してください");
            }
            var targets = CurveBindingParser.Parse(operation.Path, operation.ComponentType, operation.Property, out var error);
            if (targets == null)
            {
                return OperationResult.Fail(error);
            }

            foreach (var target in targets)
            {
                var curve = AnimationUtility.GetEditorCurve(clip, target.Binding);
                var index = FindKeyIndex(curve, operation, out error);
                if (index < 0)
                {
                    return OperationResult.Fail(error);
                }
                curve.RemoveKey(index);
                if (!TryAddKeys(curve, new List<KeySpec> { operation.Key }, target.Component, out error))
                {
                    return OperationResult.Fail(error);
                }
                AnimationUtility.SetEditorCurve(clip, target.Binding, curve);
            }
            return OperationResult.Ok($"{Describe(operation)} のキーを置き換えました");
        }

        /// <summary> KeyIndex または KeyTime で指したキーを削除する。キーが無くなったカーブは削除する </summary>
        public static OperationResult RemoveKey(AnimationClip clip, ClipOperation operation)
        {
            var targets = CurveBindingParser.Parse(operation.Path, operation.ComponentType, operation.Property, out var error);
            if (targets == null)
            {
                return OperationResult.Fail(error);
            }

            foreach (var target in targets)
            {
                var curve = AnimationUtility.GetEditorCurve(clip, target.Binding);
                var index = FindKeyIndex(curve, operation, out error);
                if (index < 0)
                {
                    return OperationResult.Fail(error);
                }
                curve.RemoveKey(index);
                AnimationUtility.SetEditorCurve(clip, target.Binding, curve.length > 0 ? curve : null);
            }
            return OperationResult.Ok($"{Describe(operation)} のキーを削除しました");
        }

        /// <summary> カーブを削除する </summary>
        public static OperationResult RemoveCurve(AnimationClip clip, ClipOperation operation)
        {
            var targets = CurveBindingParser.Parse(operation.Path, operation.ComponentType, operation.Property, out var error);
            if (targets == null)
            {
                return OperationResult.Fail(error);
            }

            foreach (var target in targets)
            {
                if (AnimationUtility.GetEditorCurve(clip, target.Binding) == null)
                {
                    return OperationResult.Fail($"カーブが見つかりません: {target.Binding.path} {target.Binding.type.Name}.{target.Binding.propertyName}");
                }
                AnimationUtility.SetEditorCurve(clip, target.Binding, null);
            }
            return OperationResult.Ok($"{Describe(operation)} のカーブを削除しました");
        }

        /// <summary> floatカーブとスプライトなどの参照カーブをすべて削除する </summary>
        public static OperationResult ClearCurves(AnimationClip clip)
        {
            clip.ClearCurves();
            return OperationResult.Ok("カーブをすべて削除しました");
        }

        /// <summary> KeyとKeysをまとめて時間順の配列にする </summary>
        private static List<KeySpec> CollectKeys(ClipOperation operation)
        {
            var keys = new List<KeySpec>();
            if (operation.Keys != null)
            {
                keys.AddRange(operation.Keys);
            }
            if (operation.Key != null)
            {
                keys.Add(operation.Key);
            }
            return keys.OrderBy(key => key.Time).ToList();
        }

        /// <summary> キーをカーブに追加して補間を設定する。同時刻のキーが重複すれば失敗する </summary>
        private static bool TryAddKeys(AnimationCurve curve, List<KeySpec> keys, int component, out string error)
        {
            error = null;
            var indices = new List<(int Index, KeySpec Spec)>();
            foreach (var spec in keys)
            {
                if (!TryReadValue(spec, component, out var value, out error))
                {
                    return false;
                }
                var keyframe = spec.Interpolation == KeyInterpolation.Free
                    ? new Keyframe(spec.Time, value, spec.InTangent, spec.OutTangent)
                    : new Keyframe(spec.Time, value);
                var index = curve.AddKey(keyframe);
                if (index < 0)
                {
                    error = $"同じ時刻のキーが重複しています: time={spec.Time}";
                    return false;
                }
                indices.Add((index, spec));
            }

            // AddKeyで並びが変わるので、追加後の時刻から探し直して補間を設定する
            foreach (var (_, spec) in indices)
            {
                var index = FindIndexByTime(curve, spec.Time);
                ApplyInterpolation(curve, index, spec.Interpolation);
            }
            return true;
        }

        /// <summary> 値を数値にする。bool は 1/0、略記(position等)では配列のcomponent番目 </summary>
        private static bool TryReadValue(KeySpec spec, int component, out float value, out string error)
        {
            value = 0f;
            error = null;
            var token = spec.Value;
            if (component >= 0)
            {
                if (!(token is JArray array) || array.Count < 3)
                {
                    error = $"position / rotation / scale の Value は [x, y, z] で指定してください（time={spec.Time}）";
                    return false;
                }
                token = array[component];
            }
            if (token == null || token.Type == JTokenType.Null)
            {
                error = $"キーの Value がありません（time={spec.Time}）";
                return false;
            }

            try
            {
                value = token.Type == JTokenType.Boolean ? (token.ToObject<bool>() ? 1f : 0f) : token.ToObject<float>();
                return true;
            }
            catch (Exception exception) when (exception is JsonException || exception is FormatException || exception is InvalidCastException)
            {
                error = $"キーの Value を数値として解釈できません: {token}（time={spec.Time}）";
                return false;
            }
        }

        /// <summary> キーの両側の接線モードを補間に合わせる </summary>
        private static void ApplyInterpolation(AnimationCurve curve, int index, KeyInterpolation interpolation)
        {
            switch (interpolation)
            {
                case KeyInterpolation.Linear:
                    AnimationUtility.SetKeyLeftTangentMode(curve, index, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curve, index, AnimationUtility.TangentMode.Linear);
                    break;
                case KeyInterpolation.Constant:
                    AnimationUtility.SetKeyLeftTangentMode(curve, index, AnimationUtility.TangentMode.Constant);
                    AnimationUtility.SetKeyRightTangentMode(curve, index, AnimationUtility.TangentMode.Constant);
                    break;
                case KeyInterpolation.Free:
                    AnimationUtility.SetKeyLeftTangentMode(curve, index, AnimationUtility.TangentMode.Free);
                    AnimationUtility.SetKeyRightTangentMode(curve, index, AnimationUtility.TangentMode.Free);
                    break;
                default:
                    AnimationUtility.SetKeyLeftTangentMode(curve, index, AnimationUtility.TangentMode.ClampedAuto);
                    AnimationUtility.SetKeyRightTangentMode(curve, index, AnimationUtility.TangentMode.ClampedAuto);
                    break;
            }
        }

        /// <summary> KeyIndex か KeyTime で対象のキー番号を返す。見つからなければ-1とerror </summary>
        private static int FindKeyIndex(AnimationCurve curve, ClipOperation operation, out string error)
        {
            error = null;
            if (curve == null)
            {
                error = $"カーブが見つかりません: {Describe(operation)}";
                return -1;
            }
            if (operation.KeyIndex.HasValue)
            {
                if (operation.KeyIndex.Value < 0 || operation.KeyIndex.Value >= curve.length)
                {
                    error = $"KeyIndex が範囲外です: {operation.KeyIndex.Value}（キー数 {curve.length}）";
                    return -1;
                }
                return operation.KeyIndex.Value;
            }
            if (!operation.KeyTime.HasValue)
            {
                error = "KeyIndex または KeyTime でキーを指定してください";
                return -1;
            }
            var index = FindIndexByTime(curve, operation.KeyTime.Value);
            if (index < 0)
            {
                error = $"time={operation.KeyTime.Value} のキーが見つかりません";
            }
            return index;
        }

        /// <summary> 同時刻とみなせるキーを削除する </summary>
        private static void RemoveKeyAtTime(AnimationCurve curve, float time)
        {
            var index = FindIndexByTime(curve, time);
            if (index >= 0)
            {
                curve.RemoveKey(index);
            }
        }

        /// <summary> 許容誤差内で時刻が一致するキーの番号。なければ-1 </summary>
        private static int FindIndexByTime(AnimationCurve curve, float time)
        {
            for (var index = 0; index < curve.length; index++)
            {
                if (Mathf.Abs(curve[index].time - time) <= TimeEpsilon)
                {
                    return index;
                }
            }
            return -1;
        }

        /// <summary> メッセージ用にカーブの対象を文字列にする </summary>
        private static string Describe(ClipOperation operation)
        {
            return $"{operation.Path}/{operation.ComponentType}.{operation.Property}";
        }
    }
}
