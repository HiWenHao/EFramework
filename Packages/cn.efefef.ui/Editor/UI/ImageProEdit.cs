/*
 * ================================================
 * Describe:      Custom inspector for ImagePro.
 * Author:        Alvin8412
 * CreationTime:  2026-05-23 15:50:04
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-11-23 22:10:00
 * ScriptVersion: 0.3
 * ===============================================
 */

using UnityEditor;
using UnityEditor.UI;
using UnityEngine;
using EasyFramework.Edit;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 图片升级版编辑器，处理圆角与灰度材质的创建和参数同步。
    /// <para>Custom inspector for ImagePro that manages rounded and grayscale material creation and parameter sync.</para>
    /// </summary>
    [CustomEditor(typeof(ImagePro), true)]
    [CanEditMultipleObjects]
    public class ImageProEdit : ImageEditor
    {
        private SerializedProperty _cornerSize;     //  圆角弧度属性
        private SerializedProperty _materialTypes;  //  材质类型属性
        private ImageProMaterialType _imageProMaterialType; //  上次应用的材质类型

        //  编辑器预览材质缓存（圆角参数已走顶点，材质仅作 shader 载体）
        private Material _roundMaterial;
        private Material _grayMaterial;

        protected override void OnEnable()
        {
            base.OnEnable();
            _cornerSize = serializedObject.FindProperty("cornerArc");
            _materialTypes = serializedObject.FindProperty("imageProMaterialType");
            _imageProMaterialType = (ImageProMaterialType)_materialTypes.enumValueIndex;

            //  编辑态也要开启 Canvas 顶点通道，否则预览时圆角参数被合批丢弃
            foreach (Object obj in targets)
            {
                if (obj == null || !(obj is ImagePro pro)) continue;
                EnableCanvasShaderChannelsWithUndo(pro);
            }
        }

        protected override void OnDisable()
        {
            //  预览材质是非持久化对象：销毁前先把仍指向它的引用清掉，否则预制体/场景里会留下 Missing 引用
            foreach (Object obj in targets)
            {
                if (obj == null || !(obj is ImagePro pro)) continue;
                Material current = pro.material;
                if ((_roundMaterial != null && current == _roundMaterial) ||
                    (_grayMaterial != null && current == _grayMaterial))
                    pro.material = null;
            }

            if (_roundMaterial != null) DestroyImmediate(_roundMaterial);
            if (_grayMaterial != null) DestroyImmediate(_grayMaterial);
            _roundMaterial = null;
            _grayMaterial = null;

            base.OnDisable();
        }

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            serializedObject.Update();

            if (_cornerSize.floatValue < 0f)
                _cornerSize.floatValue = 0f;

            ImageProMaterialType selected = (ImageProMaterialType)EditorGUILayout.EnumPopup(
                LC.Combine("Ui.SelectMaterials"), _imageProMaterialType);
            _materialTypes.enumValueIndex = (int)selected;

            if (selected == ImageProMaterialType.Round)
                _cornerSize.floatValue = EditorGUILayout.FloatField(LC.Combine("Ui.RadiusSize"), _cornerSize.floatValue);

            bool dirty = false;
            if (selected != _imageProMaterialType)
            {
                ApplyPreviewMaterial(selected);
                dirty = true;
            }

            serializedObject.ApplyModifiedProperties();

            //  Apply 后再请求重建：此时组件字段已是最新值，OnPopulateMesh 按新类型/圆角写顶点参数。
            if (dirty)
            {
                foreach (Object obj in targets)
                {
                    if (obj == null || !(obj is ImagePro pro)) continue;
                    pro.SetVerticesDirty();
                }
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
            }

            _imageProMaterialType = selected;
        }

        //  改的是父级 Canvas 而非被检视的 ImagePro：不走 Undo / 不标脏的话改动无法撤销，Prefab Stage 下也可能不落盘
        private static void EnableCanvasShaderChannelsWithUndo(ImagePro pro)
        {
            Canvas targetCanvas = pro.canvas;
            if (targetCanvas == null) return;
            if ((targetCanvas.additionalShaderChannels & ImagePro.RequiredShaderChannels) ==
                ImagePro.RequiredShaderChannels) return;

            Undo.RecordObject(targetCanvas, "Enable Canvas Shader Channels");
            pro.EnableCanvasShaderChannels();
            EditorUtility.SetDirty(targetCanvas);
            if (PrefabUtility.IsPartOfPrefabInstance(targetCanvas))
                PrefabUtility.RecordPrefabInstancePropertyModifications(targetCanvas);
        }

        //  仅作 shader 载体切换，不写任何材质属性（圆角/灰度参数分别走顶点与固定值）
        private void ApplyPreviewMaterial(ImageProMaterialType type)
        {
            switch (type)
            {
                case ImageProMaterialType.Default:
                {
                    //  只清预览材质：用户在 Inspector 手工指定的是资产材质（持久化），不会被这里抹掉；
                    //  按「非持久化 + 预览 shader 名」判定，Inspector 重建后本实例字段为 null 也能清干净
                    Object current = m_Material != null ? m_Material.objectReferenceValue : null;
                    if (IsPreviewMaterial(current))
                        m_Material.objectReferenceValue = null;
                    break;
                }
                case ImageProMaterialType.Round:
                {
                    Shader shader = FindPreviewShader(ImagePro.RoundedRectangleShaderName);
                    if (shader == null) return;
                    if (_roundMaterial == null || _roundMaterial.shader != shader)
                    {
                        if (_roundMaterial != null) DestroyImmediate(_roundMaterial);
                        _roundMaterial = CreatePreviewMaterial(shader);
                    }
                    if (m_Material != null)
                        m_Material.objectReferenceValue = _roundMaterial;
                    break;
                }
                case ImageProMaterialType.Gray:
                {
                    Shader shader = FindPreviewShader(ImagePro.DefaultGrayShaderName);
                    if (shader == null) return;
                    if (_grayMaterial == null || _grayMaterial.shader != shader)
                    {
                        if (_grayMaterial != null) DestroyImmediate(_grayMaterial);
                        _grayMaterial = CreatePreviewMaterial(shader);
                    }
                    if (m_Material != null)
                        m_Material.objectReferenceValue = _grayMaterial;
                    break;
                }
            }
        }

        private static Shader FindPreviewShader(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
                D.Error(LC.Tr(
                    "[ UiManager ] [ ImageProEdit ] 未找到着色器 {0}，编辑器预览不可用。",
                    "[ UiManager ] [ ImageProEdit ] Shader {0} not found; the editor preview is unavailable.",
                    shaderName));
            return shader;
        }

        private static Material CreatePreviewMaterial(Shader shader)
        {
            return new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }

        private static bool IsPreviewMaterial(Object current)
        {
            if (current == null || !(current is Material mat)) return false;
            if (EditorUtility.IsPersistent(mat)) return false;
            //  场景里用户自建的同名 shader 材质不是预览材质，清掉会丢手工指定；
            //  只要求三个「不保存」标记齐全，编辑器临时材质可能被额外附加别的标记
            if ((mat.hideFlags & HideFlags.DontSave) != HideFlags.DontSave) return false;

            string shaderName = mat.shader != null ? mat.shader.name : null;
            return shaderName == ImagePro.RoundedRectangleShaderName ||
                   shaderName == ImagePro.DefaultGrayShaderName;
        }
    }
}
