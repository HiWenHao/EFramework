/*
 * ================================================
 * Describe:      This script is used to show the resource detection overview. Let's thank LiangZG!!!!!
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-06-06 15:28:48
 * ModifyAuthor:  Xiaohei.Wang(Wenhao)
 * ModifyTime:    2026-12-21 13:15:00
 * ScriptVersion: 0.1
 * ===============================================
*/

using System;
using System.Collections.Generic;
using System.Xml;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.AssetChecker
{
    /// <summary>
    /// 设置基类
    /// </summary>
    internal abstract class SettingBase
    {
        internal string AssetDesc = LC.Combine("Core.AssetsDescription");

        /// <summary>
        /// 目录
        /// </summary>
        internal List<string> Folder = new List<string>();

        /// <summary>
        /// 筛选的文件后缀
        /// </summary>
        // 新增规则时只有 Read 会赋值；无初始值会让 Write 里的 SetAttribute(name, null) 直接抛 ArgumentNullException
        internal string MatchFile = string.Empty;

        /// <summary>
        /// 信息是否展开
        /// </summary>
        internal bool IsUnfold = true;

        /// <summary>
        /// 额外的GUI绘制
        /// </summary>
        internal virtual void OnGUI() { }

        /// <summary>
        /// 保存配置
        /// </summary>
        internal virtual void Write(XmlDocument doc, XmlElement ele)
        {
            ele.SetAttribute("AssetDesc", AssetDesc);
            ele.SetAttribute("MatchFile", MatchFile);

            if (Folder.Count > 0)
            {
                for (int i = 0; i < Folder.Count; i++)
                {
                    if (string.IsNullOrEmpty(Folder[i])) continue;

                    XmlElement folderEle = doc.CreateElement("Folder");
                    folderEle.SetAttribute("Path", Folder[i]);
                    ele.AppendChild(folderEle);
                }
            }
        }

        /// <summary>
        /// 读取配置
        /// </summary>
        internal virtual void Read(XmlElement ele)
        {
            AssetDesc = ele.GetAttribute("AssetDesc");
            MatchFile = ele.GetAttribute("MatchFile");

            XmlNodeList childNodels = ele.ChildNodes;
            if (childNodels.Count > 0)
            {
                foreach (XmlNode childNode in childNodels)
                {
                    XmlElement childEle = childNode as XmlElement;
                    if (childEle != null) Folder.Add(childEle.GetAttribute("Path"));
                }
            }
            else
                Folder.Add(string.Empty);
        }

    }

    internal class TextureSetting : SettingBase
    {
        internal bool MipMaps;

        internal override void OnGUI()
        {
            GUILayout.Label("MipMaps", GUILayout.Width(100F));
            MipMaps = GUILayout.Toggle(MipMaps, LC.Combine("Open"));
        }

        internal override void Write(XmlDocument doc, XmlElement ele)
        {
            base.Write(doc, ele);

            ele.SetAttribute("MipMaps", MipMaps.ToString());
        }

        internal override void Read(XmlElement ele)
        {
            base.Read(ele);

            string minmaps = ele.GetAttribute("MipMaps");
            // 非空但非法值（如 "yes"）不应抛 FormatException 打断面板加载
            if (bool.TryParse(minmaps, out bool parsedMipmaps))
                MipMaps = parsedMipmaps;
        }
    }

    internal class ModelSetting : SettingBase
    {
        public ModelSetting()
        {
            MaxBones = AssetsCheckerConfig.ModelMaxBones;
            MaxTriangs = AssetsCheckerConfig.ModelMaxTriangs;
        }

        internal int MaxTriangs = 1;
        internal int MaxBones = 1;
        internal int MaxTextureSize;

        internal override void OnGUI()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Space(30);
            // C05-20：slider 上限取「全局上限与规则当前值」的较大者 —— 原实现用全局上限当上限，
            // 已加载规则里超过上限的值会被 IntSlider 静默钳到上限（改写用户存档的规则值）
            MaxTriangs = EditorGUILayout.IntSlider(LC.Combine("Core.ModelMaxTriangularCount"), MaxTriangs, 1, Mathf.Max(MaxTriangs, AssetsCheckerConfig.ModelMaxTriangs));
            GUILayout.FlexibleSpace();
            MaxBones = EditorGUILayout.IntSlider(LC.Combine("Core.ModelMaxBoneCount"), MaxBones, 1, Mathf.Max(MaxBones, AssetsCheckerConfig.ModelMaxBones));
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 保存模型设置配置
        /// </summary>
        internal override void Write(XmlDocument doc, XmlElement ele)
        {
            base.Write(doc, ele);

            ele.SetAttribute("MaxTriang", MaxTriangs.ToString());
            ele.SetAttribute("MaxBones", MaxBones.ToString());
            ele.SetAttribute("MaxTextrueSize", MaxTextureSize.ToString());
        }

        internal override void Read(XmlElement ele)
        {
            base.Read(ele);

            // 缺字段/非法值保留构造函数给出的默认值，避免 FormatException
            // Keep constructor defaults when an attribute is missing or malformed
            if (int.TryParse(ele.GetAttribute("MaxTriang"), out int maxTriang))
                MaxTriangs = maxTriang;
            if (int.TryParse(ele.GetAttribute("MaxBones"), out int maxBones))
                MaxBones = maxBones;
            if (int.TryParse(ele.GetAttribute("MaxTextrueSize"), out int maxTextureSize))
                MaxTextureSize = maxTextureSize;
        }
    }

    internal class ParticleEffectSetting : SettingBase
    {
        public ParticleEffectSetting()
        {
            MaxMatrials = AssetsCheckerConfig.EffectMaxMatrials;
            MaxParticels = AssetsCheckerConfig.EffectMaxParticles;
        }

        internal int MaxMatrials;
        internal int MaxParticels;

        internal override void OnGUI()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Space(30);
            // C05-20：与 ModelSetting 同口径 —— 上限不静默改写已加载规则的值
            MaxMatrials = EditorGUILayout.IntSlider(LC.Combine("Core.EffectsMaxMaterialsCount"), MaxMatrials, 1, Mathf.Max(MaxMatrials, AssetsCheckerConfig.EffectMaxMatrials));
            GUILayout.FlexibleSpace();
            MaxParticels = EditorGUILayout.IntSlider(LC.Combine("Core.EffectsMaxParticleCount"), MaxParticels, 1, Mathf.Max(MaxParticels, AssetsCheckerConfig.EffectMaxParticles));
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 保存模型设置配置
        /// </summary>
        internal override void Write(XmlDocument doc, XmlElement ele)
        {
            base.Write(doc, ele);

            ele.SetAttribute("MaxMatrials", MaxMatrials.ToString());
            ele.SetAttribute("MaxParticels", MaxParticels.ToString());
        }

        internal override void Read(XmlElement ele)
        {
            base.Read(ele);

            // 同上：解析失败时保留构造函数中来自 AssetsCheckerConfig 的默认值
            // Same as above: preserve the AssetsCheckerConfig defaults on parse failure
            if (int.TryParse(ele.GetAttribute("MaxMatrials"), out int maxMatrials))
                MaxMatrials = maxMatrials;
            if (int.TryParse(ele.GetAttribute("MaxParticels"), out int maxParticels))
                MaxParticels = maxParticels;
        }
    }
}
