/*
 * ================================================
 * Describe:        This script is used to show the resource detection overview. Let's thank LiangZG!!!!!
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2024-06-06 15:29:34
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-21 13:15:00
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
    /// 模型信息面板
    /// </summary>
    internal class ModelOverviewPanel : OverviewPanelBase
    {
        int _sortName = 1;
        int _sortBond = 1;
        int _sortScore = 1;
        int _sortVertex = 1;
        int _sortTriangle = 1;

        SettingView<ModelSetting> _ruleView;
        List<ModelInformation> _showModelInfo;

        // 全量扫描结果缓存：切换筛选/切回 Overview 只做过滤，不再逐文件 LoadAssetAtPath + Instantiate
        List<ModelInformation> _allModelInfo;
        string _cacheSignature;

        internal override void Initialize()
        {
            _showModelInfo = new List<ModelInformation>();
            _ruleView = new SettingView<ModelSetting>();

            ObjectInfoList = new[]
            {
                LC.Combine("Core.ModelName"),
                LC.Combine("Core.ResourceType"),
                LC.Combine("Core.VertexCount"),
                LC.Combine("Triangular"),
                LC.Combine("Core.BoneCount"),
                LC.Combine("Core.ModelSize"),
                LC.Combine("Score")
            };
            base.Initialize();
        }

        internal override void OnDestroy()
        {
            base.OnDestroy();

            _showModelInfo.Clear();
            _showModelInfo = null;
            _allModelInfo?.Clear();
            _allModelInfo = null;
            _cacheSignature = null;
            _ruleView = null;
        }

        protected override void OnClickInfoList(int index)
        {
            if (index == 0)
            {
                _sortName *= -1;
                _showModelInfo.Sort((x, y) => x.Name.CompareTo(y.Name) * _sortName);
            }
            else if (index == 2)
            {
                _sortVertex *= -1;
                _showModelInfo.Sort((x, y) => x.VertexCount.CompareTo(y.VertexCount) * _sortVertex);
            }
            else if (index == 3)
            {
                _sortTriangle *= -1;
                _showModelInfo.Sort((x, y) => x.TriangleCount.CompareTo(y.TriangleCount) * _sortTriangle);
            }
            else if (index == 4)
            {
                _sortBond *= -1;
                _showModelInfo.Sort((x, y) => x.BondCount.CompareTo(y.BondCount) * _sortBond);
            }
            else if (index == 6)
            {
                _sortScore *= -1;
                _showModelInfo.Sort((x, y) => x.Score.CompareTo(y.Score) * _sortScore);
            }
        }

        protected override void FiltrateChanged(int index, bool fflush)
        {
            if (_showModelInfo == null || _ruleView == null) return;

            Filtrates = BuildFiltrates();
            EnsureAllModelInfo();

            _showModelInfo.Clear();
            // index 需落在 Filtrates 有效范围内（列表重建后 FiltrateIndex 可能已失效），越界一律按"全部"处理
            // OnDestroy 后 Filtrates 会被置 null，守卫本身也不能解引用它
            if (Filtrates != null && index > 0 && index < Filtrates.Length)
            {
                string desc = Filtrates[index];
                for (int i = 0; i < _allModelInfo.Count; i++)
                {
                    if (desc.Equals(_allModelInfo[i].AssetDesc))
                        _showModelInfo.Add(_allModelInfo[i]);
                }
            }
            else
            {
                _showModelInfo.AddRange(_allModelInfo);
            }

            ListCount = _showModelInfo.Count;
        }

        protected override void Refresh()
        {
            // 只有用户显式点"刷新"才丢弃缓存做全量重扫
            _allModelInfo = null;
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

        private void EnsureAllModelInfo()
        {
            #region FindAllModels
            Dictionary<ModelSetting, string[]> _fileMaps = new Dictionary<ModelSetting, string[]>();
            List<string> filePaths = new List<string>();
            StringBuilder signature = new StringBuilder();

            int _count = 0;
            if (_ruleView.Settings != null)
            {
                for (int i = 0; i < _ruleView.Settings.Count; i++)
                {
                    ModelSetting setting = _ruleView.Settings[i];
                    filePaths.Clear();
                    for (int j = 0; j < setting.Folder.Count; j++)
                    {
                        string rootFolder = setting.Folder[j];
                        if (string.IsNullOrEmpty(rootFolder)) continue;
                        // C05-17：规则引用已删除/未创建的目录时原实现直接 DirectoryNotFoundException 逃逸；
                        // 告警后跳过该目录，其余规则照常统计
                        if (!Directory.Exists(rootFolder))
                        {
                            D.Warning(LC.Format("Core.AssetCheckerFolderMissing", setting.AssetDesc, rootFolder));
                            continue;
                        }
                        // C05-16：原 "*.FBX" 大写——Windows 的 GetFiles 模式匹配不区分大小写会命中，
                        // 但 macOS/Linux 大小写敏感文件系统上匹配不到任何模型，统计恒为空
                        string[] fileArr = Directory.GetFiles(rootFolder, "*.fbx", SearchOption.AllDirectories);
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
                    _fileMaps[setting] = filePaths.ToArray();
                    // 评分依赖规则值，规则被改过必须让缓存失效
                    signature.Append(setting.AssetDesc).Append('|')
                        .Append(setting.MaxTriangs).Append('|')
                        .Append(setting.MaxBones).Append('#');
                }
            }

            string newSignature = signature.ToString();
            if (_allModelInfo != null && newSignature == _cacheSignature) return;

            int curFileIndex = 0;
            _allModelInfo = new List<ModelInformation>();
            // C05-17：扫描段包 try/finally —— 扫描中途抛异常时原实现会让进度条一直留在屏幕上；
            // 异常在 EnsureAllModelInfo 内中断 FiltrateChanged，_showModelInfo 与 ListCount 一起保持旧值、互相一致，不会越界
            try
            {
                foreach (ModelSetting msb in _fileMaps.Keys)
                {
                    string[] childFiles = _fileMaps[msb];
                    for (int i = 0; i < childFiles.Length; i++)
                    {
                        curFileIndex++;
                        EditorUtility.DisplayProgressBar(LC.Combine("Holdon"), LC.Combine("BeingProcessed"), _count > 0 ? curFileIndex / (float)_count : 0f);
                        ModelInformation mb = ParseModel(childFiles[i]);
                        mb.AssetDesc = msb.AssetDesc;

                        mb.TriangleScore = mb.TriangleCount / (float)msb.MaxTriangs;
                        mb.BondScore = mb.BondCount / (float)msb.MaxBones;
                        mb.Score = (mb.TriangleScore + mb.BondScore) * 0.5f;

                        _allModelInfo.Add(mb);
                    }
                }
                _cacheSignature = newSignature;
            }
            finally
            {
                // 无论成败都清进度条；_cacheSignature 只在完整扫描后写入（部分结果不缓存，下轮重扫）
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
            ModelInformation model = _showModelInfo[index];
            if (GUILayout.Button(model.Name, AssetCheckerStyles.Button, GUILayout.Width(140f)))
            {
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(model.FilePath);
            }

            float width = (Screen.width - 150f) / (ObjectInfoList.Length - 1);

            GUILayout.Label(model.AssetDesc, AssetCheckerStyles.Label, GUILayout.Width(width));

            SetGUIColor(model.VetexScore);
            GUILayout.Label(model.VertexCount.ToString(), AssetCheckerStyles.Label, GUILayout.Width(width));
            GUI.color = Color.white;

            SetGUIColor(model.TriangleScore);
            GUILayout.Label(model.TriangleCount.ToString(), AssetCheckerStyles.Label, GUILayout.Width(width));
            GUI.color = Color.white;

            SetGUIColor(model.BondScore);
            GUILayout.Label(model.BondCount.ToString(), AssetCheckerStyles.Label, GUILayout.Width(width));
            GUI.color = Color.white;

            GUILayout.Label($"{model.TextureSize.x} x {model.TextureSize.y}", AssetCheckerStyles.Label, GUILayout.Width(width));

            // 解析失败时计数全为 0 → Score=0 → 会被渲染成绿色「完 美」，把没测到的资产伪装成满分；
            // 解析失败必须单独标识，不走评分配色（控件数量不变，仍是一个 Label）
            if (model.Unparsed)
            {
                GUI.color = Color.gray;
                GUILayout.Label(LC.Combine("Core.Unparsed"), AssetCheckerStyles.Label, GUILayout.Width(width));
            }
            else
            {
                int lv = AssetsCheckerConfig.CalScoreLevel(model.Score);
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
        /// 解析模型数量
        /// </summary>
        private ModelInformation ParseModel(string filePath)
        {
            ModelInformation modelInfo = new ModelInformation
            {
                Name = Path.GetFileNameWithoutExtension(filePath),
                FilePath = filePath
            };

            Object resObj = AssetDatabase.LoadAssetAtPath<Object>(filePath);
            if (resObj == null)
            {
                modelInfo.Unparsed = true;
                return modelInfo;
            }

            GameObject go = Object.Instantiate(resObj) as GameObject;
            if (go == null)
            {
                modelInfo.Unparsed = true;
                return modelInfo;
            }

            try
            {
                // 原实现只取第一个 SkinnedMeshRenderer / MeshRenderer：多子网格模型的顶点与三角面被严重低估。
                // 这里遍历全部渲染器并累加，骨骼数取各蒙皮渲染器的最大值（同骨架通常一致）。
                var skins = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < skins.Length; i++)
                    ReadSkinMeshRender(skins[i], modelInfo);

                var meshes = go.GetComponentsInChildren<MeshRenderer>(true);
                for (int i = 0; i < meshes.Length; i++)
                    ReadMeshRender(meshes[i], modelInfo);
            }
            finally
            {
                // 实例只用于读网格数据，异常路径也必须销毁，否则泄漏到当前场景
                Object.DestroyImmediate(go);
            }

            return modelInfo;
        }

        /// <summary>
        /// 读取蒙皮信息（累加到 model，多渲染器时逐个调用）
        /// </summary>
        private void ReadSkinMeshRender(SkinnedMeshRenderer skin, ModelInformation model)
        {
            if (skin.sharedMesh != null)
            {
                model.VertexCount += skin.sharedMesh.vertexCount;
                model.TriangleCount += skin.sharedMesh.triangles.Length / 3;
            }

            if (skin.bones != null)
            {
                model.BondCount = Mathf.Max(model.BondCount, skin.bones.Length);
            }

            if (skin.sharedMaterial && skin.sharedMaterial.mainTexture)
            {
                Texture _tex = skin.sharedMaterial.mainTexture;
                model.TextureName = _tex.name;
                model.TextureSize = new Vector2(_tex.width, _tex.height);
            }
        }

        /// <summary>
        /// 读取网格信息（累加到 model，多渲染器时逐个调用）
        /// </summary>
        private void ReadMeshRender(MeshRenderer modelMesh, ModelInformation model)
        {
            MeshFilter meshFilter = modelMesh.GetComponent<MeshFilter>();
            if (meshFilter != null && meshFilter.sharedMesh != null)
            {
                model.VertexCount += meshFilter.sharedMesh.vertexCount;
                model.TriangleCount += meshFilter.sharedMesh.triangles.Length / 3;
            }

            if (modelMesh.sharedMaterial && modelMesh.sharedMaterial.mainTexture)
            {
                Texture mainTex = modelMesh.sharedMaterial.mainTexture;
                model.TextureName = mainTex.name;
                model.TextureSize = new Vector2(mainTex.width, mainTex.height);
            }
        }
    }
}
