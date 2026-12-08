using System.Linq;
using AITools.Editor.ObjectEdit;
using UnityEditor.Animations;
using UnityEngine;

namespace AITools.Editor.Uloop.Animation
{
    /// <summary> Controllerのパラメータ編集 </summary>
    public static class ParameterEditor
    {
        /// <summary> パラメータを追加する。Valueで既定値を設定できる </summary>
        public static OperationResult Add(AnimatorController controller, ControllerOperation operation)
        {
            if (string.IsNullOrEmpty(operation.Name) || !operation.Type.HasValue)
            {
                return OperationResult.Fail("Name と Type(Float/Int/Bool/Trigger) を指定してください");
            }
            if (controller.parameters.Any(parameter => parameter.name == operation.Name))
            {
                return OperationResult.Fail($"同名のパラメータが既にあります: {operation.Name}");
            }

            var parameter = new AnimatorControllerParameter { name = operation.Name, type = operation.Type.Value };
            if (!TrySetDefault(parameter, operation, out var error))
            {
                return OperationResult.Fail(error);
            }
            controller.AddParameter(parameter);
            return OperationResult.Ok($"パラメータ {operation.Name}({operation.Type.Value}) を追加しました");
        }

        /// <summary> パラメータを削除する。遷移条件で使っていても削除する（保存後に警告が出る） </summary>
        public static OperationResult Remove(AnimatorController controller, ControllerOperation operation)
        {
            var index = FindIndex(controller, operation.Name, out var error);
            if (index < 0)
            {
                return OperationResult.Fail(error);
            }
            controller.RemoveParameter(index);
            return OperationResult.Ok($"パラメータ {operation.Name} を削除しました");
        }

        /// <summary> パラメータの既定値と名前を変更する。名前を変えても遷移条件の参照は自動では更新されない </summary>
        public static OperationResult Set(AnimatorController controller, ControllerOperation operation)
        {
            var index = FindIndex(controller, operation.Name, out var error);
            if (index < 0)
            {
                return OperationResult.Fail(error);
            }

            var parameters = controller.parameters;
            if (!TrySetDefault(parameters[index], operation, out error))
            {
                return OperationResult.Fail(error);
            }
            if (!string.IsNullOrEmpty(operation.NewName))
            {
                parameters[index].name = operation.NewName;
            }
            controller.parameters = parameters;
            return OperationResult.Ok($"パラメータ {operation.Name} を更新しました");
        }

        /// <summary> 名前からインデックスを探す。無ければ-1と候補付きのerrorを返す </summary>
        private static int FindIndex(AnimatorController controller, string name, out string error)
        {
            error = null;
            var parameters = controller.parameters;
            for (var index = 0; index < parameters.Length; index++)
            {
                if (parameters[index].name == name)
                {
                    return index;
                }
            }
            error = $"パラメータが見つかりません: {name}（候補: {string.Join(", ", parameters.Select(parameter => parameter.name))}）";
            return -1;
        }

        /// <summary> Valueを型に合わせた既定値として設定する。Valueが空なら何もしない </summary>
        private static bool TrySetDefault(AnimatorControllerParameter parameter, ControllerOperation operation, out string error)
        {
            error = null;
            if (operation.Value == null)
            {
                return true;
            }
            try
            {
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Float:
                        parameter.defaultFloat = operation.Value.ToObject<float>();
                        break;
                    case AnimatorControllerParameterType.Int:
                        parameter.defaultInt = operation.Value.ToObject<int>();
                        break;
                    default:
                        parameter.defaultBool = operation.Value.ToObject<bool>();
                        break;
                }
                return true;
            }
            catch (System.Exception exception) when (exception is Newtonsoft.Json.JsonException || exception is System.FormatException || exception is System.InvalidCastException)
            {
                error = $"Value が {parameter.type} として解釈できません: {operation.Value}";
                return false;
            }
        }
    }
}
