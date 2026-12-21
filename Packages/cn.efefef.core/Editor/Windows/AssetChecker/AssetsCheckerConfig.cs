/*
 * ================================================
 * Describe:        This script is used to show the resource detection overview. Let's thank LiangZG!!!!!
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2024-06-06 15:29:13
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-21 13:15:00
 * ScriptVersion:   0.1
 * ===============================================
*/

using System;
using System.Globalization;
using System.IO;
using System.Xml;
using UnityEngine;

namespace EasyFramework.Edit.Windows.AssetChecker
{
    /// <summary>
    /// 检查器配置
    /// </summary>
    internal static class AssetsCheckerConfig
    {
        private static string _assetsPath;

        // 评分等级数量与 CalScoreLevel 的返回值范围（0~4）保持一致
        // Keep in sync with the 0~4 range returned by CalScoreLevel
        private const int ScoreLevelCount = 5;

        private static readonly Color[] DefaultScoreColors =
        {
            Color.green,
            new Color(1.0f, .85f, 0.0f),
            new Color(1.0f, 0.5f, 0.0f),
            new Color(1.0f, 0.4f, 0.4f),
            new Color(0.6f, 0.0f, 0.0f)
        };

        private static readonly string[] DefaultScoreNames =
        {
            "完 美", "优 秀", "合 格", "超 标", "想起飞?"
        };

        internal static Color[] ScoreColors { get; set; } = (Color[])DefaultScoreColors.Clone();

        internal static int ModelMaxBones { get; set; } = 60;
        internal static int ModelMaxTriangs { get; set; } = 5000;

        internal static int EffectMaxMatrials { get; set; } = 15;
        internal static int EffectMaxParticles { get; set; } = 1000;

        // C05-14：Reset 默认值的单一数据源。原 ConfigSettingPanel 各处硬编码（50000/1000），
        // 与这里的代码默认值（5000/1000）不一致，用户无法判断哪个才是"默认"
        // 复核补记（2026-12-21）：随包 AssetCheckerConfigs.xml 的 MaxParticles 是 1000，Initialize 会用它覆盖静态默认值；
        // 代码默认与 Default* 一并对齐到 1000，三处（代码 / Reset 目标 / XML）统一，运行时与改动前一致
        internal static int DefaultModelMaxBones => 60;
        internal static int DefaultModelMaxTriangs => 5000;
        internal static int DefaultEffectMaxMatrials => 15;
        internal static int DefaultEffectMaxParticles => 1000;

        internal static string[] ScoreNames { get; private set; } = (string[])DefaultScoreNames.Clone();

        /// <summary>
        /// 获取评分等级对应的默认颜色（供配置面板 Reset 使用）
        /// <para>Get the default color of a score level, used by the config panel's Reset button.</para>
        /// </summary>
        /// <param name="index">评分等级 / Score level</param>
        /// <returns>默认颜色 / Default color</returns>
        internal static Color GetDefaultScoreColor(int index)
        {
            return index >= 0 && index < DefaultScoreColors.Length ? DefaultScoreColors[index] : Color.white;
        }

        // 注意：本类只保留纯配置数据，不要放 GUIStyle 等 GUI 对象。
        // GUI.skin 只能在 OnGUI 内访问，放进静态字段初始化器会在「打开窗口但还没进 OnGUI」时抛
        // ArgumentException: You can only call GUI functions from inside OnGUI。
        // 界面样式统一走 AssetCheckerStyles（懒创建）。

        /// <summary>
        /// 计算评分
        /// </summary>
        /// <param name="score"></param>
        internal static int CalScoreLevel(float score)
        {
            int offset = (int)((score - 1) * 100);
            offset = offset == 0 ? 1 : offset;
            offset /= Mathf.Abs(offset);
            int lv = score > 1 ? 1 : 0;

            float offsetScore = Mathf.Abs(score - 1f);
            if (offsetScore >= 0.29f) lv = 2;
            else if (offsetScore >= 0.19f) lv = 1;

            lv = 2 + lv * offset;
            return Mathf.Clamp(lv, 0, 4);
        }

