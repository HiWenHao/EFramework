/*
 * ================================================
 * Describe:        This script is used to show the resource detection overview. Let's thank LiangZG!!!!!
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2024-06-06 15:29:55
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-21 13:25:00
 * ScriptVersion:   0.1
 * ===============================================
*/

using EasyFramework.Edit;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Edit.Windows.AssetChecker
{
    /// <summary>
    /// 贴图材质面板
    /// </summary>
    internal class TextureOverviewPanel : OverviewPanelBase
    {
        int _sortName = 1;
        int _sortWidth = 1;
        int _sortHeight = 1;
        int _sortMaxSize = 1;
        int _sortMemorySize = 1;

        SettingView<TextureSetting> _ruleView;
        List<TextureInformation> _showTextureInfo;
        Dictionary<string, TextureSetting> _settingMap;

        // 全量扫描结果缓存：切换筛选/切回 Overview 只做过滤，不再逐文件 LoadAssetAtPath + 读导入器
        List<TextureInformation> _allTextureInfo;
        string _cacheSignature;

        internal override void Initialize()
        {
            _showTextureInfo = new List<TextureInformation>();
            _ruleView = new SettingView<TextureSetting>();
            _settingMap = new Dictionary<string, TextureSetting>();
            ObjectInfoList = new[]
            {
                LC.Combine("Core.TextureName"),
                LC.Combine("Core.ResourceType"),
                LC.Combine("Width"),
                LC.Combine("Height"),
                "MipMaps",
                LC.Combine("Core.MaxSize"),
                LC.Combine("Compression"),
                LC.Combine("Memory"),
            };

            base.Initialize();
        }

        internal override void OnDestroy()
        {
            base.OnDestroy();
            _showTextureInfo.Clear();
            _showTextureInfo = null;
            _allTextureInfo?.Clear();
            _allTextureInfo = null;
            _cacheSignature = null;
            _settingMap.Clear();
            _settingMap = null;
            _ruleView = null;
        }

        protected override void OnClickInfoList(int index)
        {
            if (index == 0)
            {
                _sortName *= -1;
                _showTextureInfo.Sort((x, y) => x.Name.CompareTo(y.Name) * _sortName);
            }
            else if (index == 2)
            {
                _sortWidth *= -1;
                _showTextureInfo.Sort((x, y) => x.Width.CompareTo(y.Width) * _sortWidth);
            }
            else if (index == 3)
            {
                _sortHeight *= -1;
                _showTextureInfo.Sort((x, y) => x.Height.CompareTo(y.Height) * _sortHeight);
            }
            else if (index == 5)
            {
                _sortMaxSize *= -1;
                _showTextureInfo.Sort((x, y) => x.MaxSize.CompareTo(y.MaxSize) * _sortMaxSize);
            }
            else if (index == 7)
            {
                _sortMemorySize *= -1;
                _showTextureInfo.Sort((x, y) => x.MemorySize.CompareTo(y.MemorySize) * _sortMemorySize);
            }
        }

        protected override void FiltrateChanged(int index, bool fflush = false)
        {
            if (_showTextureInfo == null || _ruleView == null) return;

            Filtrates = BuildFiltrates();
            EnsureAllTextureInfo();

            _showTextureInfo.Clear();
            // index 需落在 Filtrates 有效范围内（列表重建后 FiltrateIndex 可能已失效），越界一律按"全部"处理
            // OnDestroy 后 Filtrates 会被置 null，守卫本身也不能解引用它
            if (Filtrates != null && index > 0 && index < Filtrates.Length)
            {
                string desc = Filtrates[index];
                for (int i = 0; i < _allTextureInfo.Count; i++)
                {
                    if (desc.Equals(_allTextureInfo[i].AssetDesc))
                        _showTextureInfo.Add(_allTextureInfo[i]);
                }
            }
            else
            {
                _showTextureInfo.AddRange(_allTextureInfo);
            }

            ListCount = _showTextureInfo.Count;
        }

        protected override void Refresh()
        {
            // 只有用户显式点"刷新"才丢弃缓存做全量重扫
            _allTextureInfo = null;
            _cacheSignature = null;
            FiltrateChanged(FiltrateIndex, true);
        }

        private string[] BuildFiltrates()
        {
            List<string> filtrates = new List<string>
            {
                "ALL"
            };

            _settingMap.Clear();
            if (_ruleView.Settings != null)
            {
                for (int i = 0; i < _ruleView.Settings.Count; i++)
                {
                    _settingMap[_ruleView.Settings[i].AssetDesc] = _ruleView.Settings[i];
                    filtrates.Add(_ruleView.Settings[i].AssetDesc);
                }
            }
            return filtrates.ToArray();
        }

        private void EnsureAllTextureInfo()
        {
            #region FindAllTextures
            List<string> filePaths = new List<string>();
            Dictionary<TextureSetting, string[]> fileMaps = new Dictionary<TextureSetting, string[]>();
            StringBuilder signature = new StringBuilder();

            int count = 0;
            if (_ruleView.Settings != null)
            {
                for (int i = 0; i < _ruleView.Settings.Count; i++)
                {
                    TextureSetting setting = _ruleView.Settings[i];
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
                        string[] fileArr = Directory.GetFiles(rootFolder, "*.jpg", SearchOption.AllDirectories);
                        // Directory.GetFiles 返回绝对路径，AssetImporter 只接受 Assets/... 相对路径
                        // Directory.GetFiles returns absolute paths; AssetImporter only accepts Assets/... paths
                        for (int k = 0; k < fileArr.Length; k++)
                        {
                            filePaths.Add(ToAssetPath(fileArr[k]));
                            AppendFileSignature(signature, fileArr[k]);
                        }
                        count += fileArr.Length;

                        fileArr = Directory.GetFiles(rootFolder, "*.png", SearchOption.AllDirectories);
                        for (int k = 0; k < fileArr.Length; k++)
                        {
                            filePaths.Add(ToAssetPath(fileArr[k]));
                            AppendFileSignature(signature, fileArr[k]);
                        }
                        count += fileArr.Length;
                    }
                    fileMaps[setting] = filePaths.ToArray();
                    // MipMaps 参与对齐判定与显示，规则被改过必须让缓存失效
                    signature.Append(setting.AssetDesc).Append('|').Append(setting.MipMaps).Append('#');
                }
            }

            string newSignature = signature.ToString();
            if (_allTextureInfo != null && newSignature == _cacheSignature) return;

            int curFileIndex = 0;
            _allTextureInfo = new List<TextureInformation>();
            // C05-17 同构：扫描段 try/finally，异常也清进度条；部分结果不写签名（下轮重扫）
            try
            {
                foreach (TextureSetting msb in fileMaps.Keys)
                {
                    string[] childFiles = fileMaps[msb];
                    for (int i = 0; i < childFiles.Length; i++)
                    {
                        curFileIndex++;
                        EditorUtility.DisplayProgressBar(LC.Combine("Holdon"), LC.Combine("Holdon"), count > 0 ? curFileIndex / (float)count : 0f);
                        TextureInformation asset = GetTextureInformation(childFiles[i]);
                        asset.AssetDesc = msb.AssetDesc;
                        _allTextureInfo.Add(asset);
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

        /// <summary>
        /// 缓存签名：文件路径 + 文件与 .meta 的最后写入时间。
        /// <para>导入设置写在 .meta 里，只看贴图文件本身的时间戳会让"改了 MipMaps/MaxSize"漏掉。</para>
        /// </summary>
        private static void AppendFileSignature(StringBuilder signature, string fullPath)
        {
            signature.Append(fullPath).Append('|')
                .Append(File.GetLastWriteTimeUtc(fullPath).Ticks).Append('|')
                .Append(File.GetLastWriteTimeUtc(fullPath + ".meta").Ticks).Append(';');
        }

        protected override void RuleViewOnGUI()
        {
            _ruleView.OnGUI();
        }

        protected override void DrawOne(int index)
        {
            TextureInformation _texture = _showTextureInfo[index];
            if (GUILayout.Button(_texture.Name, AssetCheckerStyles.Button, GUILayout.Width(140f)))
            {
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(_texture.FilePath);
            }

            float _width = (Screen.width - 150f) / (ObjectInfoList.Length - 1);
            GUILayout.Label(_texture.AssetDesc, AssetCheckerStyles.Label, GUILayout.Width(_width));

            GUILayout.Label(_texture.Width.ToString(), AssetCheckerStyles.Label, GUILayout.Width(_width));
            GUILayout.Label(_texture.Height.ToString(), AssetCheckerStyles.Label, GUILayout.Width(_width));

            GUI.color = (_settingMap.TryGetValue(_texture.AssetDesc, out var setting)
                && _texture.MipMaps != setting.MipMaps) ? Color.red : Color.white;
            GUILayout.Label(_texture.MipMaps.ToString(), AssetCheckerStyles.Label, GUILayout.Width(_width));
            GUI.color = Color.white;

            GUILayout.Label(_texture.MaxSize.ToString(), AssetCheckerStyles.Label, GUILayout.Width(_width));
            GUILayout.Label(_texture.Format, AssetCheckerStyles.Label, GUILayout.Width(_width));

            GUILayout.Label(_texture.MemoryText, AssetCheckerStyles.Label, GUILayout.Width(_width));

        }

        protected override void BeforeTheRefreshButton()
        {
            if (GUILayout.Button(LC.Combine("AlignAt") + LC.Combine("MipMaps"), GUILayout.Width(130)))
            {
                SwitchMipMaps();
            }
        }

        /// <summary>
        /// Align with MipMaps
        /// <para>对齐多级贴图</para>
        /// </summary>
        void SwitchMipMaps()
        {
            List<TextureInformation> _textures = new List<TextureInformation>();
            int skippedPackages = 0;
            for (int i = 0; i < _showTextureInfo.Count; i++)
            {
                TextureInformation info = _showTextureInfo[i];
                // 域重载/重新加载配置后映射可能缺少键值，用 TryGetValue 兜底
                // The map may miss a key after domain reload; guard with TryGetValue
                if (!_settingMap.TryGetValue(info.AssetDesc, out TextureSetting setting)) continue;
                if (info.MipMaps == setting.MipMaps) continue;

                // Packages/ 下的资产是只读的，改写导入设置既会失败也可能污染包缓存
                if (!string.IsNullOrEmpty(info.FilePath) &&
                    info.FilePath.Replace('\\', '/').StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                {
                    skippedPackages++;
                    continue;
                }

                _textures.Add(info);
            }

            if (_textures.Count == 0)
            {
                D.Warning(LC.Format("Core.MipMapsNoneToAlign", skippedPackages));
                return;
            }

            // 批量改写导入设置会触发逐个重新导入，且不可 Ctrl+Z：必须先让用户确认
            if (!EditorUtility.DisplayDialog(
                    LC.Combine("AlignAt") + LC.Combine("MipMaps"),
                    LC.Format("Core.MipMapsConfirm", _textures.Count, skippedPackages),
                    LC.Combine("Core.Continue"),
                    LC.Combine("Cancel")))
                return;

            bool cancelled = false;
            try
            {
                // 批量包裹：避免每张贴图各自触发一次完整导入流程
                AssetDatabase.StartAssetEditing();
                for (int i = 0; i < _textures.Count; i++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar(LC.Combine("Holdon"), LC.Combine("BeingProcessed"),
                            i / (float)_textures.Count))
                    {
                        cancelled = true;
                        break;
                    }

                    TextureInformation info = _textures[i];
                    if (!_settingMap.TryGetValue(info.AssetDesc, out TextureSetting setting)) continue;
                    TextureImporter texImp = AssetImporter.GetAtPath(info.FilePath) as TextureImporter;
                    if (texImp == null) continue;
                    texImp.mipmapEnabled = setting.MipMaps;
                    texImp.SaveAndReimport();
                    info.MipMaps = setting.MipMaps;
                }
            }
            finally
            {
                // 异常路径也必须成对收尾，否则 AssetDatabase 会一直处于锁定编辑状态
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }

            _textures.Clear();
            if (cancelled)
                D.Warning(LC.Combine("Core.MipMapsCancelled"));

            AssetDatabase.SaveAssets();
            EditorApplication.delayCall += AssetDatabase.Refresh;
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
        /// Get texture information
        /// <para>获取贴图文件信息</para>
        /// </summary>
        /// <param name="filePath"></param>
        private TextureInformation GetTextureInformation(string filePath)
        {
            Texture2D t2d = AssetDatabase.LoadAssetAtPath<Texture2D>(filePath);
            TextureImporter texImp = AssetImporter.GetAtPath(filePath) as TextureImporter;

            TextureInformation textrue = new TextureInformation
            {
                Name = Path.GetFileName(filePath),
                FilePath = filePath,

                Width = t2d != null ? t2d.width : 0,
                Height = t2d != null ? t2d.height : 0,
                Format = t2d != null ? t2d.format.ToString() : "Unknown",

                MipMaps = texImp != null && texImp.mipmapEnabled,
                MaxSize = texImp != null ? texImp.maxTextureSize : 0,
            };

            textrue.MemorySize = ComputeMemory(t2d != null ? t2d.format : TextureFormat.ARGB32, textrue.Width,
                textrue.Height, textrue.MipMaps);
            textrue.MemoryText = textrue.MemorySize >= 1024 ?
                string.Format("{0:F}MB", textrue.MemorySize / 1024) :
                string.Format("{0:F}KB", textrue.MemorySize);

            return textrue;
        }

        /// <summary>
        /// Compute memory.
        /// <para>计算内存大小（KB）：格式每像素字节数 × 宽 × 高，启用 mipmap 时再乘 4/3。</para>
        /// </summary>
        private float ComputeMemory(TextureFormat format, int width, int height, bool mipmaps)
        {
            float colorByte = 4;
            switch (format)
            {
                case TextureFormat.Alpha8:
                case TextureFormat.R8:
                    colorByte = 1;
                    break;
                case TextureFormat.ARGB4444:
                case TextureFormat.RGB565:
                case TextureFormat.RGBA4444:
                case TextureFormat.R16:
                case TextureFormat.RHalf:
                    colorByte = 2;
                    break;
                case TextureFormat.RGB24:
                    colorByte = 3;
                    break;
                case TextureFormat.RGBA32:
                case TextureFormat.ARGB32:
                case TextureFormat.BGRA32:
                case TextureFormat.RGB9e5Float:
                case TextureFormat.RGHalf:
                case TextureFormat.RFloat:
                    colorByte = 4;
                    break;
                case TextureFormat.RGBAHalf:
                case TextureFormat.RGFloat:
                    colorByte = 8;
                    break;
                case TextureFormat.RGBAFloat:
                    colorByte = 16;
                    break;
                // 压缩格式：按每像素比特数折算
                case TextureFormat.DXT1:
                case TextureFormat.BC4:
                case TextureFormat.ETC_RGB4:
                case TextureFormat.ETC2_RGB:
                case TextureFormat.PVRTC_RGB4:
                case TextureFormat.PVRTC_RGBA4:
                    colorByte = 0.5f;
                    break;
                case TextureFormat.DXT5:
                case TextureFormat.BC5:
                case TextureFormat.BC6H:
                case TextureFormat.BC7:
                case TextureFormat.ETC2_RGBA8:
                case TextureFormat.ASTC_4x4:
                    colorByte = 1;
                    break;
                case TextureFormat.ASTC_5x5:
                    colorByte = 0.8f;
                    break;
                case TextureFormat.ASTC_6x6:
                    colorByte = 0.56f;
                    break;
                case TextureFormat.ASTC_8x8:
                    colorByte = 0.25f;
                    break;
                case TextureFormat.ASTC_10x10:
                    colorByte = 0.16f;
                    break;
                case TextureFormat.ASTC_12x12:
                    colorByte = 0.11f;
                    break;
                case TextureFormat.PVRTC_RGB2:
                case TextureFormat.PVRTC_RGBA2:
                    colorByte = 0.25f;
                    break;
            }

            // mipmap 链约占额外 1/3
            float mipFactor = mipmaps ? 4f / 3f : 1f;
            return colorByte * width * height * mipFactor / 1024;
        }
    }
}
