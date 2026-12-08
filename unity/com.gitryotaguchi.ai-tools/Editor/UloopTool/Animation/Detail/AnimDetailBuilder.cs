using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Controller・Clip・バインディングの詳細をJSONにする。出力は編集ツールの入力に近い形にする </summary>
    public static class AnimDetailBuilder
    {
        private const string SubPrefix = "sub:";
        private const string AssetPrefix = "asset:";

        /// <summary> Controllerのパラメータ・レイヤー・ステート・遷移・サブアセットをJSONにする </summary>
        public static JToken BuildController(string controllerPath, string layerFilter, out string error)
        {
            error = null;
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
            {
                error = $"AnimatorControllerが見つかりません: {controllerPath}";
                return null;
            }

            var layers = new JArray();
            foreach (var layer in controller.layers.Where(layer => string.IsNullOrEmpty(layerFilter) || layer.name == layerFilter))
            {
                layers.Add(BuildLayer(layer, controllerPath));
            }
            if (layers.Count == 0)
            {
                error = $"レイヤーが見つかりません: {layerFilter}（候補: {string.Join(", ", controller.layers.Select(layer => layer.name))}）";
                return null;
            }

            return new JObject
            {
                ["path"] = controllerPath,
                ["parameters"] = new JArray(controller.parameters.Select(BuildParameter)),
                ["layers"] = layers,
                ["subAssets"] = new JArray(AnimBatchSession.GetSubClips(controllerPath).Select(clip => new JObject
                {
                    ["name"] = clip.name,
                    ["type"] = nameof(AnimationClip),
                    ["length"] = clip.length,
                    ["frameRate"] = clip.frameRate,
                })),
            };
        }

        /// <summary> Clipの設定・カーブ・スプライトフレーム・イベントをJSONにする。nameは出力ファイル名に使う </summary>
        public static JToken BuildClip(AnimDetailSchema parameters, out string name, out string error)
        {
            error = null;
            name = "Clip";
            AnimationClip clip;
            string owner;
            if (!string.IsNullOrEmpty(parameters.ClipPath))
            {
                clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(parameters.ClipPath);
                owner = parameters.ClipPath;
                if (clip == null)
                {
                    error = $"AnimationClipが見つかりません: {parameters.ClipPath}";
                    return null;
                }
            }
            else
            {
                owner = parameters.ControllerPath;
                var subClips = AnimBatchSession.GetSubClips(parameters.ControllerPath);
                clip = subClips.FirstOrDefault(candidate => candidate.name == parameters.Clip);
                if (clip == null)
                {
                    error = $"サブアセットのClipが見つかりません: {parameters.Clip}（候補: {string.Join(", ", subClips.Select(candidate => candidate.name))}）";
                    return null;
                }
            }
            name = clip.name;

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            var result = new JObject
            {
                ["path"] = owner,
                ["name"] = clip.name,
                ["isSubAsset"] = string.IsNullOrEmpty(parameters.ClipPath),
                ["length"] = clip.length,
                ["frameRate"] = clip.frameRate,
                ["loop"] = settings.loopTime,
                ["loopPose"] = settings.loopBlend,
                ["mirror"] = settings.mirror,
                ["cycleOffset"] = settings.cycleOffset,
                ["wrapMode"] = clip.wrapMode.ToString(),
                ["curves"] = new JArray(AnimationUtility.GetCurveBindings(clip).Select(binding => BuildCurve(clip, binding, parameters.IncludeKeys))),
                ["spriteCurves"] = new JArray(AnimationUtility.GetObjectReferenceCurveBindings(clip).Select(binding => BuildSpriteCurve(clip, binding))),
                ["events"] = new JArray(AnimationUtility.GetAnimationEvents(clip).Select(BuildEvent)),
            };
            if (parameters.FindReferences && !string.IsNullOrEmpty(parameters.ClipPath))
            {
                result["referencedBy"] = new JArray(ClipReferenceFinder.Find(parameters.ClipPath));
            }
            return result;
        }

        /// <summary> BindingsRoot(シーンの階層パス or Prefabのアセットパス)以下で、カーブに指定できるプロパティの一覧をJSONにする </summary>
        public static JToken BuildBindings(string bindingsRoot, string bindingsTarget, string componentTypeFilter, out string error)
        {
            error = null;
            GameObject root;
            if (bindingsRoot.StartsWith("Assets/"))
            {
                root = AssetDatabase.LoadAssetAtPath<GameObject>(bindingsRoot);
            }
            else
            {
                root = ObjectPathUtility.FindInScene(bindingsRoot);
            }
            if (root == null)
            {
                error = $"BindingsRoot が見つかりません: {bindingsRoot}";
                return null;
            }
            var target = ObjectPathUtility.FindRelative(root.transform, bindingsTarget);
            if (target == null)
            {
                error = $"BindingsTarget が見つかりません: {bindingsTarget}";
                return null;
            }

            var bindings = AnimationUtility.GetAnimatableBindings(target.gameObject, root);
            return new JObject
            {
                ["root"] = bindingsRoot,
                ["target"] = bindingsTarget,
                ["bindings"] = new JArray(bindings
                    .Where(binding => string.IsNullOrEmpty(componentTypeFilter) || binding.type.Name == componentTypeFilter)
                    .Select(binding => new JObject
                    {
                        ["path"] = binding.path,
                        ["componentType"] = binding.type.Name,
                        ["property"] = binding.propertyName,
                        ["isSprite"] = binding.isPPtrCurve,
                    })),
            };
        }

        /// <summary> レイヤー1件のステート・遷移をJSONにする </summary>
        private static JObject BuildLayer(AnimatorControllerLayer layer, string controllerPath)
        {
            var machine = layer.stateMachine;
            var states = new JArray();
            foreach (var entry in ControllerLocator.EnumerateStates(machine))
            {
                states.Add(new JObject
                {
                    ["path"] = entry.Path,
                    ["motion"] = BuildMotion(entry.State.motion, controllerPath),
                    ["speed"] = entry.State.speed,
                    ["speedParameter"] = entry.State.speedParameterActive ? entry.State.speedParameter : null,
                    ["tag"] = entry.State.tag,
                    ["writeDefaults"] = entry.State.writeDefaultValues,
                    ["x"] = ChildPosition(machine, entry.State).x,
                    ["y"] = ChildPosition(machine, entry.State).y,
                    ["transitions"] = new JArray(entry.State.transitions.Select(transition => BuildTransition(entry.Path, transition))),
                });
            }

            return new JObject
            {
                ["name"] = layer.name,
                ["weight"] = layer.defaultWeight,
                ["blendingMode"] = layer.blendingMode.ToString(),
                ["defaultState"] = machine.defaultState != null ? machine.defaultState.name : null,
                ["states"] = states,
                ["anyStateTransitions"] = new JArray(machine.anyStateTransitions.Select(transition => BuildTransition(ControllerLocator.AnyState, transition))),
                ["entryTransitions"] = new JArray(machine.entryTransitions.Select(transition => BuildTransition(ControllerLocator.Entry, transition))),
            };
        }

        /// <summary> 親のステートマシンの中でのステートの位置。サブステートマシンの中のステートは見つからないのでゼロ </summary>
        private static Vector3 ChildPosition(AnimatorStateMachine machine, AnimatorState state)
        {
            foreach (var child in machine.states)
            {
                if (child.state == state)
                {
                    return child.position;
                }
            }
            return Vector3.zero;
        }

        /// <summary> パラメータ1件をJSONにする </summary>
        private static JObject BuildParameter(AnimatorControllerParameter parameter)
        {
            object defaultValue;
            switch (parameter.type)
            {
                case AnimatorControllerParameterType.Float:
                    defaultValue = parameter.defaultFloat;
                    break;
                case AnimatorControllerParameterType.Int:
                    defaultValue = parameter.defaultInt;
                    break;
                default:
                    defaultValue = parameter.defaultBool;
                    break;
            }
            return new JObject { ["name"] = parameter.name, ["type"] = parameter.type.ToString(), ["default"] = JToken.FromObject(defaultValue) };
        }

        /// <summary> 遷移1件を、AddTransitionの入力と同じキーでJSONにする </summary>
        private static JObject BuildTransition(string from, AnimatorTransitionBase transition)
        {
            var result = new JObject
            {
                ["from"] = from,
                ["to"] = transition.isExit ? ControllerLocator.Exit : transition.destinationState?.name,
                ["conditions"] = new JArray(transition.conditions.Select(condition => new JObject
                {
                    ["parameter"] = condition.parameter,
                    ["mode"] = condition.mode.ToString(),
                    ["threshold"] = condition.threshold,
                })),
            };
            if (transition is AnimatorStateTransition stateTransition)
            {
                result["hasExitTime"] = stateTransition.hasExitTime;
                result["exitTime"] = stateTransition.exitTime;
                result["duration"] = stateTransition.duration;
                result["offset"] = stateTransition.offset;
                result["hasFixedDuration"] = stateTransition.hasFixedDuration;
                result["interruptionSource"] = stateTransition.interruptionSource.ToString();
                result["canTransitionToSelf"] = stateTransition.canTransitionToSelf;
            }
            return result;
        }

        /// <summary> Motionを「sub:名前」「asset:パス」の文字列、BlendTreeはオブジェクトにする </summary>
        private static JToken BuildMotion(Motion motion, string controllerPath)
        {
            if (motion == null)
            {
                return JValue.CreateNull();
            }
            if (motion is BlendTree tree)
            {
                return new JObject
                {
                    ["blendTree"] = tree.name,
                    ["blendType"] = tree.blendType.ToString(),
                    ["blendParameter"] = tree.blendParameter,
                    ["blendParameterY"] = tree.blendParameterY,
                    ["children"] = new JArray(tree.children.Select(child => new JObject
                    {
                        ["motion"] = BuildMotion(child.motion, controllerPath),
                        ["threshold"] = child.threshold,
                        ["position"] = new JArray(child.position.x, child.position.y),
                        ["timeScale"] = child.timeScale,
                    })),
                };
            }

            var assetPath = AssetDatabase.GetAssetPath(motion);
            if (assetPath == controllerPath)
            {
                return SubPrefix + motion.name;
            }
            return AssetDatabase.IsMainAsset(motion) ? AssetPrefix + assetPath : $"{AssetPrefix}{assetPath}#{motion.name}";
        }

        /// <summary> floatカーブ1本の概要（キー数と時間の範囲）をJSONにする。includeKeysならキーも含める </summary>
        private static JObject BuildCurve(AnimationClip clip, EditorCurveBinding binding, bool includeKeys)
        {
            var curve = AnimationUtility.GetEditorCurve(clip, binding);
            var result = new JObject
            {
                ["path"] = binding.path,
                ["componentType"] = binding.type.Name,
                ["property"] = binding.propertyName,
                ["keyCount"] = curve.length,
            };
            if (curve.length > 0)
            {
                result["startTime"] = curve[0].time;
                result["endTime"] = curve[curve.length - 1].time;
            }
            if (includeKeys)
            {
                result["keys"] = new JArray(curve.keys.Select(key => new JObject { ["time"] = key.time, ["value"] = key.value }));
            }
            return result;
        }

        /// <summary> スプライトなどの参照カーブ1本をフレーム列としてJSONにする </summary>
        private static JObject BuildSpriteCurve(AnimationClip clip, EditorCurveBinding binding)
        {
            var frames = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            return new JObject
            {
                ["path"] = binding.path,
                ["componentType"] = binding.type.Name,
                ["property"] = binding.propertyName,
                ["frameCount"] = frames.Length,
                ["frames"] = new JArray(frames.Select(frame => new JObject { ["time"] = frame.time, ["value"] = ReferenceName(frame.value) })),
            };
        }

        /// <summary> アセット参照を「asset:パス#名前」の文字列にする </summary>
        private static string ReferenceName(Object value)
        {
            if (value == null)
            {
                return null;
            }
            var assetPath = AssetDatabase.GetAssetPath(value);
            return AssetDatabase.IsMainAsset(value) ? AssetPrefix + assetPath : $"{AssetPrefix}{assetPath}#{value.name}";
        }

        /// <summary> AnimationEvent1件をJSONにする </summary>
        private static JObject BuildEvent(AnimationEvent animationEvent)
        {
            return new JObject
            {
                ["time"] = animationEvent.time,
                ["functionName"] = animationEvent.functionName,
                ["intParameter"] = animationEvent.intParameter,
                ["floatParameter"] = animationEvent.floatParameter,
                ["stringParameter"] = animationEvent.stringParameter,
                ["objectParameter"] = animationEvent.objectReferenceParameter != null ? AssetDatabase.GetAssetPath(animationEvent.objectReferenceParameter) : null,
            };
        }
    }
}
