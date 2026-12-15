/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Alvin8412
 * CreationTime:    2026-10-16 20:15:50
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-10-16 20:15:50
 * ScriptVersion:   0.1
 * ================================================
 */

using System;
using System.Reflection;
using EasyFramework.Edit;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Localization.Edit
{
    public class CreateUITemplatePrefab
    {
        [MenuItem("GameObject/UI/EF/TextMeshPro - LocalizedText", false, 43)]
        static void CreateUIButtonProTmp(MenuCommand menuCommand)
        {
            var go = CreateUIObject(menuCommand, "LocalizedText(TMP)", new[] { typeof(LocalizedText) });
            if (go == null) return;

            SetUIObjectSize(go.transform, new Vector2(160f, 30f));
        }

        /// <summary>
        /// 设置UI物体尺寸
        /// </summary>
        /// <param name="trans">目标</param>
        /// <param name="size">尺寸</param>
        private static void SetUIObjectSize(Transform trans, Vector2 size)
        {
            RectTransform rect = (RectTransform)trans;
            rect.sizeDelta = size;
            rect.localPosition = Vector3.zero;
        }

        private static GameObject CreateUIObject(MenuCommand menuCommand, string name, Type[] types)
        {
            // 先把反射目标解析出来：解析失败就什么都不创建，避免在场景里留下没有 UI 运行环境的半成品对象
            MethodInfo method;
            try
            {
                Type type = Type.GetType("UnityEditor.UI.MenuOptions,UnityEditor.UI.dll", true);
                method = type.GetMethod("PlaceUIElementRoot", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e)
            {
                D.Error(LC.Format("Localization.AttachComponentFailed", types[0].Name, e.Message));
                return null;
            }

            if (method == null)
            {
                D.Error(LC.Format("Localization.AttachComponentFailed", types[0].Name, "PlaceUIElementRoot"));
                return null;
            }

            GameObject go = new GameObject(name, types);
            Undo.RegisterCreatedObjectUndo(go, $"Create {name}");

            // 以下代码通过反射获取 UGUI 中新增 UI 组件的体验：会自动构建 UI 运行环境
            try
            {
                method.Invoke(null, new object[] { go, menuCommand });
            }
            catch (Exception e)
            {
                // 对象已建好并登记了 Undo：反射调用失败必须清掉，否则场景里会留下孤儿
                Undo.DestroyObjectImmediate(go);
                // Invoke 会把目标异常包成 TargetInvocationException，其 Message 恒为固定英文，取内层才有真实原因
                D.Error(LC.Format("Localization.AttachComponentFailed", types[0].Name,
                    e.InnerException?.Message ?? e.Message));
                return null;
            }

            return go;
        }
    }
}