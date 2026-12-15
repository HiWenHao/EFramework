/*
 * ================================================
 * Describe:        升级版本的Image组件
 * Author:          Alvin8412
 * CreationTime:    2026-05-23 15:19:01
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:16:24
 * ScriptVersion:   0.3
 * ===============================================
 */

using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using EasyFramework.Managers.Assets;
using UnityEngine;
using UnityEngine.U2D;
using UnityEngine.UI;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 升级版本的Image组件，支持圆角/灰度材质与图集、网络图片的异步加载与释放。
    /// <para>Upgraded Image component with rounded/grayscale materials and async loading of atlas or remote images.</para>
    /// </summary>
    public class ImagePro : Image
    {
        /// <summary>灰度着色器名称 <para>Name of the grayscale shader</para></summary>
        public const string DefaultGrayShaderName = "UI/DefaultGray";

        /// <summary>圆角着色器名称 <para>Name of the rounded-corner shader</para></summary>
        public const string RoundedRectangleShaderName = "UI/RoundedRectangle";

        //  http 地址前缀与图集内部去重键前缀（不会与 http URL 或资源路径冲突） / HTTP address prefix and internal atlas dedup-key prefix (won't collide with HTTP URLs or resource paths)
        private const string HttpPrefix = "http";
        private const string AtlasKeyPrefix = "atlas://";

        //  圆角弧度上限、默认值与几何常量 / Rounded-corner arc cap, default value and geometry constants
        private const int MaxCornerArc = 200;
        private const float DefaultCornerArc = 10f;
        private const float HalfRatio = 0.5f;
        private const float EdgeInset = 1f;
        private const float GrayOff = 0f;
        private const float GrayOn = 1f;
        private const float MinScale = 0.0001f;

        /// <summary> 圆角参数占用的顶点通道：uv1/uv2/uv3 <para>Vertex channels used by rounded-corner parameters: uv1/uv2/uv3</para> </summary>
        public const AdditionalCanvasShaderChannels RequiredShaderChannels =
            AdditionalCanvasShaderChannels.TexCoord1
            | AdditionalCanvasShaderChannels.TexCoord2
            | AdditionalCanvasShaderChannels.TexCoord3;

        [HeaderPro("设置", "Settings", HeaderProType.Title)] [HeaderPro("资源地址", "Address")] [SerializeField]
        // 当前图片地址或图集去重键 / Current image address or atlas dedup key
        private string address;

        [HeaderPro("圆角弧度", "Corner Arc")] [SerializeField] [Range(0, MaxCornerArc)]
        // 圆角弧度 / Corner arc radius
        private float cornerArc = DefaultCornerArc;

        [HeaderPro("材质类型", "Material Type")] [SerializeField]
        // 材质类型 / Material type
        private ImageProMaterialType imageProMaterialType = ImageProMaterialType.Default;

        // 灰度属性 ID / Grayscale property ID
        private static readonly int GrayScaleAmount = Shader.PropertyToID("_GrayScaleAmount");

        // 圆角 shader 缓存 / Cached rounded-corner shader
        private static Shader _roundedRectangleShader;

        // 灰度 shader 缓存 / Cached grayscale shader
        private static Shader _defaultGrayShader;

        //  圆角参数全走顶点通道，材质无逐图状态，可全局共享；灰度只有开关两态，拆两个共享实例切换。 / Rounded-corner parameters use vertex channels only, so the material has no per-image state and can be shared globally; grayscale has only on/off states, so two shared instances are swapped
        private static Material _sharedRoundMaterial;
        private static Material _sharedGrayOnMaterial;
        private static Material _sharedGrayOffMaterial;

        // 当前灰度状态，决定引用哪个共享灰度材质 / Current grayscale state, deciding which shared grayscale material to reference
        private bool _isGray = true;

        //  上面这些静态缓存不能用 [RuntimeInitializeOnLoadMethod] 统一复位：EF.UI 是热更程序集，
        //  该特性只对打进包体的程序集生效，热更 DLL 真机不会执行（打包边界校验也会拦）。
        //  关闭域重载时上一轮残留的 shader / 材质已销毁，所有读取处都用 Unity 的 == null 判定，
        //  会被当成 null 重新查找 / 重建，因此不需要额外的复位入口。

        // mesh 遍历复用，避免逐顶点 GC / Reused while iterating the mesh to avoid per-vertex GC
        private UIVertex _vertexScratch;
        // HTTP 下载取消令牌 / Cancellation token for the HTTP download
        private CancellationTokenSource _loadCts;
        // 当前资源加载句柄，换图/销毁时释放 / Current asset handle, released on image change/destruction
        private IDisposable _assetHandle;
        // 当前 sprite 是否由 HTTP 下载生成（纹理归本组件所有） / Whether the current sprite came from an HTTP download (texture owned by this component)
        private bool _isHttpSprite;
        // 当前 sprite 是否来自图集，用于区分同名的地址键 / Whether the current sprite is from an atlas, to disambiguate identically named address keys
        private bool _isAtlasSprite;

        /// <summary>
        /// 默认纹理下载器 —— 所有 <see cref="ImagePro"/> 实例共享。通过 <see cref="SetTextureDownloader"/> 替换
        /// <para>Default texture downloader shared by all <see cref="ImagePro"/> instances; replace via <see cref="SetTextureDownloader"/></para>
        /// </summary>
        public static Func<string, CancellationToken, UniTask<Texture2D>> DefaultTextureDownloader
        {
            get;
            private set;
        } = DefaultLoadTextureAsync;

        /// <summary>圆角弧度 <para>Corner arc radius</para></summary>
        public float CornerArc
        {
            get => cornerArc;
            set
            {
                cornerArc = Mathf.Clamp(value, 0f, MaxCornerArc);
                if (imageProMaterialType == ImageProMaterialType.Round)
                    SetVerticesDirty();
            }
        }

        protected override void Awake()
        {
            base.Awake();
            EnableCanvasShaderChannels();
            ApplyMaterialType();
        }

        protected override void OnCanvasHierarchyChanged()
        {
            base.OnCanvasHierarchyChanged();
            EnableCanvasShaderChannels();
        }

        protected override void OnDestroy()
        {
            CancelLoading();
            //  共享材质为静态缓存，不随单个组件销毁，故此处不再 Destroy。
            UnloadInternal();
            base.OnDestroy();
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            if (imageProMaterialType != ImageProMaterialType.Round) return;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            base.OnPopulateMesh(vh);
            if (imageProMaterialType != ImageProMaterialType.Round) return;

            //  逐顶点写入圆角参数。position 是相对 pivot 的本地坐标，减去 center 得相对中心坐标；
            //  UV 通道不受 Canvas batching 变换，位移/缩放/图集都不会污染它。
            Rect rect = rectTransform.rect;
            float width = Mathf.Abs(rect.width);
            float height = Mathf.Abs(rect.height);
            Vector2 center = rect.center;
            Vector2 halfSize = new Vector2(width, height) * HalfRatio;
            float radius = CheckConnerArc(rect);
            float pixelWidth = CalculatePixelWidth();

            int count = vh.currentVertCount;
            for (int i = 0; i < count; i++)
            {
                vh.PopulateUIVertex(ref _vertexScratch, i);
                Vector2 localPos = (Vector2)_vertexScratch.position - center;
                _vertexScratch.uv1 = localPos;
                _vertexScratch.uv2 = halfSize;
                _vertexScratch.uv3 = new Vector2(radius, pixelWidth);
                vh.SetUIVertex(_vertexScratch, i);
            }
        }

        #region 内部函数 - Private Functions

        //  按当前材质类型创建并应用材质 / Create and apply the material per the current material type
        private void ApplyMaterialType()
        {
            switch (imageProMaterialType)
            {
                case ImageProMaterialType.Default:
                    //  默认 UI 材质是全局共享的，交给 Graphic 自己处理。从 Round/Gray 切回时必须清掉共享材质引用，
                    //  否则会残留旧材质；用户在 Inspector 里指定的材质不能动。
                    if (m_Material == _sharedRoundMaterial || m_Material == _sharedGrayOnMaterial ||
                        m_Material == _sharedGrayOffMaterial)
                        material = null;
                    return;
                case ImageProMaterialType.Round:
                {
                    Shader shader = GetShader(RoundedRectangleShaderName, ref _roundedRectangleShader);
                    if (shader == null)
                        return;

                    if (_sharedRoundMaterial == null)
                        _sharedRoundMaterial = new Material(shader);
                    material = _sharedRoundMaterial;
                    SetVerticesDirty();
                    break;
                }
                case ImageProMaterialType.Gray:
                {
                    Shader shader = GetShader(DefaultGrayShaderName, ref _defaultGrayShader);
                    if (shader == null)
                        return;

                    material = GetSharedGrayMaterial(_isGray);
                    break;
                }
            }
        }

        //  查找并缓存 shader，缺失时报错 / Find and cache a shader, log an error if missing
        private Shader GetShader(string shaderName, ref Shader cache)
        {
            if (cache != null)
                return cache;

            cache = Shader.Find(shaderName);
            if (cache == null)
                D.Error($"[ UiManager ] [ ImagePro ] {gameObject.name} shader {shaderName} not found");
            return cache;
        }

        //  检查圆角弧度，不能超过短边的一半；rect 由调用方传入，避免重复读 rectTransform.rect / Clamp the corner arc to at most half the shorter side; the caller passes rect to avoid re-reading rectTransform.rect
        private float CheckConnerArc(Rect rect)
        {
            //  shader 使用 RectTransform 本地坐标，因此这里也用本地尺寸，不再乘 lossyScale
            float edgeSize = Mathf.Min(Mathf.Abs(rect.width), Mathf.Abs(rect.height));
            float maxConnerSize = edgeSize * HalfRatio - EdgeInset;
            return Mathf.Clamp(cornerArc, 0f, Mathf.Max(0f, maxConnerSize));
        }

        //  灰度材质只有开关两态，用两个静态共享实例切换，避免 clone 材质打断合批。 / Grayscale has only on/off states; two static shared instances are swapped to avoid cloning materials and breaking batching
        private Material GetSharedGrayMaterial(bool isGray)
        {
            if (isGray)
            {
                if (_sharedGrayOnMaterial == null)
                {
                    _sharedGrayOnMaterial = new Material(_defaultGrayShader);
                    //  显式写入开启值，不依赖 shader 的属性默认值（默认被改动时置灰会静默失效）
                    _sharedGrayOnMaterial.SetFloat(GrayScaleAmount, GrayOn);
                }

                return _sharedGrayOnMaterial;
            }

            if (_sharedGrayOffMaterial == null)
            {
                _sharedGrayOffMaterial = new Material(_defaultGrayShader);
                _sharedGrayOffMaterial.SetFloat(GrayScaleAmount, GrayOff);
            }

            return _sharedGrayOffMaterial;
        }

        //  计算一个屏幕像素对应的本地单位数，供 shader 做恒定宽度的抗锯齿
        //  CanvasScaler.scaleFactor 不体现在 lossyScale 中，需显式相乘 / CanvasScaler.scaleFactor is not reflected in lossyScale; multiply explicitly
        private float CalculatePixelWidth()
        {
            //  非等比缩放时取较小轴：抗锯齿带按最粗的那个屏幕像素宽度换算，任何方向都不会过细
            Vector3 lossy = rectTransform.lossyScale;
            float scale = Mathf.Max(Mathf.Min(Mathf.Abs(lossy.x), Mathf.Abs(lossy.y)), MinScale);
            //  网格重建是高频路径，这里同样只读 Graphic.canvas 的缓存字段，不再逐次查父级
            Canvas hostCanvas = canvas;
            float scaleFactor = hostCanvas != null ? Mathf.Max(Mathf.Abs(hostCanvas.scaleFactor), MinScale) : 1f;
            return 1f / (scale * scaleFactor);
        }

        //  取消正在进行的 HTTP 下载，并释放令牌源 / Cancel any in-flight HTTP download and dispose the token source
        private void CancelLoading()
        {
            //  先摘除引用再操作，避免令牌回调重入时二次释放
            CancellationTokenSource cts = _loadCts;
            _loadCts = null;
            if (cts == null)
                return;

            cts.Cancel();
            cts.Dispose();
        }

        //  释放当前资源句柄（幂等，Dispose 内部已保证） / Release the current asset handle (idempotent, guaranteed by Dispose)
        private void ReleaseAssetHandle()
        {
            _assetHandle?.Dispose();
            _assetHandle = null;
        }

        //  清理当前 sprite：HTTP 纹理与图集克隆都归本组件所有需显式销毁，普通资源路径只释放句柄 / Clear the current sprite: HTTP textures and atlas clones are owned by this component and must be destroyed; plain asset paths only release the handle
        private void ClearCurrentSprite(bool wasHttp)
        {
            if (wasHttp)
            {
                DestroyHttpSprite();
            }
            else if (_isAtlasSprite)
            {
                //  SpriteAtlas.GetSprite 每次返回新克隆，换图/卸载不销毁会持续累积 Sprite 对象
                DestroyAtlasSprite();
            }
            else
            {
                sprite = null;
                ReleaseAssetHandle();
            }

            _isHttpSprite = false;
            _isAtlasSprite = false;
        }

        //  销毁图集 GetSprite 产生的克隆 Sprite（纹理仍归图集持有，只销毁克隆本身） / Destroy the clone Sprite produced by atlas GetSprite (the texture is still owned by the atlas; destroy only the clone)
        private void DestroyAtlasSprite()
        {
            _isAtlasSprite = false;
            if (sprite != null)
                Destroy(sprite);
            sprite = null;
            ReleaseAssetHandle();
        }

        //  卸载当前图片，无论 address 是否为空都要释放可能存在的句柄 / Unload the current image; release any handle even when address is empty
        private void UnloadInternal()
        {
            ClearCurrentSprite(_isHttpSprite);
            address = null;
        }

        //  销毁 HTTP 下载生成的 Sprite + Texture / Destroy the Sprite + Texture created from an HTTP download
        private void DestroyHttpSprite()
        {
            _isHttpSprite = false;
            if (sprite == null)
                return;

            if (sprite.texture != null)
                Destroy(sprite.texture);
            Destroy(sprite);
            sprite = null;
        }

        //  默认实现：使用 UnityWebRequest 下载纹理 / Default implementation: download a texture with UnityWebRequest
        private static async UniTask<Texture2D> DefaultLoadTextureAsync(string url, CancellationToken token)
        {
            using var request = UnityEngine.Networking.UnityWebRequestTexture.GetTexture(url);
            await request.SendWebRequest().ToUniTask(cancellationToken: token);

            return request.result != UnityEngine.Networking.UnityWebRequest.Result.Success
                ? throw new Exception($"Texture load failed: {request.error} (URL: {url})")
                : UnityEngine.Networking.DownloadHandlerTexture.GetContent(request);
        }

        //  加载图集精灵：地址由两个参数分别记录，精灵名中的分隔符不会造成误解析 / Load an atlas sprite: address is stored as two separate parameters so separators in the sprite name cannot be misparsed
        private async UniTask<Sprite> SetAtlasSpriteInternal(string atlasName, string spriteName)
        {
            string key = $"{AtlasKeyPrefix}{atlasName}/{spriteName}";
            //  只有当前确实来自同一图集图时才去重，避免资源路径恰好等于 key 时误命中
            if (_isAtlasSprite && address == key && sprite != null)
                return sprite;

            CancelLoading();
            string oldAddress = address;
            bool oldWasHttp = _isHttpSprite;
            address = key;
            if (!string.IsNullOrEmpty(oldAddress) && oldAddress != key)
                ClearCurrentSprite(oldWasHttp);

            if (!EFC.IsRunning)
            {
                D.Error("[ UiManager ] [ ImagePro ] 框架未运行，无法加载图集。请先调用 EFC.Initialize()。");
                return null;
            }

            AssetHandle<SpriteAtlas> atlasHandle = await AssetsManager.Instance.LoadAsync<SpriteAtlas>(atlasName);
            if (atlasHandle is not { IsValid: true })
            {
                atlasHandle?.Dispose();
                D.Warning($"[ UiManager ] [ ImagePro ] Atlas '{atlasName}' not found.");
                return null;
            }

            if (atlasHandle.Asset == null)
            {
                atlasHandle.Dispose();
                D.Warning($"[ UiManager ] [ ImagePro ] Atlas '{atlasName}' asset is null.");
                return null;
            }

            Sprite target = atlasHandle.Asset.GetSprite(spriteName);
            if (target == null)
            {
                atlasHandle.Dispose();
                D.Warning($"[ UiManager ] [ ImagePro ] {spriteName} not found in atlas '{atlasName}'.");
                return null;
            }

            if (this == null || address != key)
            {
                //  已被新请求覆盖/组件已销毁：本次 GetSprite 产生的克隆无人认领，就地销毁防泄漏
                Destroy(target);
                atlasHandle.Dispose();
                return null;
            }

            ReleaseAssetHandle();
            _assetHandle = atlasHandle;
            sprite = target;
            _isHttpSprite = false;
            _isAtlasSprite = true;
            return target;
        }

        #endregion

        /// <summary>
        /// 启动画布着色器通道，uv1/uv2/uv3 必须让 Canvas 保留到顶点缓冲，否则合批时会被丢弃导致圆角失效。
        /// <para>Activate the canvas shading shader channel. For uv1/uv2/uv3, Canvas must retain them in the vertex buffer;
        /// otherwise, during batch processing, they will be discarded, resulting in the failure of rounded corners.</para>
        /// </summary>
        /// <remarks>
        /// 编辑期被 <see cref="OnCanvasHierarchyChanged"/> 触发时会直接写父级 Canvas、不走 Undo；Inspector 路径由 ImageProEdit 记录 Undo。
        /// <para>When triggered in edit mode by OnCanvasHierarchyChanged this writes the parent Canvas directly without Undo;
        /// the Inspector path goes through ImageProEdit, which records Undo.</para>
        /// </remarks>
        public void EnableCanvasShaderChannels()
        {
            Canvas myCanvas = canvas;
            if (myCanvas == null) return;
            if ((myCanvas.additionalShaderChannels & RequiredShaderChannels) == RequiredShaderChannels) return;

            myCanvas.additionalShaderChannels |= RequiredShaderChannels;
        }

        /// <summary>
        /// 运行时切换材质类型；切回 Default 会清掉共享材质引用，交回 Graphic 使用默认 UI 材质。
        /// <para>Switches the material type at runtime; switching back to Default clears the shared material reference.</para>
        /// </summary>
        /// <param name="materialType">目标材质类型 <para>Target material type</para></param>
        public void SetMaterialType(ImageProMaterialType materialType)
        {
            if (imageProMaterialType == materialType) return;

            imageProMaterialType = materialType;
            ApplyMaterialType();
            //  圆角参数写在顶点通道里，类型变化后必须重建网格
            SetVerticesDirty();
        }

        /// <summary>
        /// 设置灰度。需先将材质类型设为 Gray 才生效。
        /// <para>Sets grayscale. Set the material type to Gray first to take effect.</para>
        /// </summary>
        /// <param name="isGray">是否置灰 <para>Whether to apply grayscale</para></param>
        public void SetGray(bool isGray)
        {
            //  编辑期调用会把运行时材质实例写进序列化字段，保存预制体/场景后引用丢失，圆角/灰度在再次打开时失效
            if (!Application.isPlaying)
            {
                D.Warning("[ UiManager ] [ ImagePro ] 编辑期不支持 SetGray，请在运行时调用。");
                return;
            }

            //  默认类型用的是不含灰度属性的共享 UI 材质，切换无效，与旧语义一致。
            if (imageProMaterialType != ImageProMaterialType.Gray) return;
            if (_isGray == isGray) return;

            if (GetShader(DefaultGrayShaderName, ref _defaultGrayShader) == null) return;
            _isGray = isGray;
            //  只切共享材质引用，不写材质属性，避免污染其他灰度图。
            material = GetSharedGrayMaterial(isGray);
        }

        /// <summary>
        /// 替换默认纹理下载器
        /// <para>Replaces the default texture downloader</para>
        /// </summary>
        /// <param name="downloader">自定义下载器，传 null 恢复默认 <para>Custom downloader, null restores the default</para></param>
        public static void SetTextureDownloader(Func<string, CancellationToken, UniTask<Texture2D>> downloader)
        {
            DefaultTextureDownloader = downloader ?? DefaultLoadTextureAsync;
        }

        /// <summary>
        /// 通过链接地址设置精灵图 - 支持 HTTP 地址和资源路径
        /// <para>Sets sprite by URL - accepts HTTP addresses and resource paths</para>
        /// </summary>
        /// <param name="url">图片地址 / 资源路径 <para>Image URL or resource path</para></param>
        public async UniTask<Sprite> SetSpriteByUrl(string url)
        {
            //  资源路径恰好等于图集 key 时不能命中图集 sprite
            if (!_isAtlasSprite && address == url && sprite != null)
                return sprite;

            CancelLoading();
            string oldAddress = address;
            bool oldWasHttp = _isHttpSprite;
            address = url;

            //  空地址：清理旧图后立即返回（UnloadInternal 不再因 address 为空而跳过释放）
            if (string.IsNullOrEmpty(url))
            {
                ClearCurrentSprite(oldWasHttp);
                return null;
            }

            if (!string.IsNullOrEmpty(oldAddress) && oldAddress != url)
                ClearCurrentSprite(oldWasHttp);

            if (url.StartsWith(HttpPrefix, StringComparison.Ordinal))
            {
                var cts = new CancellationTokenSource();
                _loadCts = cts;
                Texture2D tex = null;
                try
                {
                    tex = await DefaultTextureDownloader(url, cts.Token);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception e)
                {
                    D.Error($"[ UiManager ] [ ImagePro ] Load texture failed: {e.Message}");
                }
                finally
                {
                    //  仅释放本次令牌，避免误伤后续请求
                    if (ReferenceEquals(_loadCts, cts))
                        _loadCts = null;
                    cts.Dispose();
                }

                //  被取消、加载失败、组件已销毁或被新请求覆盖时都不要创建 sprite，避免纹理泄漏
                if (cts.IsCancellationRequested || tex == null || this == null || address != url)
                {
                    if (tex != null)
                        Destroy(tex);
                    return null;
                }

                sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(HalfRatio, HalfRatio));
                sprite.name = $"HTTP_{url.GetHashCode():X8}";
                _isHttpSprite = true;
                _isAtlasSprite = false;
                return sprite;
            }

            if (!EFC.IsRunning)
            {
                D.Error("[ UiManager ] [ ImagePro ] 框架未运行，无法加载精灵。请先调用 EFC.Initialize()。");
                return null;
            }

            AssetHandle<Sprite> spriteHandle = await AssetsManager.Instance.LoadAsync<Sprite>(url);
            if (spriteHandle is not { IsValid: true })
            {
                spriteHandle?.Dispose();
                D.Warning($"[ UiManager ] [ ImagePro ] Not found {url} sprite.");
                return null;
            }

            Sprite newSprite = spriteHandle.Asset;
            if (newSprite == null)
            {
                spriteHandle.Dispose();
                return null;
            }

            //  组件已销毁或地址已被后续请求覆盖时丢弃本次结果
            if (this == null || address != url)
            {
                spriteHandle.Dispose();
                return null;
            }

            ReleaseAssetHandle();
            _assetHandle = spriteHandle;
            sprite = newSprite;
            _isHttpSprite = false;
            _isAtlasSprite = false;
            return newSprite;
        }

        /// <summary>
        /// 通过图集类型和精灵名设置精灵图
        /// <para>Sets sprite via atlas name and sprite name</para>
        /// </summary>
        /// <param name="uiAtlasName">图集名 <para>Atlas name</para></param>
        /// <param name="spriteName">精灵名称 <para>Sprite name</para></param>
        public async UniTask<Sprite> SetSpriteByAtlas(string uiAtlasName, string spriteName)
        {
            if (string.IsNullOrEmpty(uiAtlasName) || string.IsNullOrEmpty(spriteName))
            {
                D.Warning("[ UiManager ] [ ImagePro ] Atlas name or sprite name is empty.");
                return null;
            }

            //  走独立的图集加载，避免把两个参数拼成字符串后再按分隔符反解
            return await SetAtlasSpriteInternal(uiAtlasName, spriteName);
        }
    }
}