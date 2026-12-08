using System.Collections.Generic;
using System.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Controllerの遷移編集 </summary>
    public static class TransitionEditor
    {
        /// <summary> 遷移を追加する。fromは AnyState / Entry / ステートのパス、toは Exit / ステートのパス </summary>
        public static OperationResult Add(AnimatorController controller, ControllerOperation operation)
        {
            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out var error);
            if (root == null)
            {
                return OperationResult.Fail(error);
            }
            if (string.IsNullOrEmpty(operation.From) || string.IsNullOrEmpty(operation.To))
            {
                return OperationResult.Fail("From と To を指定してください");
            }
            if (operation.Conditions != null && !ValidateConditions(controller, operation.Conditions, out error))
            {
                return OperationResult.Fail(error);
            }

            AnimatorTransitionBase transition;
            if (operation.To == ControllerLocator.Exit)
            {
                if (operation.From == ControllerLocator.AnyState || operation.From == ControllerLocator.Entry)
                {
                    return OperationResult.Fail("AnyState / Entry から Exit への遷移は作れません");
                }
                var fromState = ControllerLocator.FindState(root, operation.From, out error);
                if (fromState == null)
                {
                    return OperationResult.Fail(error);
                }
                transition = fromState.AddExitTransition();
            }
            else
            {
                var toState = ControllerLocator.FindState(root, operation.To, out error);
                if (toState == null)
                {
                    return OperationResult.Fail(error);
                }
                if (operation.From == ControllerLocator.AnyState)
                {
                    transition = root.AddAnyStateTransition(toState);
                }
                else if (operation.From == ControllerLocator.Entry)
                {
                    transition = root.AddEntryTransition(toState);
                }
                else
                {
                    var fromState = ControllerLocator.FindState(root, operation.From, out error);
                    if (fromState == null)
                    {
                        return OperationResult.Fail(error);
                    }
                    transition = fromState.AddTransition(toState);
                }
            }

            Apply(transition, operation);
            return OperationResult.Ok($"遷移 {operation.From} → {operation.To} を追加しました");
        }

        /// <summary> From/Toに一致する遷移（複数ならIndex番目）を削除する </summary>
        public static OperationResult Remove(AnimatorController controller, ControllerOperation operation)
        {
            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out var error);
            if (root == null)
            {
                return OperationResult.Fail(error);
            }
            var transition = Find(root, operation, out error);
            if (transition == null)
            {
                return OperationResult.Fail(error);
            }

            if (operation.From == ControllerLocator.AnyState)
            {
                root.RemoveAnyStateTransition((AnimatorStateTransition)transition);
            }
            else if (operation.From == ControllerLocator.Entry)
            {
                root.RemoveEntryTransition(transition as AnimatorTransition);
            }
            else
            {
                ControllerLocator.FindState(root, operation.From, out _).RemoveTransition((AnimatorStateTransition)transition);
            }
            return OperationResult.Ok($"遷移 {operation.From} → {operation.To} を削除しました");
        }

        /// <summary> From/Toに一致する遷移（複数ならIndex番目）の設定と条件を変更する </summary>
        public static OperationResult Set(AnimatorController controller, ControllerOperation operation)
        {
            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out var error);
            if (root == null)
            {
                return OperationResult.Fail(error);
            }
            var transition = Find(root, operation, out error);
            if (transition == null)
            {
                return OperationResult.Fail(error);
            }
            if (operation.Conditions != null && !ValidateConditions(controller, operation.Conditions, out error))
            {
                return OperationResult.Fail(error);
            }

            Apply(transition, operation);
            return OperationResult.Ok($"遷移 {operation.From} → {operation.To} を更新しました");
        }

        /// <summary> From/To/Indexで遷移を1件に絞る </summary>
        private static AnimatorTransitionBase Find(AnimatorStateMachine root, ControllerOperation operation, out string error)
        {
            var matches = ControllerLocator.FindTransitions(root, operation.From, operation.To, out error);
            if (matches == null)
            {
                return null;
            }
            if (operation.Index >= matches.Count)
            {
                error = $"遷移が見つかりません: {operation.From} → {operation.To}（Index={operation.Index}、一致{matches.Count}件）";
                return null;
            }
            return matches[operation.Index];
        }

        /// <summary> 指定された項目だけを遷移に反映する。Entry遷移は条件だけ反映する </summary>
        private static void Apply(AnimatorTransitionBase transition, ControllerOperation operation)
        {
            if (operation.Conditions != null)
            {
                transition.conditions = operation.Conditions
                    .Select(condition => new AnimatorCondition { mode = condition.Mode, parameter = condition.Parameter, threshold = condition.Threshold })
                    .ToArray();
            }
            if (!(transition is AnimatorStateTransition stateTransition))
            {
                return;
            }

            if (operation.HasExitTime.HasValue)
            {
                stateTransition.hasExitTime = operation.HasExitTime.Value;
            }
            if (operation.ExitTime.HasValue)
            {
                stateTransition.exitTime = operation.ExitTime.Value;
            }
            if (operation.Duration.HasValue)
            {
                stateTransition.duration = operation.Duration.Value;
            }
            if (operation.Offset.HasValue)
            {
                stateTransition.offset = operation.Offset.Value;
            }
            if (operation.HasFixedDuration.HasValue)
            {
                stateTransition.hasFixedDuration = operation.HasFixedDuration.Value;
            }
            if (operation.InterruptionSource.HasValue)
            {
                stateTransition.interruptionSource = operation.InterruptionSource.Value;
            }
            if (operation.OrderedInterruption.HasValue)
            {
                stateTransition.orderedInterruption = operation.OrderedInterruption.Value;
            }
            if (operation.CanTransitionToSelf.HasValue)
            {
                stateTransition.canTransitionToSelf = operation.CanTransitionToSelf.Value;
            }
        }

        /// <summary> 条件が参照するパラメータの存在と、パラメータ型とModeの組み合わせを確認する </summary>
        private static bool ValidateConditions(AnimatorController controller, List<ConditionSpec> conditions, out string error)
        {
            error = null;
            var parameters = controller.parameters;
            foreach (var condition in conditions)
            {
                var parameter = parameters.FirstOrDefault(candidate => candidate.name == condition.Parameter);
                if (parameter == null)
                {
                    error = $"条件のパラメータが見つかりません: {condition.Parameter}（候補: {string.Join(", ", parameters.Select(candidate => candidate.name))}）";
                    return false;
                }
                if (!IsModeValid(parameter.type, condition.Mode))
                {
                    error = $"パラメータ {parameter.name}({parameter.type}) に Mode={condition.Mode} は使えません";
                    return false;
                }
            }
            return true;
        }

        /// <summary> Float: Greater/Less、Int: Greater/Less/Equals/NotEqual、Bool/Trigger: If/IfNot のみ </summary>
        private static bool IsModeValid(AnimatorControllerParameterType type, AnimatorConditionMode mode)
        {
            switch (type)
            {
                case AnimatorControllerParameterType.Float:
                    return mode == AnimatorConditionMode.Greater || mode == AnimatorConditionMode.Less;
                case AnimatorControllerParameterType.Int:
                    return mode != AnimatorConditionMode.If && mode != AnimatorConditionMode.IfNot;
                default:
                    return mode == AnimatorConditionMode.If || mode == AnimatorConditionMode.IfNot;
            }
        }
    }
}
