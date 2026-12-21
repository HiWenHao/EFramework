/*
 * ================================================
 * Describe:        This script is used to show the resource detection overview. Let's thank LiangZG!!!!!
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2024-06-06 15:29:21
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-21 13:15:00
 * ScriptVersion:   0.1
 * ===============================================
*/

using EasyFramework.Edit;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.AssetChecker
{
    internal class ConfigSettingPanel : OverviewPanelBase
    {
        bool _openModel;
        bool _openColor;
        bool _openEffect;

        internal override void Initialize()
        {
            _openModel = true;
            _openColor = true;
            _openEffect = true;
            Tabs = new string[0];
            ObjectInfoList = new string[0];
            base.Initialize();
        }

        internal override void OnGUI()
        {
            base.OnGUI();
            _openModel = EditorGUILayout.BeginFoldoutHeaderGroup(_openModel, LC.Combine("Core.ModelInfoSettings"));
            if (_openModel)
            {
                // C05-14：Reset 默认值统一走 AssetsCheckerConfig 的单一数据源（原硬编码 60/50000 与代码默认不一致）
                AssetsCheckerConfig.ModelMaxBones = DrawIntInfo("      " + LC.Combine("Core.ModelMaxBone"), AssetsCheckerConfig.ModelMaxBones, AssetsCheckerConfig.DefaultModelMaxBones);
                AssetsCheckerConfig.ModelMaxTriangs = DrawIntInfo("      " + LC.Combine("Core.ModelMaxTriangular"), AssetsCheckerConfig.ModelMaxTriangs, AssetsCheckerConfig.DefaultModelMaxTriangs);
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.Separator();

            _openEffect = EditorGUILayout.BeginFoldoutHeaderGroup(_openEffect, LC.Combine("Core.EffectsInfoSettings"));
            if (_openEffect)
            {
                // C05-14：同上（原硬编码 15/1000 与代码默认 15/500 不一致；复核后代码默认已对齐随包 XML 的 1000）
                AssetsCheckerConfig.EffectMaxMatrials = DrawIntInfo("      " + LC.Combine("Core.EffectsMaxMaterials"), AssetsCheckerConfig.EffectMaxMatrials, AssetsCheckerConfig.DefaultEffectMaxMatrials);
                AssetsCheckerConfig.EffectMaxParticles = DrawIntInfo("      " + LC.Combine("Core.EffectsMaxParticle"), AssetsCheckerConfig.EffectMaxParticles, AssetsCheckerConfig.DefaultEffectMaxParticles);
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.Separator();

            _openColor = EditorGUILayout.BeginFoldoutHeaderGroup(_openColor, LC.Combine("Core.ScoreColorSettings"));
            if (_openColor)
            {
                // 按配置实际长度绘制，避免 XML 中条目少于 5 时固定索引越界
                // Draw by the actual config length to avoid out-of-range access when XML has fewer than 5 entries
                int count = Mathf.Min(AssetsCheckerConfig.ScoreColors.Length, AssetsCheckerConfig.ScoreNames.Length);
                for (int i = 0; i < count; i++)
                {
                    AssetsCheckerConfig.ScoreColors[i] = DrawColorInfo(
                        "      " + AssetsCheckerConfig.ScoreNames[i],
                        AssetsCheckerConfig.ScoreColors[i],
                        AssetsCheckerConfig.GetDefaultScoreColor(i));
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        protected override void BeforeTheRefreshButton()
        {
            if (GUILayout.Button(LC.Combine("Core.SaveConfig"), GUILayout.Width(80f)))
            {
                AssetsCheckerConfig.SaveConfig();
                EditorApplication.delayCall += AssetDatabase.Refresh;
            }
        }

        protected override void Refresh()
        {

        }

        /// <summary>
        /// 绘制Int类型设置信息
        /// </summary>
        /// <param name="infoText">信息文本</param>
        /// <param name="value">具体值</param>
        /// <param name="defaultValue">默认值</param>
        /// <returns></returns>
        int DrawIntInfo(string infoText, int value, int defaultValue)
        {
            EditorGUILayout.BeginHorizontal();
            int bones = EditorGUILayout.IntField("   " + infoText, value);
            EditorGUILayout.Space(10f, false);
            if (GUILayout.Button(LC.Combine("Reset"), GUILayout.Width(80f)))
            {
                bones = defaultValue;
            }
            EditorGUILayout.Space(8f, false);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(6f, false);

            if (bones > 0)
                return bones;
            else return 1;
        }

        /// <summary>
        /// 绘制颜色类型设置信息
        /// </summary>
        /// <param name="infoText">信息文本</param>
        /// <param name="value">具体值</param>
        /// <param name="defaultValue">默认值</param>
        /// <returns></returns>
        Color DrawColorInfo(string infoText, Color value, Color defaultValue)
        {
            EditorGUILayout.BeginHorizontal();
            Color color = EditorGUILayout.ColorField("   " + infoText, value);
            EditorGUILayout.Space(10f, false);
            if (GUILayout.Button(LC.Combine("Reset"), GUILayout.Width(80f)))
            {
                color = defaultValue;
            }
            EditorGUILayout.Space(8f, false);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(6f, false);

            return color;
        }
    }
}
