using System.Collections.Generic;
using System.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Controllerのステート・サブステートマシン・BlendTree編集 </summary>
    public static class StateEditor
    {
        private const float GridSpacingX = 250f;
        private const float GridSpacingY = 80f;
        private const int GridColumns = 3;

        /// <summary> ステートを追加する。State に「Sub/State」を指定するとサブステートマシンの中に作る </summary>
        public static OperationResult Add(AnimatorController controller, ControllerOperation operation, AnimBatchSession session)
        {
            var machine = CreateState(controller, operation, out var state, out var error);
            if (machine == null)
            {
                return OperationResult.Fail(error);
            }
            var applyError = ApplySettings(state, operation, controller, session);
            if (applyError != null)
            {
                return OperationResult.Fail(applyError);
            }
            return OperationResult.Ok($"ステート {operation.State} を追加しました");
        }

        /// <summary> ステートを削除する </summary>
        public static OperationResult Remove(AnimatorController controller, ControllerOperation operation)
        {
            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out var error);
            if (root == null)
            {
                return OperationResult.Fail(error);
            }
            var state = ControllerLocator.FindState(root, operation.State, out error);
            if (state == null)
            {
                return OperationResult.Fail(error);
            }
            var machine = ControllerLocator.FindParentMachine(root, operation.State, out _, out _);
            machine.RemoveState(state);
            return OperationResult.Ok($"ステート {operation.State} を削除しました");
        }

        /// <summary> ステートの Motion / Speed / Tag / 位置などを変更する </summary>
        public static OperationResult Set(AnimatorController controller, ControllerOperation operation, AnimBatchSession session)
        {
            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out var error);
            if (root == null)
            {
                return OperationResult.Fail(error);
            }
            var state = ControllerLocator.FindState(root, operation.State, out error);
            if (state == null)
            {
                return OperationResult.Fail(error);
            }
            var applyError = ApplySettings(state, operation, controller, session);
            if (applyError != null)
            {
                return OperationResult.Fail(applyError);
            }
            if (!string.IsNullOrEmpty(operation.NewName))
            {
                state.name = operation.NewName;
            }
            return OperationResult.Ok($"ステート {operation.State} を更新しました");
        }

        /// <summary> レイヤー（またはサブステートマシン）のデフォルトステートを設定する </summary>
        public static OperationResult SetDefault(AnimatorController controller, ControllerOperation operation)
        {
            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out var error);
            if (root == null)
            {
                return OperationResult.Fail(error);
            }
            var state = ControllerLocator.FindState(root, operation.State, out error);
            if (state == null)
            {
                return OperationResult.Fail(error);
            }
            ControllerLocator.FindParentMachine(root, operation.State, out _, out _).defaultState = state;
            return OperationResult.Ok($"デフォルトステートを {operation.State} にしました");
        }

        /// <summary> サブステートマシンを追加する。Name に「Sub/Inner」を指定すると入れ子で作る </summary>
        public static OperationResult AddSubStateMachine(AnimatorController controller, ControllerOperation operation)
        {
            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out var error);
            if (root == null)
            {
                return OperationResult.Fail(error);
            }
            if (string.IsNullOrEmpty(operation.Name))
            {
                return OperationResult.Fail("Name にサブステートマシン名を指定してください");
            }
            var parent = ControllerLocator.FindParentMachine(root, operation.Name, out var leaf, out error);
            if (parent == null)
            {
                return OperationResult.Fail(error);
            }
            parent.AddStateMachine(leaf, NextPosition(parent.stateMachines.Length + parent.states.Length, operation));
            return OperationResult.Ok($"サブステートマシン {operation.Name} を追加しました");
        }

        /// <summary> BlendTreeをMotionに持つステートを作る。同名のステートが既にあれば、そのMotionをBlendTreeに置き換える </summary>
        public static OperationResult AddBlendTree(AnimatorController controller, ControllerOperation operation, AnimBatchSession session)
        {
            if (!operation.BlendType.HasValue || string.IsNullOrEmpty(operation.BlendParameter))
            {
                return OperationResult.Fail("BlendType と BlendParameter を指定してください");
            }
            if (operation.Children == null || operation.Children.Count == 0)
            {
                return OperationResult.Fail("Children に子Motionを1つ以上指定してください");
            }

            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out var error);
            if (root == null)
            {
                return OperationResult.Fail(error);
            }
            var existing = ControllerLocator.FindState(root, operation.State, out _);
            var state = existing;
            if (state == null)
            {
                if (CreateState(controller, operation, out state, out error) == null)
                {
                    return OperationResult.Fail(error);
                }
            }

            var tree = new BlendTree
            {
                name = operation.State.Split('/').Last(),
                blendType = operation.BlendType.Value,
                blendParameter = operation.BlendParameter,
                blendParameterY = string.IsNullOrEmpty(operation.BlendParameterY) ? operation.BlendParameter : operation.BlendParameterY,
                useAutomaticThresholds = false,
                hideFlags = HideFlags.HideInHierarchy,
            };
            AssetDatabase.AddObjectToAsset(tree, controller);

            var children = new List<ChildMotion>();
            foreach (var spec in operation.Children)
            {
                var child = CreateChild(spec, operation.ControllerPath, session, out error);
                if (child.motion == null)
                {
                    return OperationResult.Fail(error);
                }
                children.Add(child);
            }
            tree.children = children.ToArray();
            state.motion = tree;
            return OperationResult.Ok($"ステート {operation.State} にBlendTree({operation.BlendType.Value})を設定しました（子{children.Count}件）");
        }

        /// <summary> ステートを作って返す。作成先のステートマシンを返し、失敗したらnull </summary>
        private static AnimatorStateMachine CreateState(AnimatorController controller, ControllerOperation operation, out AnimatorState state, out string error)
        {
            state = null;
            var root = ControllerLocator.GetStateMachine(controller, operation.Layer, out error);
            if (root == null)
            {
                return null;
            }
            if (string.IsNullOrEmpty(operation.State))
            {
                error = "State にステート名を指定してください";
                return null;
            }
            var machine = ControllerLocator.FindParentMachine(root, operation.State, out var leaf, out error);
            if (machine == null)
            {
                return null;
            }
            if (machine.states.Any(child => child.state.name == leaf))
            {
                error = $"同名のステートが既にあります: {operation.State}";
                return null;
            }

            state = machine.AddState(leaf, NextPosition(machine.states.Length + machine.stateMachines.Length, operation));
            return machine;
        }

        /// <summary> X/Yが指定されていればその位置、なければ既存の数に応じた格子状の位置を返す </summary>
        private static Vector3 NextPosition(int existingCount, ControllerOperation operation)
        {
            var x = operation.X ?? 300f + GridSpacingX * (existingCount % GridColumns);
            var y = operation.Y ?? 100f + GridSpacingY * (existingCount / GridColumns);
            return new Vector3(x, y, 0f);
        }

        /// <summary> 指定された項目だけをステートに反映する。失敗したらエラー文を返す </summary>
        private static string ApplySettings(AnimatorState state, ControllerOperation operation, AnimatorController controller, AnimBatchSession session)
        {
            if (operation.Motion != null)
            {
                if (string.IsNullOrEmpty(operation.Motion))
                {
                    state.motion = null;
                }
                else
                {
                    var motion = session.ResolveMotion(operation.ControllerPath, operation.Motion, out var error);
                    if (motion == null)
                    {
                        return error;
                    }
                    state.motion = motion;
                }
            }
            if (operation.Speed.HasValue)
            {
                state.speed = operation.Speed.Value;
            }
            if (operation.SpeedParameter != null)
            {
                if (!string.IsNullOrEmpty(operation.SpeedParameter) && controller.parameters.All(parameter => parameter.name != operation.SpeedParameter))
                {
                    return $"SpeedParameter のパラメータが見つかりません: {operation.SpeedParameter}";
                }
                state.speedParameter = operation.SpeedParameter;
                state.speedParameterActive = !string.IsNullOrEmpty(operation.SpeedParameter);
            }
            if (operation.Tag != null)
            {
                state.tag = operation.Tag;
            }
            if (operation.WriteDefaults.HasValue)
            {
                state.writeDefaultValues = operation.WriteDefaults.Value;
            }
            return null;
        }

        /// <summary> BlendTreeの子Motion1件を解決する。解決できなければmotionがnullの子とerrorを返す </summary>
        private static ChildMotion CreateChild(BlendChildSpec spec, string controllerPath, AnimBatchSession session, out string error)
        {
            var motion = session.ResolveMotion(controllerPath, spec.Motion, out error);
            return new ChildMotion
            {
                motion = motion,
                threshold = spec.Threshold,
                position = spec.Position != null && spec.Position.Length >= 2 ? new Vector2(spec.Position[0], spec.Position[1]) : Vector2.zero,
                timeScale = spec.TimeScale,
            };
        }
    }
}
