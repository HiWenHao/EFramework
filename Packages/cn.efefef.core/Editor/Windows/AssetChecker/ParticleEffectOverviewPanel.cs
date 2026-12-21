/*
 * ================================================
 * Describe:        This script is used to show the resource detection overview. Let's thank LiangZG!!!!!
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2024-06-06 15:29:40
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-21 13:25:00
 * ScriptVersion:   0.1
 * ===============================================
*/

using EasyFramework.Edit;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.AssetChecker
{
    /// <summary>
    /// 粒子信息面板
    /// </summary>
    internal class ParticleEffectOverviewPanel : OverviewPanelBase
    {
        int _sortName = 1;
        int _sortScore = 1;
        int _sortTexture = 1;
        int _sortDrawCall = 1;
        int _sortParticles = 1;

        SettingView<ParticleEffectSetting> _ruleView;
        List<EffectInformation> _showEffectInfo;

        // 全量扫描结果缓存：切换筛选/切回 Overview 只做过滤，不再逐文件 LoadAssetAtPath + Instantiate
        List<EffectInformation> _allEffectInfo;
        string _cacheSignature;

        internal override void Initialize()
        {
            _showEffectInfo = new List<EffectInformation>();
            _ruleView = new SettingView<ParticleEffectSetting>();

            ObjectInfoList = new[]
            {
                LC.Combine("Core.EffectsName"),
                LC.Combine("Core.ResourceType"),
                "DrawCall",
                LC.Combine("Core.TextureCount"),
                LC.Combine("Core.ParticleCount"),
                LC.Combine("Score"),
            };
            base.Initialize();
        }

        internal override void OnDestroy()
        {
            base.OnDestroy();

            _showEffectInfo.Clear();
            _showEffectInfo = null;
            _allEffectInfo?.Clear();
            _allEffectInfo = null;
            _cacheSignature = null;
            _ruleView = null;
        }

        protected override void OnClickInfoList(int index)
        {
            if (index == 0)
            {
                _sortName *= -1;
                _showEffectInfo.Sort((x, y) => x.Name.CompareTo(y.Name) * _sortName);
            }
            else if (index == 2)
            {
                _sortDrawCall *= -1;
                _showEffectInfo.Sort((x, y) => x.DrawCallCount.CompareTo(y.DrawCallCount) * _sortDrawCall);
            }
            else if (index == 3)
            {
                _sortTexture *= -1;
                _showEffectInfo.Sort((x, y) => x.TextureCount.CompareTo(y.TextureCount) * _sortTexture);
            }
            else if (index == 4)
            {
                _sortParticles *= -1;
                _showEffectInfo.Sort((x, y) => x.ParticelCount.CompareTo(y.ParticelCount) * _sortParticles);
            }
            else if (index == 5)
            {
                _sortScore *= -1;
                _showEffectInfo.Sort((x, y) => x.Score.CompareTo(y.Score) * _sortScore);
            }
        }

        protected override void FiltrateChanged(int index, bool fflush)
        {
            if (_showEffectInfo == null || _ruleView == null) return;

            Filtrates = BuildFiltrates();
            EnsureAllEffectInfo();

            _showEffectInfo.Clear();
            // index 需落在 Filtrates 有效范围内（列表重建后 FiltrateIndex 可能已失效），越界一律按"全部"处理
            // OnDestroy 后 Filtrates 会被置 null，守卫本身也不能解引用它
            if (Filtrates != null && index > 0 && index < Filtrates.Length)
            {
                string desc = Filtrates[index];
                for (int i = 0; i < _allEffectInfo.Count; i++)
                {
                    if (desc.Equals(_allEffectInfo[i].AssetDesc))
                        _showEffectInfo.Add(_allEffectInfo[i]);
                }
            }
            else
            {
                _showEffectInfo.AddRange(_allEffectInfo);
            }

            ListCount = _showEffectInfo.Count;
        }

        protected override void Refresh()
        {
            // 只有用户显式点"刷新"才丢弃缓存做全量重扫
            _allEffectInfo = null;
            _cacheSignature = null;
            FiltrateChanged(FiltrateIndex, true);
        }

        private string[] BuildFiltrates()
        {
            List<string> filtrates = new List<string>
            {
                "ALL"
            };
            if (_ruleView.Settings != null)
            {
                for (int i = 0; i < _ruleView.Settings.Count; i++)
                    filtrates.Add(_ruleView.Settings[i].AssetDesc);
            }
            return filtrates.ToArray();
        }

        private void EnsureAllEffectInfo()
        {
            #region FindAllEffect
            List<string> filePaths = new List<string>();
            Dictionary<ParticleEffectSetting, string[]> fileMaps = new Dictionary<ParticleEffectSetting, string[]>();
            StringBuilder signature = new StringBuilder();

            float _count = 0;
            if (_ruleView.Settings != null)
            {
                for (int i = 0; i < _ruleView.Settings.Count; i++)
                {
                    ParticleEffectSetting setting = _ruleView.Settings[i];
                    filePaths.Clear();
                    for (int j = 0; j < setting.Folder.Count; j++)
                    {
                        string rootFolder = setting.Folder[j];
                        if (string.IsNullOrEmpty(rootFolder)) continue;
                        // C05-17 同构：规则目录被删/未建时告警跳过，不再 DirectoryNotFoundException 逃逸
                        if (!Directory.Exists(rootFolder))
                        {
                            D.Warning(LC.Format("Core.AssetCheckerFolderMissing", setting.AssetDesc, rootFolder));
                            continue;
                        }
                        string[] fileArr = Directory.GetFiles(rootFolder, "*.prefab", SearchOption.AllDirectories);
                        // Directory.GetFiles 返回绝对路径，AssetDatabase 只接受 Assets/... 相对路径
                        // Directory.GetFiles returns absolute paths; AssetDatabase only accepts Assets/... paths
                        for (int k = 0; k < fileArr.Length; k++)
                        {
                            filePaths.Add(ToAssetPath(fileArr[k]));
                            signature.Append(fileArr[k]).Append('|')
                                .Append(File.GetLastWriteTimeUtc(fileArr[k]).Ticks).Append(';');
                        }
                        _count += fileArr.Length;
                    }
                    fileMaps[setting] = filePaths.ToArray();
                    // 评分依赖规则值，规则被改过必须让缓存失效
                    signature.Append(setting.AssetDesc).Append('|')
                        .Append(setting.MaxMatrials).Append('|')
                        .Append(setting.MaxParticels).Append('#');
                }
            }

            string newSignature = signature.ToString();
            if (_allEffectInfo != null && newSignature == _cacheSignature) return;

            int curFileIndex = 0;
            _allEffectInfo = new List<EffectInformation>();
            // C05-17 同构：扫描段 try/finally，异常也清进度条；部分结果不写签名（下轮重扫）
            try
            {
                foreach (ParticleEffectSetting msb in fileMaps.Keys)
                {
                    string[] childFiles = fileMaps[msb];
                    for (int i = 0; i < childFiles.Length; i++)
                    {
                        curFileIndex++;
                        EditorUtility.DisplayProgressBar(LC.Combine("Holdon"), LC.Combine("BeingProcessed"), _count > 0 ? curFileIndex / _count : 0f);
                        EffectInformation _effect = ParseEffectAsset(childFiles[i]);
                        _effect.AssetDesc = msb.AssetDesc;

                        _effect.DrawCallScore = _effect.DrawCallCount / (float)msb.MaxMatrials;
                        _effect.ParticeScore = _effect.ParticelCount / (float)msb.MaxParticels;
                        _effect.Score = (_effect.DrawCallScore + _effect.ParticeScore) * 0.5f;

                        _allEffectInfo.Add(_effect);
                    }
                }
                _cacheSignature = newSignature;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            #endregion
        }

        protected override void RuleViewOnGUI()
        {
            _ruleView.OnGUI();
        }

        protected override void DrawOne(int index)
        {
            EffectInformation effect = _showEffectInfo[index];

            if (GUILayout.Button(effect.Name, AssetCheckerStyles.Button, GUILayout.MaxWidth(140f)))
            {
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(effect.FilePath);
            }

            float width = (Screen.width - 150f) / (ObjectInfoList.Length - 1);

            GUILayout.Label(effect.AssetDesc, AssetCheckerStyles.Label, GUILayout.Width(width));

            SetGUIColor(effect.DrawCallScore);
            GUILayout.Label(effect.DrawCallCount.ToString(), AssetCheckerStyles.Label, GUILayout.Width(width));
            GUI.color = Color.white;

            GUILayout.Label(effect.TextureCount.ToString(), AssetCheckerStyles.Label, GUILayout.Width(width));
            GUI.color = Color.white;

            SetGUIColor(effect.ParticeScore);
            GUILayout.Label(effect.ParticelCount.ToString(), AssetCheckerStyles.Label, GUILayout.Width(width));

            // 解析失败时计数全为 0 → Score=0 → 会被渲染成绿色「完 美」，把没测到的资产伪装成满分；
            // 解析失败必须单独标识，不走评分配色（控件数量不变，仍是一个 Label）
            if (effect.Unparsed)
            {
                GUI.color = Color.gray;
                GUILayout.Label(LC.Combine("Core.Unparsed"), AssetCheckerStyles.Label, GUILayout.Width(width));
            }
            else
            {
                int lv = AssetsCheckerConfig.CalScoreLevel(effect.Score);
                GUI.color = AssetsCheckerConfig.ScoreColors[lv];
                GUILayout.Label(AssetsCheckerConfig.ScoreNames[lv], AssetCheckerStyles.Label, GUILayout.Width(width));
            }

            GUI.color = Color.white;
        }

        /// <summary>
        /// 将绝对路径转换为 AssetDatabase 可识别的 Assets 相对路径
        /// <para>Convert an absolute path to an Assets-relative path accepted by AssetDatabase.</para>
        /// </summary>
        private static string ToAssetPath(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return fullPath;

            string normalized = fullPath.Replace('\\', '/');
            string dataPath = Application.dataPath.Replace('\\', '/');
            if (normalized.StartsWith(dataPath, System.StringComparison.OrdinalIgnoreCase))
                return "Assets" + normalized[dataPath.Length..];
            return normalized;
        }

        /// <summary>
        /// 分析粒子特效
        /// </summary>
        private EffectInformation ParseEffectAsset(string filePath)
        {
            EffectInformation effect = new EffectInformation
            {
                Name = Path.GetFileName(filePath),
                FilePath = filePath
            };

            Object obj = AssetDatabase.LoadAssetAtPath<Object>(filePath);
            if (obj == null)
            {
                effect.Unparsed = true;
                return effect;
            }

            GameObject go = Object.Instantiate(obj) as GameObject;
            if (go == null)
            {
                effect.Unparsed = true;
                return effect;
            }

            ParticleSystem[] particleArr = go.GetComponentsInChildren<ParticleSystem>();

            Dictionary<string, bool> materialsDic = new Dictionary<string, bool>();
            Dictionary<string, bool> texturesDic = new Dictionary<string, bool>();
            int particels = 0;
            for (int i = 0; i < particleArr.Length; i++)
            {
                Renderer renderer = particleArr[i].GetComponent<Renderer>();
                if (renderer == null) continue;
                Material mat = renderer.sharedMaterial;
                if (mat != null)
                {
                    materialsDic[mat.name] = true;
                    if (mat.mainTexture != null)
                        texturesDic[mat.mainTexture.name] = true;
                }
                particels += particleArr[i].main.maxParticles;
            }
            effect.DrawCallCount = materialsDic.Count;
            effect.TextureCount = texturesDic.Count;
            effect.ParticelCount = particels;
            Object.DestroyImmediate(go);
            return effect;
        }
    }
}
