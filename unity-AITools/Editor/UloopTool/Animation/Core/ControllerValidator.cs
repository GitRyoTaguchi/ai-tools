using System.Collections.Generic;
using System.Linq;
using UnityEditor.Animations;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> 保存したControllerの不備を警告として集める </summary>
    public static class ControllerValidator
    {
        /// <summary> Motion未設定のステートと、存在しないパラメータを参照する遷移条件を警告にする </summary>
        public static List<string> Validate(IEnumerable<KeyValuePair<string, AnimatorController>> controllers)
        {
            var warnings = new List<string>();
            foreach (var pair in controllers)
            {
                var parameterNames = pair.Value.parameters.Select(parameter => parameter.name).ToHashSet();
                foreach (var layer in pair.Value.layers)
                {
                    foreach (var entry in ControllerLocator.EnumerateStates(layer.stateMachine))
                    {
                        if (entry.State.motion == null)
                        {
                            warnings.Add($"{pair.Key} [{layer.name}] {entry.Path}: Motionが未設定です");
                        }
                        foreach (var transition in entry.State.transitions)
                        {
                            AddMissingParameters(warnings, pair.Key, $"{layer.name}/{entry.Path}", transition, parameterNames);
                        }
                    }
                    foreach (var transition in layer.stateMachine.anyStateTransitions)
                    {
                        AddMissingParameters(warnings, pair.Key, $"{layer.name}/AnyState", transition, parameterNames);
                    }
                }
            }
            return warnings;
        }

        /// <summary> 遷移条件のうち、存在しないパラメータを指すものを警告に追加する </summary>
        private static void AddMissingParameters(List<string> warnings, string controllerPath, string from, AnimatorTransitionBase transition, HashSet<string> parameterNames)
        {
            foreach (var condition in transition.conditions.Where(condition => !parameterNames.Contains(condition.parameter)))
            {
                warnings.Add($"{controllerPath} {from} → {transition.destinationState?.name ?? "Exit"}: 条件が存在しないパラメータ {condition.parameter} を参照しています");
            }
        }
    }
}
