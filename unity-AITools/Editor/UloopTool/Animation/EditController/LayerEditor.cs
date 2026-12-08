using System.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor;
using UnityEditor.Animations;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Controllerのレイヤー編集 </summary>
    public static class LayerEditor
    {
        /// <summary> レイヤーを追加する。Weight / BlendingMode も同時に指定できる </summary>
        public static OperationResult Add(AnimatorController controller, ControllerOperation operation)
        {
            if (string.IsNullOrEmpty(operation.Name))
            {
                return OperationResult.Fail("Name にレイヤー名を指定してください");
            }
            if (controller.layers.Any(layer => layer.name == operation.Name))
            {
                return OperationResult.Fail($"同名のレイヤーが既にあります: {operation.Name}");
            }

            controller.AddLayer(operation.Name);
            if (operation.Weight.HasValue || operation.BlendingMode.HasValue)
            {
                var layers = controller.layers;
                var layer = layers[layers.Length - 1];
                ApplySettings(layer, operation);
                layer.name = operation.Name;
                layers[layers.Length - 1] = layer;
                controller.layers = layers;
            }
            return OperationResult.Ok($"レイヤー {operation.Name} を追加しました");
        }

        /// <summary> レイヤーを削除する。最後の1つは削除できない </summary>
        public static OperationResult Remove(AnimatorController controller, ControllerOperation operation)
        {
            var index = ControllerLocator.GetLayerIndex(controller, operation.Layer, out var error);
            if (index < 0)
            {
                return OperationResult.Fail(error);
            }
            if (controller.layers.Length <= 1)
            {
                return OperationResult.Fail("最後のレイヤーは削除できません");
            }
            controller.RemoveLayer(index);
            return OperationResult.Ok($"レイヤー {operation.Layer} を削除しました");
        }

        /// <summary> レイヤーのWeight・BlendingMode・AvatarMask・名前を変更する </summary>
        public static OperationResult Set(AnimatorController controller, ControllerOperation operation)
        {
            var index = ControllerLocator.GetLayerIndex(controller, operation.Layer, out var error);
            if (index < 0)
            {
                return OperationResult.Fail(error);
            }

            var layers = controller.layers;
            var layer = layers[index];
            ApplySettings(layer, operation);
            if (operation.AvatarMask != null)
            {
                layer.avatarMask = string.IsNullOrEmpty(operation.AvatarMask) ? null : AssetDatabase.LoadAssetAtPath<UnityEngine.AvatarMask>(operation.AvatarMask);
                if (layer.avatarMask == null && !string.IsNullOrEmpty(operation.AvatarMask))
                {
                    return OperationResult.Fail($"AvatarMaskが見つかりません: {operation.AvatarMask}");
                }
            }
            layers[index] = layer;
            controller.layers = layers;
            return OperationResult.Ok($"レイヤー {layer.name} を更新しました");
        }

        /// <summary> Weight / BlendingMode / NewName をレイヤーに反映する </summary>
        private static void ApplySettings(AnimatorControllerLayer layer, ControllerOperation operation)
        {
            if (operation.Weight.HasValue)
            {
                layer.defaultWeight = operation.Weight.Value;
            }
            if (operation.BlendingMode.HasValue)
            {
                layer.blendingMode = operation.BlendingMode.Value;
            }
            if (!string.IsNullOrEmpty(operation.NewName))
            {
                layer.name = operation.NewName;
            }
        }
    }
}
