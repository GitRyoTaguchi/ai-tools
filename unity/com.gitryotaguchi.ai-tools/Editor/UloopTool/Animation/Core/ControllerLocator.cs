using System.Collections.Generic;
using System.Linq;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Controller内のレイヤー・ステート・遷移を名前で引く </summary>
    public static class ControllerLocator
    {
        public const string AnyState = "AnyState";
        public const string Entry = "Entry";
        public const string Exit = "Exit";

        private const char PathSeparator = '/';
        private const char IndexSeparator = '#';

        /// <summary> レイヤー名からステートマシンを返す。空なら0番のレイヤー </summary>
        public static AnimatorStateMachine GetStateMachine(AnimatorController controller, string layerName, out string error)
        {
            error = null;
            var layers = controller.layers;
            if (string.IsNullOrEmpty(layerName))
            {
                if (layers.Length == 0)
                {
                    error = "レイヤーがありません";
                    return null;
                }
                return layers[0].stateMachine;
            }
            foreach (var layer in layers)
            {
                if (layer.name == layerName)
                {
                    return layer.stateMachine;
                }
            }
            error = $"レイヤーが見つかりません: {layerName}（候補: {string.Join(", ", layers.Select(layer => layer.name))}）";
            return null;
        }

        /// <summary> レイヤー名のインデックスを返す。空なら0 </summary>
        public static int GetLayerIndex(AnimatorController controller, string layerName, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(layerName))
            {
                return 0;
            }
            var layers = controller.layers;
            for (var index = 0; index < layers.Length; index++)
            {
                if (layers[index].name == layerName)
                {
                    return index;
                }
            }
            error = $"レイヤーが見つかりません: {layerName}（候補: {string.Join(", ", layers.Select(layer => layer.name))}）";
            return -1;
        }

        /// <summary> 「Sub/State」「State#1」形式のパスからステートを探す </summary>
        public static AnimatorState FindState(AnimatorStateMachine root, string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path))
            {
                error = "ステート名を指定してください";
                return null;
            }

            var machine = FindParentMachine(root, path, out var leaf, out error);
            if (machine == null)
            {
                return null;
            }
            ParseIndexedName(leaf, out var name, out var index);
            var matches = machine.states.Where(child => child.state.name == name).ToList();
            if (index >= matches.Count)
            {
                error = $"ステートが見つかりません: {path}（候補: {string.Join(", ", EnumerateStates(root).Select(entry => entry.Path))}）";
                return null;
            }
            return matches[index].state;
        }

        /// <summary> 「Sub/State」の Sub までをたどったステートマシンと、末尾の名前を返す </summary>
        public static AnimatorStateMachine FindParentMachine(AnimatorStateMachine root, string path, out string leaf, out string error)
        {
            error = null;
            var segments = path.Split(PathSeparator);
            leaf = segments[segments.Length - 1];
            var machine = root;
            for (var index = 0; index < segments.Length - 1; index++)
            {
                ParseIndexedName(segments[index], out var name, out var machineIndex);
                var matches = machine.stateMachines.Where(child => child.stateMachine.name == name).ToList();
                if (machineIndex >= matches.Count)
                {
                    error = $"サブステートマシンが見つかりません: {segments[index]}（パス: {path}）";
                    return null;
                }
                machine = matches[machineIndex].stateMachine;
            }
            return machine;
        }

        /// <summary> 全ステートをパス付きで列挙する。同名の2つ目以降は「Name#1」 </summary>
        public static IEnumerable<StateEntry> EnumerateStates(AnimatorStateMachine machine, string prefix = "")
        {
            var counts = new Dictionary<string, int>();
            foreach (var child in machine.states)
            {
                counts.TryGetValue(child.state.name, out var count);
                counts[child.state.name] = count + 1;
                var name = count == 0 ? child.state.name : $"{child.state.name}{IndexSeparator}{count}";
                yield return new StateEntry(prefix + name, child.state);
            }

            var machineCounts = new Dictionary<string, int>();
            foreach (var child in machine.stateMachines)
            {
                machineCounts.TryGetValue(child.stateMachine.name, out var count);
                machineCounts[child.stateMachine.name] = count + 1;
                var name = count == 0 ? child.stateMachine.name : $"{child.stateMachine.name}{IndexSeparator}{count}";
                foreach (var entry in EnumerateStates(child.stateMachine, prefix + name + PathSeparator))
                {
                    yield return entry;
                }
            }
        }

        /// <summary> Controller内の全ステートをレイヤー問わず列挙する </summary>
        public static IEnumerable<StateEntry> EnumerateAllStates(AnimatorController controller)
        {
            foreach (var layer in controller.layers)
            {
                foreach (var entry in EnumerateStates(layer.stateMachine))
                {
                    yield return entry;
                }
            }
        }

        /// <summary> fromとtoに一致する遷移を探す。fromは AnyState / Entry / ステートのパス、toは Exit / ステートのパス（空なら全て） </summary>
        public static List<AnimatorTransitionBase> FindTransitions(AnimatorStateMachine root, string from, string to, out string error)
        {
            error = null;
            IEnumerable<AnimatorTransitionBase> candidates;
            if (from == AnyState)
            {
                candidates = root.anyStateTransitions;
            }
            else if (from == Entry)
            {
                candidates = root.entryTransitions;
            }
            else
            {
                var fromState = FindState(root, from, out error);
                if (fromState == null)
                {
                    return null;
                }
                candidates = fromState.transitions;
            }

            if (string.IsNullOrEmpty(to))
            {
                return candidates.ToList();
            }
            if (to == Exit)
            {
                return candidates.Where(transition => transition.isExit).ToList();
            }
            var toState = FindState(root, to, out error);
            return toState == null ? null : candidates.Where(transition => transition.destinationState == toState).ToList();
        }

        /// <summary> 全ステートのMotionを、BlendTreeの子も含めて列挙する </summary>
        public static IEnumerable<Motion> EnumerateMotions(AnimatorController controller)
        {
            foreach (var entry in EnumerateAllStates(controller))
            {
                foreach (var motion in Expand(entry.State.motion))
                {
                    yield return motion;
                }
            }
        }

        /// <summary> Controller内でoldMotionを使っている箇所をnewMotionに付け替える。付け替えた数を返す </summary>
        public static int ReplaceMotion(AnimatorController controller, Motion oldMotion, Motion newMotion)
        {
            var replaced = 0;
            foreach (var entry in EnumerateAllStates(controller))
            {
                replaced += ReplaceInMotion(entry.State.motion, oldMotion, newMotion, out var replacement);
                if (replacement != null)
                {
                    entry.State.motion = replacement;
                }
            }
            return replaced;
        }

        /// <summary> 名前の末尾の「#n」を取り除いて名前とインデックスにする </summary>
        public static void ParseIndexedName(string text, out string name, out int index)
        {
            name = text;
            index = 0;
            var separatorIndex = text.LastIndexOf(IndexSeparator);
            if (separatorIndex > 0 && int.TryParse(text.Substring(separatorIndex + 1), out var parsed))
            {
                name = text.Substring(0, separatorIndex);
                index = parsed;
            }
        }

        /// <summary> MotionとBlendTreeの子Motionを展開する </summary>
        private static IEnumerable<Motion> Expand(Motion motion)
        {
            if (motion == null)
            {
                yield break;
            }
            yield return motion;
            if (motion is BlendTree tree)
            {
                foreach (var child in tree.children)
                {
                    foreach (var nested in Expand(child.motion))
                    {
                        yield return nested;
                    }
                }
            }
        }

        /// <summary> motionそのもの、またはBlendTreeの子にoldMotionがあれば付け替える。motion自体が一致した場合はreplacementに新しいMotionを返す </summary>
        private static int ReplaceInMotion(Motion motion, Motion oldMotion, Motion newMotion, out Motion replacement)
        {
            replacement = null;
            if (motion == null)
            {
                return 0;
            }
            if (motion == oldMotion)
            {
                replacement = newMotion;
                return 1;
            }
            if (!(motion is BlendTree tree))
            {
                return 0;
            }

            var replaced = 0;
            var children = tree.children;
            for (var index = 0; index < children.Length; index++)
            {
                replaced += ReplaceInMotion(children[index].motion, oldMotion, newMotion, out var childReplacement);
                if (childReplacement != null)
                {
                    children[index].motion = childReplacement;
                }
            }
            if (replaced > 0)
            {
                tree.children = children;
            }
            return replaced;
        }

        /// <summary> パス付きのステート </summary>
        public readonly struct StateEntry
        {
            public string Path { get; }
            public AnimatorState State { get; }

            /// <summary> パスとステートを指定して作る </summary>
            public StateEntry(string path, AnimatorState state)
            {
                Path = path;
                State = state;
            }
        }
    }
}
