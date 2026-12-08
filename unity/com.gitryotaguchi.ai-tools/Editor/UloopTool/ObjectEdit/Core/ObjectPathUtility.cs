using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> 「Root/Child」形式の階層パスの生成と解決。同名の兄弟は2つ目以降を「Name[1]」で区別する </summary>
    public static class ObjectPathUtility
    {
        private static readonly Regex IndexedSegmentPattern = new Regex(@"^(.*)\[(\d+)\]$");

        /// <summary> rootからの相対パス。target==rootなら空文字。nameOfを渡すと実際の名前の代わりに使う </summary>
        public static string GetRelativePath(Transform target, Transform root, Func<Transform, string> nameOf = null)
        {
            nameOf ??= transform => transform.name;
            var segments = new List<string>();
            for (var current = target; current != null && current != root; current = current.parent)
            {
                segments.Add(GetSegment(current, GetSiblings(current), nameOf));
            }
            segments.Reverse();
            return string.Join("/", segments);
        }

        /// <summary> シーンのルートから辿った絶対パス </summary>
        public static string GetScenePath(Transform target)
        {
            var root = target.root;
            var rootSegment = GetSegment(root, root.gameObject.scene.GetRootGameObjects().Select(gameObject => gameObject.transform).ToList(), transform => transform.name);
            var relativePath = GetRelativePath(target, root);
            return string.IsNullOrEmpty(relativePath) ? rootSegment : rootSegment + "/" + relativePath;
        }

        /// <summary> parentからの相対パスで子を探す。空文字ならparent自身 </summary>
        public static Transform FindRelative(Transform parent, string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
            {
                return parent;
            }

            var current = parent;
            foreach (var segment in relativePath.Split('/'))
            {
                current = FindBySegment(GetChildren(current), segment);
                if (current == null)
                {
                    return null;
                }
            }
            return current;
        }

        /// <summary> Prefabルートからの相対パスで探す。先頭にルート名が付いていても許容する </summary>
        public static GameObject FindInPrefab(GameObject root, string objectPath)
        {
            if (string.IsNullOrEmpty(objectPath) || objectPath == root.name)
            {
                return root;
            }

            var relativePath = objectPath.StartsWith(root.name + "/") ? objectPath.Substring(root.name.Length + 1) : objectPath;
            var found = FindRelative(root.transform, relativePath);
            return found != null ? found.gameObject : null;
        }

        /// <summary> ロード済みシーンから絶対パスで探す </summary>
        public static GameObject FindInScene(string objectPath)
        {
            if (string.IsNullOrEmpty(objectPath))
            {
                return null;
            }

            var separatorIndex = objectPath.IndexOf('/');
            var rootSegment = separatorIndex < 0 ? objectPath : objectPath.Substring(0, separatorIndex);
            var relativePath = separatorIndex < 0 ? "" : objectPath.Substring(separatorIndex + 1);
            for (var sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                var scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.isLoaded)
                {
                    continue;
                }

                var root = FindBySegment(scene.GetRootGameObjects().Select(gameObject => gameObject.transform).ToList(), rootSegment);
                var found = root != null ? FindRelative(root, relativePath) : null;
                if (found != null)
                {
                    return found.gameObject;
                }
            }
            return null;
        }

        /// <summary> 同名の兄弟の中での順番に応じて「Name」「Name[1]」を返す </summary>
        private static string GetSegment(Transform target, IList<Transform> siblings, Func<Transform, string> nameOf)
        {
            var name = nameOf(target);
            var index = 0;
            foreach (var sibling in siblings)
            {
                if (sibling == target)
                {
                    break;
                }
                if (nameOf(sibling) == name)
                {
                    index++;
                }
            }
            return index == 0 ? name : $"{name}[{index}]";
        }

        /// <summary> 候補から「Name」「Name[1]」形式のセグメントに一致するものを探す </summary>
        private static Transform FindBySegment(IList<Transform> candidates, string segment)
        {
            // 名前自体が「Name[1]」の場合もあるので、まず完全一致を優先する
            var exact = candidates.FirstOrDefault(candidate => candidate.name == segment);
            if (exact != null)
            {
                return exact;
            }

            var match = IndexedSegmentPattern.Match(segment);
            if (!match.Success)
            {
                return null;
            }
            var name = match.Groups[1].Value;
            var index = int.Parse(match.Groups[2].Value);
            return candidates.Where(candidate => candidate.name == name).ElementAtOrDefault(index);
        }

        /// <summary> targetと同じ階層のTransform。親がなければシーンのルート </summary>
        private static IList<Transform> GetSiblings(Transform target)
        {
            return target.parent != null
                ? GetChildren(target.parent)
                : target.gameObject.scene.GetRootGameObjects().Select(gameObject => gameObject.transform).ToList();
        }

        /// <summary> 直下の子のリスト </summary>
        private static IList<Transform> GetChildren(Transform parent)
        {
            var children = new List<Transform>(parent.childCount);
            foreach (Transform child in parent)
            {
                children.Add(child);
            }
            return children;
        }
    }
}