        /// <summary>
        /// 初始化配置信息
        /// </summary>
        internal static void Initialize()
        {
            _assetsPath = Path.Combine(Edit.Utility.Path.GetEfAssetsPath(), "Description/AssetCheckerConfigs.xml");

            if (!File.Exists(_assetsPath))
            {
                return;
            }

            try
            {
                XmlDocument xml = new XmlDocument();
                xml.LoadXml(File.ReadAllText(_assetsPath));

                XmlNode model = xml.SelectSingleNode("/CheckerConfigs/Model");
                if (model != null)
                {
                    if (int.TryParse(model.Attributes["MaxBones"]?.Value, out int maxBones))
                        ModelMaxBones = maxBones;
                    if (int.TryParse(model.Attributes["MaxTriangs"]?.Value, out int maxTriangs))
                        ModelMaxTriangs = maxTriangs;
                }

                XmlNode effect = xml.SelectSingleNode("/CheckerConfigs/Effect");
                if (effect != null)
                {
                    if (int.TryParse(effect.Attributes["MaxMatrials"]?.Value, out int maxMaterials))
                        EffectMaxMatrials = maxMaterials;
                    if (int.TryParse(effect.Attributes["MaxParticles"]?.Value, out int maxParticles))
                        EffectMaxParticles = maxParticles;
                }

                XmlNode common = xml.SelectSingleNode("/CheckerConfigs/Common");
                if (common == null) return;

                // 先校验长度再整体替换，保证 ScoreNames / ScoreColors 始终不少于 ScoreLevelCount 项
                // Validate length before replacing so both arrays always have at least ScoreLevelCount entries
                XmlNodeList names = common.SelectNodes("ScoreNames");
                if (names != null && names.Count >= ScoreLevelCount)
                {
                    string[] scoreNames = new string[names.Count];
                    for (int i = 0; i < names.Count; i++)
                    {
                        scoreNames[i] = names[i].Attributes?["ScoreName_" + i]?.Value
                                        ?? DefaultScoreNames[i % DefaultScoreNames.Length];
                    }
                    ScoreNames = scoreNames;
                }
                else
                    D.Warning($"[AssetsCheckerConfig] ScoreNames 数量不足 {ScoreLevelCount}，使用默认名称 / Not enough ScoreNames, using defaults");

                XmlNodeList colors = common.SelectNodes("ScoreColors");
                if (colors != null && colors.Count >= ScoreLevelCount)
                {
                    Color[] scoreColors = new Color[colors.Count];
                    for (int i = 0; i < colors.Count; i++)
                    {
                        string[] rgba = colors[i].Attributes?["ScoreColor_" + i]?.Value.Split(',');
                        // InvariantCulture：避免逗号小数分隔符的 locale 把 "0.85" 解析失败
                        scoreColors[i] = rgba != null && rgba.Length >= 3
                                         && float.TryParse(rgba[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float r)
                                         && float.TryParse(rgba[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float g)
                                         && float.TryParse(rgba[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float b)
                            ? new Color(r, g, b)
                            : DefaultScoreColors[i % DefaultScoreColors.Length];
                    }
                    ScoreColors = scoreColors;
                }
                else
                    D.Warning($"[AssetsCheckerConfig] ScoreColors 数量不足 {ScoreLevelCount}，使用默认颜色 / Not enough ScoreColors, using defaults");
            }
            catch (Exception e)
            {
                // 配置损坏/缺字段时回退内置默认值，避免解析异常导致检查器窗口崩溃
                // Fall back to built-in defaults so a corrupted config cannot crash the checker window
                ScoreColors = (Color[])DefaultScoreColors.Clone();
                ScoreNames = (string[])DefaultScoreNames.Clone();
                D.Warning($"[AssetsCheckerConfig] 加载配置失败，已回退默认值 / Failed to load config, using defaults: {e.Message}");
            }
        }

        /// <summary>
        /// 保存配置信息
        /// </summary>
        internal static void SaveConfig()
        {
            XmlDocument xml = new XmlDocument();
            XmlElement root = xml.CreateElement("CheckerConfigs");

            XmlElement modelEle = xml.CreateElement("Model");
            {
                modelEle.SetAttribute("MaxBones", ModelMaxBones.ToString());
                modelEle.SetAttribute("MaxTriangs", ModelMaxTriangs.ToString());
            }

            XmlElement effectEle = xml.CreateElement("Effect");
            {
                effectEle.SetAttribute("MaxMatrials", EffectMaxMatrials.ToString());
                effectEle.SetAttribute("MaxParticles", EffectMaxParticles.ToString());

            }

            XmlElement common = xml.CreateElement("Common");
            {
                for (int i = 0; i < ScoreNames.Length; i++)
                {
                    XmlElement scoreNames = xml.CreateElement("ScoreNames");
                    scoreNames.SetAttribute($"ScoreName_{i}", ScoreNames[i]);
                    common.AppendChild(scoreNames);
                }

                for (int i = 0; i < ScoreColors.Length; i++)
                {
                    XmlElement scoreColors = xml.CreateElement("ScoreColors");
                    // C05-15：写入侧与读取侧统一 InvariantCulture —— 读侧用 InvariantCulture.TryParse，
                    // 写侧原先用当前区域默认（逗号小数点区域会写成 "0,85"），往返后解析失败回落默认色
                    string col = string.Join(",",
                        ScoreColors[i].r.ToString("R", CultureInfo.InvariantCulture),
                        ScoreColors[i].g.ToString("R", CultureInfo.InvariantCulture),
                        ScoreColors[i].b.ToString("R", CultureInfo.InvariantCulture));
                    scoreColors.SetAttribute($"ScoreColor_{i}", col);
                    common.AppendChild(scoreColors);
                }
            }

            root.AppendChild(modelEle);
            root.AppendChild(effectEle);
            root.AppendChild(common);
            xml.AppendChild(root);
            xml.Save(_assetsPath);
        }
    }
}
