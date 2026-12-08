using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Clipを参照しているアセットを探す </summary>
    public static class ClipReferenceFinder
    {
        // Clipを参照しうるアセットの種類。Timelineなどは ScriptableObject に含まれる
        private const string CandidateFilter = "t:AnimatorController t:AnimatorOverrideController t:Prefab t:SceneAsset t:ScriptableObject";

        /// <summary> clipPathの.animを直接参照しているアセットのパス一覧。excludePathsは除外する </summary>
        public static List<string> Find(string clipPath, params string[] excludePaths)
        {
            var referrers = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets(CandidateFilter, new[] { "Assets" }))
            {
                var candidatePath = AssetDatabase.GUIDToAssetPath(guid);
                if (candidatePath == clipPath || excludePaths.Contains(candidatePath))
                {
                    continue;
                }
                if (AssetDatabase.GetDependencies(candidatePath, false).Contains(clipPath))
                {
                    referrers.Add(candidatePath);
                }
            }
            return referrers;
        }
    }
}
