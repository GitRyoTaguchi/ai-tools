using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> 編集操作の成否とメッセージ </summary>
    public class OperationResult
    {
        public bool Success { get; }
        public string Message { get; }

        /// <summary> 生成はOk / Failから行う </summary>
        private OperationResult(bool success, string message)
        {
            Success = success;
            Message = message;
        }

        /// <summary> 成功の結果を作る </summary>
        public static OperationResult Ok(string message) => new OperationResult(true, message);
        /// <summary> 失敗の結果を作る </summary>
        public static OperationResult Fail(string message) => new OperationResult(false, message);
    }

    /// <summary> シーン/Prefabを問わずGameObjectに対して行う編集操作 </summary>
    public static class ObjectOperations
    {
        private const string AssetPrefix = "asset:";

        /// <summary> valueが配列・オブジェクトならSerializedJsonReader、それ以外はSerializedValueConverterの文字列形式として扱う </summary>
        public static OperationResult SetProperty(Object target, string propertyPath, JToken value, IEditSession session)
        {
            var serializedObject = new SerializedObject(target);
            var property = serializedObject.FindProperty(propertyPath);
            if (property == null)
            {
                return OperationResult.Fail($"プロパティが見つかりません: {propertyPath}");
            }

            // String型は「[WARN] x」のような値もそのまま入れたいので、構造化しない
            var isStructured = (value is JObject || value is JArray) && property.propertyType != SerializedPropertyType.String;
            if (isStructured)
            {
                var reader = new SerializedJsonReader(new ObjectReferenceCodec(session.Root != null ? session.Root.transform : null));
                reader.Read(property, value);
                if (reader.Errors.Count > 0)
                {
                    return OperationResult.Fail(string.Join("\n", reader.Errors));
                }
            }
            else if (!SerializedValueConverter.TryWrite(property, EditOperation.ToText(value), session.Find, out var error))
            {
                return OperationResult.Fail(error);
            }

            serializedObject.ApplyModifiedProperties();
            return OperationResult.Ok($"{target.GetType().Name}.{propertyPath} を設定しました: {DescribeValue(property, session)}");
        }

        /// <summary> 配列やクラス型は文字列形式では中身を表せないので、object-detailと同じJSON形式で表示する </summary>
        private static string DescribeValue(SerializedProperty property, IEditSession session)
        {
            if (property.propertyType != SerializedPropertyType.Generic && property.propertyType != SerializedPropertyType.ManagedReference)
            {
                return SerializedValueConverter.Read(property);
            }
            var writer = new SerializedJsonWriter(new ObjectReferenceCodec(session.Root != null ? session.Root.transform : null));
            return writer.Write(property).ToString(Formatting.None);
        }

        /// <summary> RectTransformはTransformを置き換える形で追加される </summary>
        public static Component AddComponent(GameObject target, Type type)
        {
            if (type == typeof(Transform))
            {
                return target.transform;
            }
            return Undo.AddComponent(target, type);
        }

        /// <summary> コンポーネントを削除する。Transformは削除できない </summary>
        public static OperationResult RemoveComponent(Component component)
        {
            if (component is Transform)
            {
                return OperationResult.Fail("Transformは削除できません");
            }

            var name = component.GetType().Name;
            Undo.DestroyObjectImmediate(component);
            return OperationResult.Ok($"{name} を削除しました");
        }

        /// <summary> GameObjectのactiveを切り替える </summary>
        public static OperationResult SetActive(GameObject target, bool active)
        {
            Undo.RecordObject(target, "SetActive");
            target.SetActive(active);
            return OperationResult.Ok($"{target.name} の active を {active} にしました");
        }

        /// <summary> GameObjectの名前を変える </summary>
        public static OperationResult Rename(GameObject target, string name)
        {
            Undo.RecordObject(target, "Rename");
            target.name = name;
            return OperationResult.Ok($"名前を変更しました: {name}");
        }

        /// <summary> valueが「asset:」で始まればPrefabのインスタンス化、それ以外は空のGameObject生成として扱う </summary>
        public static OperationResult AddChild(GameObject parent, string value)
        {
            GameObject child;
            if (value.StartsWith(AssetPrefix))
            {
                var assetPath = value.Substring(AssetPrefix.Length);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (prefab == null)
                {
                    return OperationResult.Fail($"Prefabが見つかりません: {assetPath}");
                }
                child = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.transform);
            }
            else
            {
                child = new GameObject(string.IsNullOrEmpty(value) ? "GameObject" : value);
                // UI配下に作ったときにレイアウトが崩れないよう、親に合わせてRectTransformにする
                if (parent.transform is RectTransform)
                {
                    child.AddComponent<RectTransform>();
                }
                child.transform.SetParent(parent.transform, false);
                child.layer = parent.layer;
            }

            Undo.RegisterCreatedObjectUndo(child, "AddChild");
            return OperationResult.Ok($"{child.name} を {parent.name} の子として追加しました");
        }

        /// <summary> GameObjectを削除する。Prefabインスタンス内の子など削除できないものは失敗として返す </summary>
        public static OperationResult Delete(GameObject target)
        {
            var name = target.name;
            try
            {
                Undo.DestroyObjectImmediate(target);
            }
            catch (InvalidOperationException exception)
            {
                return OperationResult.Fail($"{name} を削除できません: {exception.Message}");
            }
            return OperationResult.Ok($"{name} を削除しました");
        }

        /// <summary> parentがnullならシーンのルートへ移動する。siblingIndexが負なら末尾 </summary>
        public static OperationResult Reparent(GameObject target, Transform parent, int siblingIndex)
        {
            if (parent != null && parent.IsChildOf(target.transform))
            {
                return OperationResult.Fail("自分自身または子孫を親にはできません");
            }
            if (IsInsidePrefabInstance(target))
            {
                return OperationResult.Fail($"{target.name} はPrefabインスタンスの一部なので親を変更できません");
            }

            Undo.SetTransformParent(target.transform, parent, false, "Reparent");
            if (siblingIndex >= 0)
            {
                target.transform.SetSiblingIndex(siblingIndex);
            }
            return OperationResult.Ok($"{target.name} を {(parent != null ? parent.name : "ルート")} の子 (index={target.transform.GetSiblingIndex()}) にしました");
        }

        /// <summary> Prefabインスタンスのルートは、元Prefabから作り直して値のオーバーライドを引き継ぐ </summary>
        public static OperationResult Duplicate(GameObject target)
        {
            if (IsInsidePrefabInstance(target))
            {
                return OperationResult.Fail($"{target.name} はPrefabインスタンスの一部なので複製できません。インスタンスのルートを指定してください");
            }

            GameObject clone;
            var note = "";
            if (PrefabUtility.IsAnyPrefabInstanceRoot(target))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(target);
                clone = (GameObject)PrefabUtility.InstantiatePrefab(source, target.transform.parent);
                PrefabUtility.SetPropertyModifications(clone, PrefabUtility.GetPropertyModifications(target));
                if (PrefabUtility.GetAddedGameObjects(target).Count > 0 || PrefabUtility.GetAddedComponents(target).Count > 0)
                {
                    note = "（追加オブジェクト/コンポーネントのオーバーライドは複製されません）";
                }
            }
            else
            {
                clone = Object.Instantiate(target, target.transform.parent);
                clone.name = target.name;
            }

            clone.transform.SetSiblingIndex(target.transform.GetSiblingIndex() + 1);
            Undo.RegisterCreatedObjectUndo(clone, "Duplicate");
            return OperationResult.Ok($"{target.name} を複製しました{note}");
        }

        /// <summary>
        /// component/propertyPathの指定具合で戻す範囲を変える
        /// 両方: そのプロパティ / componentのみ: コンポーネント全体（追加・削除も） / どちらもなし: GameObject（追加オブジェクトなら削除）
        /// </summary>
        public static OperationResult RevertOverride(GameObject target, string componentKey, string propertyPath)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(target))
            {
                return OperationResult.Fail($"{target.name} はPrefabインスタンスではありません");
            }

            if (string.IsNullOrEmpty(componentKey))
            {
                if (PrefabUtility.IsAddedGameObjectOverride(target))
                {
                    PrefabUtility.RevertAddedGameObject(target, InteractionMode.UserAction);
                    return OperationResult.Ok($"追加された {target.name} を取り消しました");
                }
                return RevertObject(target, propertyPath);
            }

            var component = ComponentLocator.Find(target, componentKey, out _);
            if (component != null)
            {
                if (PrefabUtility.IsAddedComponentOverride(component))
                {
                    PrefabUtility.RevertAddedComponent(component, InteractionMode.UserAction);
                    return OperationResult.Ok($"追加された {componentKey} を取り消しました");
                }
                return RevertObject(component, propertyPath);
            }

            var removed = PrefabUtility.GetRemovedComponents(PrefabUtility.GetOutermostPrefabInstanceRoot(target))
                .FirstOrDefault(candidate => candidate.containingInstanceGameObject == target && candidate.assetComponent.GetType().Name == componentKey.Split('#')[0]);
            if (removed == null)
            {
                return OperationResult.Fail($"{target.name} に {componentKey} がありません");
            }
            removed.Revert();
            return OperationResult.Ok($"削除された {componentKey} を元に戻しました");
        }

        /// <summary> propertyPathが空ならオブジェクト全体、指定があればそのプロパティのオーバーライドを戻す </summary>
        private static OperationResult RevertObject(Object target, string propertyPath)
        {
            if (string.IsNullOrEmpty(propertyPath))
            {
                PrefabUtility.RevertObjectOverride(target, InteractionMode.UserAction);
                return OperationResult.Ok($"{target.name} ({target.GetType().Name}) のオーバーライドをすべて戻しました");
            }

            var property = new SerializedObject(target).FindProperty(propertyPath);
            if (property == null)
            {
                return OperationResult.Fail($"プロパティが見つかりません: {propertyPath}");
            }
            if (!property.prefabOverride)
            {
                return OperationResult.Fail($"{propertyPath} はオーバーライドされていません");
            }
            PrefabUtility.RevertPropertyOverride(property, InteractionMode.UserAction);
            return OperationResult.Ok($"{target.GetType().Name}.{propertyPath} のオーバーライドを戻しました");
        }

        /// <summary> Prefabインスタンスの内部（一番外側のルート以外）で、構造を変えられないオブジェクトか </summary>
        private static bool IsInsidePrefabInstance(GameObject target)
        {
            return PrefabUtility.IsPartOfPrefabInstance(target)
                && !PrefabUtility.IsAddedGameObjectOverride(target)
                && !PrefabUtility.IsOutermostPrefabInstanceRoot(target);
        }
    }
}
