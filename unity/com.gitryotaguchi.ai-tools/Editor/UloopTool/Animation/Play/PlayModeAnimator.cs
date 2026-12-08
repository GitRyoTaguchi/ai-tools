using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> PlayMode中のAnimatorを操作して状態を確認する </summary>
    public static class PlayModeAnimator
    {
        /// <summary> パラメータ設定・再生・状態取得を行う（WaitStateは別） </summary>
        public static PlayAnimResponse Execute(PlayAnimSchema parameters)
        {
            var animator = FindAnimator(parameters, out var error);
            if (animator == null)
            {
                return new PlayAnimResponse(false, error);
            }

            switch (parameters.Action)
            {
                case PlayAnimAction.SetBool:
                    return SetParameter(animator, parameters, AnimatorControllerParameterType.Bool);
                case PlayAnimAction.SetInt:
                    return SetParameter(animator, parameters, AnimatorControllerParameterType.Int);
                case PlayAnimAction.SetFloat:
                    return SetParameter(animator, parameters, AnimatorControllerParameterType.Float);
                case PlayAnimAction.SetTrigger:
                case PlayAnimAction.ResetTrigger:
                    return SetParameter(animator, parameters, AnimatorControllerParameterType.Trigger);
                case PlayAnimAction.Play:
                case PlayAnimAction.CrossFade:
                    return Play(animator, parameters);
                case PlayAnimAction.Status:
                    return new PlayAnimResponse(true, $"{animator.name} の状態を取得しました") { Content = BuildStatus(animator).ToString(Formatting.Indented) };
                default:
                    return new PlayAnimResponse(false, $"未対応の操作です: {parameters.Action}");
            }
        }

        /// <summary> 指定のステートに入る（Finishなら再生が終わる）まで待つ。待機上限を超えたら失敗を返す </summary>
        public static Task<PlayAnimResponse> WaitStateAsync(PlayAnimSchema parameters, CancellationToken ct)
        {
            var animator = FindAnimator(parameters, out var error);
            if (animator == null)
            {
                return Task.FromResult(new PlayAnimResponse(false, error));
            }
            var layer = GetLayerIndex(animator, parameters.Layer);
            if (layer < 0 || string.IsNullOrEmpty(parameters.State))
            {
                return Task.FromResult(new PlayAnimResponse(false, "有効な Layer と State を指定してください"));
            }

            // 処理はEditorのメインスレッドで進める必要があるので、Task.Delayではなくupdateコールバックで見張る
            var completion = new TaskCompletionSource<PlayAnimResponse>();
            var deadline = EditorApplication.timeSinceStartup + parameters.TimeoutSeconds;
            EditorApplication.CallbackFunction poll = null;
            poll = () =>
            {
                var response = Check(animator, parameters, layer, deadline, ct);
                if (response == null)
                {
                    return;
                }
                EditorApplication.update -= poll;
                completion.TrySetResult(response);
            };
            EditorApplication.update += poll;
            return completion.Task;
        }

        /// <summary> 待機条件を1回確認する。まだなら null、結論が出ていれば結果を返す </summary>
        private static PlayAnimResponse Check(Animator animator, PlayAnimSchema parameters, int layer, double deadline, CancellationToken ct)
        {
            if (ct.IsCancellationRequested)
            {
                return new PlayAnimResponse(false, "キャンセルされました");
            }
            if (animator == null || !EditorApplication.isPlaying)
            {
                return new PlayAnimResponse(false, "Animatorまたは再生が終了しました");
            }

            var info = animator.GetCurrentAnimatorStateInfo(layer);
            var reached = info.IsName(parameters.State)
                && (parameters.WaitFor == WaitCondition.Enter || (info.normalizedTime >= 1f && !animator.IsInTransition(layer)));
            if (reached)
            {
                return new PlayAnimResponse(true, $"{parameters.State} に{(parameters.WaitFor == WaitCondition.Enter ? "入りました" : "到達し再生が終わりました")}（normalizedTime={info.normalizedTime:0.###}）")
                {
                    Content = BuildStatus(animator).ToString(Formatting.Indented),
                };
            }
            if (EditorApplication.timeSinceStartup > deadline)
            {
                return new PlayAnimResponse(false, $"タイムアウトしました（{parameters.TimeoutSeconds}秒）: {parameters.State} / {parameters.WaitFor}。Loopするステートは Finish になりません")
                {
                    Content = BuildStatus(animator).ToString(Formatting.Indented),
                };
            }
            return null;
        }

        /// <summary> PlayMode中のシーンからAnimatorを探す </summary>
        private static Animator FindAnimator(PlayAnimSchema parameters, out string error)
        {
            error = null;
            if (!EditorApplication.isPlaying)
            {
                error = "PlayModeではありません。先に control-play-mode で Play してください";
                return null;
            }
            var target = ObjectPathUtility.FindInScene(parameters.ObjectPath);
            if (target == null)
            {
                error = $"ObjectPath のオブジェクトが見つかりません: {parameters.ObjectPath}";
                return null;
            }
            var animator = target.GetComponentInChildren<Animator>();
            if (animator == null)
            {
                error = $"Animatorがありません: {parameters.ObjectPath}";
            }
            return animator;
        }

        /// <summary> パラメータの存在と型を確認して値を設定する </summary>
        private static PlayAnimResponse SetParameter(Animator animator, PlayAnimSchema parameters, AnimatorControllerParameterType type)
        {
            var parameter = animator.parameters.FirstOrDefault(candidate => candidate.name == parameters.Name);
            if (parameter == null)
            {
                return new PlayAnimResponse(false, $"パラメータが見つかりません: {parameters.Name}（候補: {string.Join(", ", animator.parameters.Select(candidate => candidate.name))}）");
            }
            if (parameter.type != type)
            {
                return new PlayAnimResponse(false, $"パラメータ {parameters.Name} は {parameter.type} です（{parameters.Action} は {type} 用）");
            }

            switch (parameters.Action)
            {
                case PlayAnimAction.SetBool:
                    if (!bool.TryParse(parameters.Value, out var boolValue))
                    {
                        return new PlayAnimResponse(false, "Value に true / false を指定してください");
                    }
                    animator.SetBool(parameters.Name, boolValue);
                    break;
                case PlayAnimAction.SetInt:
                    if (!int.TryParse(parameters.Value, out var intValue))
                    {
                        return new PlayAnimResponse(false, "Value に整数を指定してください");
                    }
                    animator.SetInteger(parameters.Name, intValue);
                    break;
                case PlayAnimAction.SetFloat:
                    if (!float.TryParse(parameters.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var floatValue))
                    {
                        return new PlayAnimResponse(false, "Value に数値を指定してください");
                    }
                    animator.SetFloat(parameters.Name, floatValue);
                    break;
                case PlayAnimAction.SetTrigger:
                    animator.SetTrigger(parameters.Name);
                    break;
                default:
                    animator.ResetTrigger(parameters.Name);
                    break;
            }
            return new PlayAnimResponse(true, $"{parameters.Action} {parameters.Name} {parameters.Value}".TrimEnd());
        }

        /// <summary> ステートを再生する。CrossFadeならDurationかけて遷移する </summary>
        private static PlayAnimResponse Play(Animator animator, PlayAnimSchema parameters)
        {
            var layer = GetLayerIndex(animator, parameters.Layer);
            if (layer < 0)
            {
                return new PlayAnimResponse(false, $"レイヤーが見つかりません: {parameters.Layer}");
            }
            var hash = Animator.StringToHash(parameters.State);
            if (string.IsNullOrEmpty(parameters.State) || !animator.HasState(layer, hash))
            {
                return new PlayAnimResponse(false, $"ステートが見つかりません: {parameters.State}（フルパスは Layer名.ステート名）");
            }

            var normalized = parameters.NormalizedTime >= 0f ? parameters.NormalizedTime : float.NegativeInfinity;
            if (parameters.Action == PlayAnimAction.CrossFade)
            {
                animator.CrossFadeInFixedTime(hash, parameters.Duration, layer, 0f, parameters.NormalizedTime >= 0f ? parameters.NormalizedTime : 0f);
            }
            else
            {
                animator.Play(hash, layer, normalized);
            }
            return new PlayAnimResponse(true, $"{parameters.Action} {parameters.State}");
        }

        /// <summary> レイヤー名のインデックス。空なら0、無ければ-1 </summary>
        private static int GetLayerIndex(Animator animator, string layerName)
        {
            return string.IsNullOrEmpty(layerName) ? 0 : animator.GetLayerIndex(layerName);
        }

        /// <summary> 各レイヤーの現在ステート・遷移状況と、パラメータの値をJSONにする </summary>
        private static JObject BuildStatus(Animator animator)
        {
            var controller = ResolveController(animator.runtimeAnimatorController);
            var layers = new JArray();
            for (var layer = 0; layer < animator.layerCount; layer++)
            {
                var info = animator.GetCurrentAnimatorStateInfo(layer);
                var layerName = animator.GetLayerName(layer);
                var entry = new JObject
                {
                    ["layer"] = layerName,
                    ["state"] = FindStateName(controller, layerName, info.fullPathHash),
                    ["normalizedTime"] = info.normalizedTime,
                    ["length"] = info.length,
                    ["isLooping"] = info.loop,
                    ["isInTransition"] = animator.IsInTransition(layer),
                };
                if (animator.IsInTransition(layer))
                {
                    var next = animator.GetNextAnimatorStateInfo(layer);
                    entry["nextState"] = FindStateName(controller, layerName, next.fullPathHash);
                }
                layers.Add(entry);
            }

            var values = new JObject();
            foreach (var parameter in animator.parameters)
            {
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Float:
                        values[parameter.name] = animator.GetFloat(parameter.name);
                        break;
                    case AnimatorControllerParameterType.Int:
                        values[parameter.name] = animator.GetInteger(parameter.name);
                        break;
                    default:
                        values[parameter.name] = animator.GetBool(parameter.name);
                        break;
                }
            }
            return new JObject { ["object"] = animator.name, ["layers"] = layers, ["parameters"] = values };
        }

        /// <summary> OverrideControllerなら元のControllerを返し、編集用のAnimatorControllerとして扱えなければnull </summary>
        private static AnimatorController ResolveController(RuntimeAnimatorController runtimeController)
        {
            if (runtimeController is AnimatorOverrideController overrideController)
            {
                runtimeController = overrideController.runtimeAnimatorController;
            }
            return runtimeController as AnimatorController;
        }

        /// <summary> フルパスハッシュ(Layer名.ステートのパス)に一致するステート名を探す。分からなければハッシュ値を返す </summary>
        private static string FindStateName(AnimatorController controller, string layerName, int fullPathHash)
        {
            if (controller != null)
            {
                foreach (var layer in controller.layers.Where(candidate => candidate.name == layerName))
                {
                    foreach (var entry in ControllerLocator.EnumerateStates(layer.stateMachine))
                    {
                        if (Animator.StringToHash($"{layerName}.{entry.Path.Replace('/', '.')}") == fullPathHash)
                        {
                            return entry.Path;
                        }
                    }
                }
            }
            return $"(hash:{fullPathHash})";
        }
    }
}
