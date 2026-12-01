/*
 * ================================================
 * Describe:      This script is used to .
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2023-05-15 16:26:33
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-04-01 15:54:50
 * ScriptVersion: 0.1
 * ===============================================
 */

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.EditorExpand
{
    /// <summary>
    /// A base class for creating editors that decorate Unity's built-in editor types.
    /// Credits for this class goes to its author Mr.Lior Tal.
    /// http://www.tallior.com/extending-unity-inspectors/
    /// 
    /// This version is tweaked a bit and some corner-cases were fixed.
    /// </summary>
    internal abstract class DecoratorEditorBase : Editor
    {
        // empty array for invoking methods using reflection
        private static readonly object[] EMPTY_ARRAY = new object[0];

        #region Editor Fields

        /// <summary>
        /// GunsType object for the internally used (decorated) editor.
        /// </summary>
        private System.Type _decoratedEditorType;

        /// <summary>
        /// GunsType object for the object that is edited by this editor.
        /// </summary>
        private System.Type _editedObjectType;

        // Some methods forbid using the 'targets' property and allow only the 'target' one.
        // For this purpose, keep two instances of the decorated editor type configured accordingly.
        // Example: OnSceneGUI() or OnPreviewGUI() allow only the 'target' property.
        //			If this is not respected, this error is logged:
        //			"The targets array should not be used inside OnSceneGUI or OnPreviewGUI. Use the single target property instead. UnityEditor.Editor:get_targets()"
        private Editor _editorInstanceMultiTargets;
        private Editor _editorInstanceSingleTarget;

        #endregion

        private static Dictionary<string, System.Type> _decoratedEditorTypes = new Dictionary<string, System.Type>();
        // 复合键 (装饰编辑器类型, 方法名)：同名方法在不同编辑器上对应不同 MethodInfo，单用方法名会串台
        // <para>Composite key (decorated editor type, method name): the same method name may map to
        // different MethodInfo across editors.</para>
        private static readonly Dictionary<(System.Type EditorType, string MethodName), MethodInfo> _decoratedMethods = new();

        private static Assembly _editorAssembly = Assembly.GetAssembly(typeof(Editor));

        protected Editor EditorInstanceMultiTargets
        {
            get
            {
                if (_editorInstanceMultiTargets == null && targets != null && targets.Length > 0)
                {
                    _editorInstanceMultiTargets = Editor.CreateEditor(targets, _decoratedEditorType);
                }

                if (_editorInstanceMultiTargets == null)
                {
                    Debug.LogError("Could not create editor!");
                }

                return _editorInstanceMultiTargets;
            }
        }


        protected Editor EditorInstanceSingleTarget
        {
            get
            {
                if (_editorInstanceSingleTarget == null && target != null)
                {
                    // HACK: Unity has this magic field m_AllowMultiObjectAccess that suppresses usage of SerializedObject or targets in some rare cases like OnSceneGUI.
                    // 反射内部字段在 Unity 版本升级后可能消失，需判空并降级；用 try/finally 保证字段一定恢复，
                    // 否则 CreateEditor 抛异常会污染全局编辑器状态
                    var editorType = typeof(Editor);
                    var allowField = editorType.GetField("m_AllowMultiObjectAccess",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    if (allowField == null)
                    {
                        // 字段不存在时跳过该 hack，直接创建编辑器
                        _editorInstanceSingleTarget = Editor.CreateEditor(target, _decoratedEditorType);
                    }
                    else
                    {
                        var prevValue = allowField.GetValue(null);
                        try
                        {
                            allowField.SetValue(null, true);
                            _editorInstanceSingleTarget = Editor.CreateEditor(target, _decoratedEditorType);
                        }
                        finally
                        {
                            allowField.SetValue(null, prevValue);
                        }
                    }
                }

                if (_editorInstanceSingleTarget == null)
                {
                    Debug.LogError("Could not create editor!");
                }

                return _editorInstanceSingleTarget;
            }
        }

        public DecoratorEditorBase(string editorTypeName)
        {
            if (!_decoratedEditorTypes.TryGetValue(editorTypeName, out this._decoratedEditorType))
            {
                this._decoratedEditorType =
                    _editorAssembly.GetTypes().Where(t => t.Name == editorTypeName).FirstOrDefault();
                _decoratedEditorTypes.Add(editorTypeName, this._decoratedEditorType);
            }

            Init();

            // Check CustomEditor types. 任一侧降级为 null（字段改名 / 目标无 CustomEditor）时不强行抛异常
            var originalEditedType = GetInspectedTypeFromCustomEditor(_decoratedEditorType);

            if (originalEditedType != null && _editedObjectType != null && originalEditedType != _editedObjectType)
            {
                throw new System.ArgumentException(
                    string.Format("GunsType {0} does not match the editor {1} type {2}",
                        _editedObjectType, editorTypeName, originalEditedType));
            }
        }

        /// <summary>
        /// 从类型的 CustomEditor 特性读取被检查目标类型；内部字段改名或特性缺失时返回 null（降级）
        /// <para>Read the inspected target type from a type's CustomEditor attribute; returns null
        /// when the internal field is renamed or the attribute is missing (graceful degradation).</para>
        /// </summary>
        private static System.Type GetInspectedTypeFromCustomEditor(System.Type editorType)
        {
            if (editorType == null)
                return null;
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var attributes = editorType.GetCustomAttributes(typeof(CustomEditor), true) as CustomEditor[];
            if (attributes == null || attributes.Length == 0)
                return null;
            // m_InspectedType 被 Unity 改名时 FirstOrDefault 返回 null，不再抛 InvalidOperationException
            var field = attributes.Select(editor => editor.GetType().GetField("m_InspectedType", flags))
                .FirstOrDefault(f => f != null);
            return field?.GetValue(attributes[0]) as System.Type;
        }

        private void Init()
        {
            _editedObjectType = GetInspectedTypeFromCustomEditor(this.GetType());
        }

        void OnDisable()
        {
            if (_editorInstanceMultiTargets != null)
            {
                DestroyImmediate(_editorInstanceMultiTargets);
            }

            if (_editorInstanceSingleTarget != null)
            {
                DestroyImmediate(_editorInstanceSingleTarget);
            }
        }

        /// <summary>
        /// Delegates a method call with the given name to the decorated editor instance.
        /// </summary>
        protected void CallInspectorMethod(string methodName, bool multiTargets = true)
        {
            CallInspectorMethodWithParams(multiTargets ? EditorInstanceMultiTargets : EditorInstanceSingleTarget,
                methodName, EMPTY_ARRAY);
        }

        protected void CallInspectorMethodWithParams(Editor decoratedEditorInstance, string methodName,
            params object[] args)
        {
            if (_decoratedEditorType == null)
            {
                Debug.LogError(string.Format("Could not resolve decorated editor type for method {0}", methodName));
                return;
            }

            // Add MethodInfo to cache（按类型 + 方法名复合键，避免多装饰编辑器共享同名方法时取错）
            var cacheKey = (_decoratedEditorType, methodName);
            if (!_decoratedMethods.TryGetValue(cacheKey, out MethodInfo method))
            {
                var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

                method = _decoratedEditorType.GetMethod(methodName, flags);

                if (method != null)
                    _decoratedMethods[cacheKey] = method;
                else
                    Debug.LogError(string.Format("Could not find method {0}", methodName));
            }

            if (method != null)
            {
                method.Invoke(decoratedEditorInstance, args);
            }
        }

        // Copy this method if your desired editor supports it.
        //public virtual void OnSceneGUI()
        //{
        //	CallInspectorMethod("OnSceneGUI", false);
        //}

        public virtual void OnSceneDrag(SceneView sceneView)
        {
            CallInspectorMethodWithParams(EditorInstanceMultiTargets, "OnSceneDrag", sceneView);
        }

        protected override void OnHeaderGUI()
        {
            CallInspectorMethod("OnHeaderGUI");
        }

        public override void OnInspectorGUI()
        {
            EditorInstanceMultiTargets.OnInspectorGUI();
        }

        public override void DrawPreview(Rect previewArea)
        {
            EditorInstanceMultiTargets.DrawPreview(previewArea);
        }

        public override string GetInfoString()
        {
            return EditorInstanceMultiTargets.GetInfoString();
        }

        public override GUIContent GetPreviewTitle()
        {
            return EditorInstanceMultiTargets.GetPreviewTitle();
        }

        public override bool HasPreviewGUI()
        {
            return EditorInstanceMultiTargets.HasPreviewGUI();
        }

        public override void OnInteractivePreviewGUI(Rect r, GUIStyle background)
        {
            EditorInstanceMultiTargets.OnInteractivePreviewGUI(r, background);
        }

        public override void OnPreviewGUI(Rect r, GUIStyle background)
        {
            EditorInstanceSingleTarget.OnPreviewGUI(r, background);
        }

        public override void OnPreviewSettings()
        {
            EditorInstanceMultiTargets.OnPreviewSettings();
        }

        public override void ReloadPreviewInstances()
        {
            EditorInstanceMultiTargets.ReloadPreviewInstances();
        }

        public override Texture2D RenderStaticPreview(string assetPath, Object[] subAssets, int width, int height)
        {
            return EditorInstanceMultiTargets.RenderStaticPreview(assetPath, subAssets, width, height);
        }

        public override bool RequiresConstantRepaint()
        {
            return EditorInstanceMultiTargets.RequiresConstantRepaint();
        }

        public override bool UseDefaultMargins()
        {
            return EditorInstanceMultiTargets.UseDefaultMargins();
        }
    }
}