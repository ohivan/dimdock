using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DimDock.Services;

namespace DimDock.Interop;

/// <summary>
/// True Windows 11 Shell Base Acrylic backdrop + Direct2D composition drawing surface using
/// Windows.UI.Composition (CreateHostBackdropBrush + GaussianBlur 30px + D2D1_BLEND_MODE_COLOR
/// luminosity pass + D2D1_BLEND_MODE_LUMINOSITY tint pass + ICompositionDrawingSurface UI layer).
/// 100% NativeAOT-compatible via raw COM/WinRT vtable interop with zero external dependencies.
/// </summary>
internal sealed unsafe class CompositionAcrylicBackdrop : IDisposable
{
    private static readonly Guid IID_IUnknown = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid IID_IInspectable = new("af86e2e0-b12d-4c6a-9c5a-d7aa65101e90");
    private static readonly Guid IID_IClosable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
    private static readonly Guid IID_IPropertyValue = new("4bd682dd-7554-40e9-9a9b-82654ede7e62");
    private static readonly Guid IID_IPropertyValueStatics = new("629bdbc8-d932-4ff4-96b9-8d96c5c1e858");
    private static readonly Guid IID_IGraphicsEffect = new("cb51c0ce-8fe6-4636-b202-861faa07d8f3");
    private static readonly Guid IID_IGraphicsEffectSource = new("2d8f9ddc-4339-4eb9-9216-f9deb75658a2");
    private static readonly Guid IID_IGraphicsEffectD2D1Interop = new("2fc57384-a068-44d7-a331-30982fcf7177");
    private static readonly Guid IID_ICompositor = new("b403ca50-7f8c-4e83-985f-cc45060036d8");
    private static readonly Guid IID_ICompositor3 = new("c9dd8ef0-6eb1-4e3c-a658-675d9c64d4ab");
    private static readonly Guid IID_ICompositorInterop = new("25297d5c-3ad4-4c9c-b5cf-e36a38512330");
    private static readonly Guid IID_ICompositorDesktopInterop = new("29e691fa-4567-4dca-b319-d0f207eb6807");
    private static readonly Guid IID_ICompositionTarget = new("a1bea8ba-d726-4663-8129-6b5e7927ffa6");
    private static readonly Guid IID_ICompositionBrush = new("ab0d7608-30c0-40e9-b568-b60a6bd1fb46");
    private static readonly Guid IID_ICompositionSurface = new("1527540d-42c7-47a6-a408-668f79a90dfb");
    private static readonly Guid IID_ICompositionDrawingSurfaceInterop = new("fd04e6e3-fe0c-4c3c-ab19-a07601a576ee");
    private static readonly Guid IID_ICompositionEffectSourceParameterFactory = new("b3d9f276-aba3-4724-acf3-d0397464db1c");
    private static readonly Guid IID_IVisual = new("117e202d-a859-4c89-873b-c2aa566788e3");
    private static readonly Guid IID_IVisual2 = new("3052b611-56c3-4c3e-8bf3-f6e1ad473f06");
    private static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IID_ID2D1DeviceContext = new("e8f7fe7a-191c-466d-ad95-975678bda998");

    // Direct2D built-in effect CLSIDs (d2d1effects.h)
    private static readonly Guid CLSID_D2D1GaussianBlur = new("1feb6d69-2fe6-4ac9-8c58-1d7f93e7a6a5");
    private static readonly Guid CLSID_D2D1Flood = new("61c23c20-ae69-4d8e-94cf-50078df638f2");
    private static readonly Guid CLSID_D2D1Blend = new("81c5b77b-13f8-4cdd-ad20-c890547ac65d");

    private const uint D2D1_GAUSSIANBLUR_OPTIMIZATION_BALANCED = 1;
    private const uint D2D1_BORDER_MODE_HARD = 1;
    private const uint D2D1_BLEND_MODE_COLOR = 22;
    private const uint D2D1_BLEND_MODE_LUMINOSITY = 23;

    private const uint D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D_DRIVER_TYPE_WARP = 5;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;

    private const int DirectXPixelFormat_B8G8R8A8UIntNormalized = 87;
    private const int DirectXAlphaMode_Premultiplied = 1;
    private const int CompositionStretch_Fill = 1;

    private const int S_OK = 0;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_NOTIMPL = unchecked((int)0x80004001);
    private const int E_BOUNDS = unchecked((int)0x8000000B);

    // Per-UI-thread shared WinRT DispatcherQueueController, Compositor, and D2D/D3D GraphicsDevice
    [ThreadStatic] private static IntPtr s_dispatcherQueueController;
    [ThreadStatic] private static IntPtr s_compositor;
    [ThreadStatic] private static IntPtr s_compositor3;
    [ThreadStatic] private static IntPtr s_compositorInterop;
    [ThreadStatic] private static IntPtr s_compositorDesktopInterop;
    [ThreadStatic] private static IntPtr s_propertyValueStatics;
    [ThreadStatic] private static IntPtr s_sourceParamFactory;
    [ThreadStatic] private static IntPtr s_d3dDevice;
    [ThreadStatic] private static IntPtr s_d2dDevice;
    [ThreadStatic] private static IntPtr s_graphicsDevice;
    [ThreadStatic] private static bool s_threadInitFailed;

    private IntPtr _target;          // IDesktopWindowTarget
    private IntPtr _rootContainer;   // IContainerVisual
    private IntPtr _backdropVisual;  // ISpriteVisual (bottom: Windows 11 Base Acrylic)
    private IntPtr _contentVisual;   // ISpriteVisual (top: Direct2D UI surface)
    private IntPtr _hostBackdrop;    // ICompositionBackdropBrush
    private IntPtr _acrylicBrush;    // ICompositionBrush
    private IntPtr _drawingSurface;  // ICompositionDrawingSurface
    private IntPtr _surfaceInterop;  // ICompositionDrawingSurfaceInterop
    private IntPtr _surfaceBrush;    // ICompositionSurfaceBrush
    private uint _surfaceWidth;
    private uint _surfaceHeight;
    private bool _hasState;
    private bool _lastIsDark;
    private bool _lastTransparency;
    private bool _disposed;

    public bool IsActive => _target != IntPtr.Zero && _surfaceInterop != IntPtr.Zero && !_disposed;

    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && EnsureThreadCompositor();

    private CompositionAcrylicBackdrop(
        IntPtr target,
        IntPtr rootContainer,
        IntPtr backdropVisual,
        IntPtr contentVisual,
        IntPtr hostBackdrop,
        IntPtr drawingSurface,
        IntPtr surfaceInterop,
        IntPtr surfaceBrush,
        uint width,
        uint height)
    {
        _target = target;
        _rootContainer = rootContainer;
        _backdropVisual = backdropVisual;
        _contentVisual = contentVisual;
        _hostBackdrop = hostBackdrop;
        _drawingSurface = drawingSurface;
        _surfaceInterop = surfaceInterop;
        _surfaceBrush = surfaceBrush;
        _surfaceWidth = width;
        _surfaceHeight = height;
    }

    public static CompositionAcrylicBackdrop? TryCreate(IntPtr hwnd, uint initialWidthPx, uint initialHeightPx, bool isDark, bool isTransparencyEnabled)
    {
        if (hwnd == IntPtr.Zero || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return null;

        try
        {
            if (!EnsureThreadCompositor())
            {
                return null;
            }

            // Enable Win32 HostBackdropBrush sampling on this HWND.
            int useHostBackdrop = 1;
            int hrHost = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_USE_HOSTBACKDROPBRUSH,
                ref useHostBackdrop,
                sizeof(int));
            if (hrHost < 0)
            {
                AppLogger.Warn($"DWMWA_USE_HOSTBACKDROPBRUSH failed: 0x{hrHost:X8}");
                return null;
            }

            int noBackdrop = NativeMethods.DWMSBT_NONE;
            NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE,
                ref noBackdrop,
                sizeof(int));

            IntPtr target = IntPtr.Zero;
            IntPtr rootContainer = IntPtr.Zero;
            IntPtr backdropVisual = IntPtr.Zero;
            IntPtr contentVisual = IntPtr.Zero;
            IntPtr hostBackdrop = IntPtr.Zero;
            IntPtr drawingSurface = IntPtr.Zero;
            IntPtr surfaceInterop = IntPtr.Zero;
            IntPtr surfaceBrush = IntPtr.Zero;

            try
            {
                void** desktopVtbl = *(void***)s_compositorDesktopInterop;
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr*, int>)desktopVtbl[3])(
                    s_compositorDesktopInterop, hwnd, 1 /* isTopmost = TRUE */, &target);
                if (hr < 0 || target == IntPtr.Zero)
                {
                    AppLogger.Warn($"CreateDesktopWindowTarget failed: 0x{hr:X8}");
                    return null;
                }

                void** compVtbl = *(void***)s_compositor;

                // Root ContainerVisual tracking 100% of HWND size
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)compVtbl[9])(s_compositor, &rootContainer);
                if (hr < 0 || rootContainer == IntPtr.Zero) return null;
                SetFullRelativeSize(rootContainer);

                // Bottom SpriteVisual: Windows 11 Shell Base Acrylic
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)compVtbl[22])(s_compositor, &backdropVisual);
                if (hr < 0 || backdropVisual == IntPtr.Zero) return null;
                SetFullRelativeSize(backdropVisual);

                // Top SpriteVisual: Direct2D UI drawing surface
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)compVtbl[22])(s_compositor, &contentVisual);
                if (hr < 0 || contentVisual == IntPtr.Zero) return null;
                SetFullRelativeSize(contentVisual);

                uint w = Math.Max(1u, initialWidthPx);
                uint h = Math.Max(1u, initialHeightPx);

                void** gdVtbl = *(void***)s_graphicsDevice;
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, Vector2, int, int, IntPtr*, int>)gdVtbl[6])(
                    s_graphicsDevice,
                    new Vector2(w, h),
                    DirectXPixelFormat_B8G8R8A8UIntNormalized,
                    DirectXAlphaMode_Premultiplied,
                    &drawingSurface);
                if (hr < 0 || drawingSurface == IntPtr.Zero)
                {
                    AppLogger.Warn($"CreateDrawingSurface failed: 0x{hr:X8}");
                    return null;
                }

                surfaceInterop = QueryInterface(drawingSurface, IID_ICompositionDrawingSurfaceInterop);
                if (surfaceInterop == IntPtr.Zero) return null;

                IntPtr surfaceBase = QueryInterface(drawingSurface, IID_ICompositionSurface);
                if (surfaceBase == IntPtr.Zero) return null;
                try
                {
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)compVtbl[24])(
                        s_compositor, surfaceBase, &surfaceBrush);
                }
                finally
                {
                    Release(surfaceBase);
                }
                if (hr < 0 || surfaceBrush == IntPtr.Zero) return null;

                // Stretch = Fill so the surface always maps cleanly to visual bounds
                void** sbVtbl = *(void***)surfaceBrush;
                ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)sbVtbl[11])(surfaceBrush, CompositionStretch_Fill);

                IntPtr sbAsBrush = QueryInterface(surfaceBrush, IID_ICompositionBrush);
                try
                {
                    if (sbAsBrush == IntPtr.Zero) return null;
                    void** contentVtbl = *(void***)contentVisual;
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)contentVtbl[7])(contentVisual, sbAsBrush);
                    if (hr < 0) return null;
                }
                finally
                {
                    Release(sbAsBrush);
                }

                // Assemble tree: root -> [backdropVisual (bottom), contentVisual (top)]
                IntPtr children = IntPtr.Zero;
                void** contVtbl = *(void***)rootContainer;
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)contVtbl[6])(rootContainer, &children);
                if (hr < 0 || children == IntPtr.Zero) return null;
                try
                {
                    IntPtr bgVis = QueryInterface(backdropVisual, IID_IVisual);
                    IntPtr fgVis = QueryInterface(contentVisual, IID_IVisual);
                    try
                    {
                        if (bgVis == IntPtr.Zero || fgVis == IntPtr.Zero) return null;
                        void** colVtbl = *(void***)children;
                        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)colVtbl[9])(children, bgVis); // InsertAtTop
                        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)colVtbl[9])(children, fgVis); // InsertAtTop
                    }
                    finally
                    {
                        Release(fgVis);
                        Release(bgVis);
                    }
                }
                finally
                {
                    Release(children);
                }

                // Attach rootContainer to DesktopWindowTarget
                IntPtr compTarget = QueryInterface(target, IID_ICompositionTarget);
                IntPtr rootVis = QueryInterface(rootContainer, IID_IVisual);
                try
                {
                    if (compTarget == IntPtr.Zero || rootVis == IntPtr.Zero) return null;
                    void** targetVtbl = *(void***)compTarget;
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)targetVtbl[7])(compTarget, rootVis);
                    if (hr < 0) return null;
                }
                finally
                {
                    Release(rootVis);
                    Release(compTarget);
                }

                // Create HostBackdropBrush
                void** comp3Vtbl = *(void***)s_compositor3;
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)comp3Vtbl[6])(s_compositor3, &hostBackdrop);
                if (hr < 0 || hostBackdrop == IntPtr.Zero)
                {
                    AppLogger.Warn($"CreateHostBackdropBrush failed: 0x{hr:X8}");
                    return null;
                }

                var instance = new CompositionAcrylicBackdrop(
                    target, rootContainer, backdropVisual, contentVisual,
                    hostBackdrop, drawingSurface, surfaceInterop, surfaceBrush, w, h);

                // Transfer ownership to instance so finally block doesn't release
                target = rootContainer = backdropVisual = contentVisual =
                    hostBackdrop = drawingSurface = surfaceInterop = surfaceBrush = IntPtr.Zero;

                if (!instance.Update(isDark, isTransparencyEnabled))
                {
                    instance.Dispose();
                    return null;
                }

                return instance;
            }
            finally
            {
                Release(surfaceBrush);
                Release(surfaceInterop);
                Release(drawingSurface);
                Release(hostBackdrop);
                Release(contentVisual);
                Release(backdropVisual);
                Release(rootContainer);
                CloseAndRelease(ref target);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("CompositionAcrylicBackdrop initialization failed; falling back to DWM backdrop", ex);
            return null;
        }
    }

    public bool Update(bool isDark, bool isTransparencyEnabled)
    {
        if (_disposed || _backdropVisual == IntPtr.Zero || s_compositor == IntPtr.Zero) return false;
        if (_hasState && _lastIsDark == isDark && _lastTransparency == isTransparencyEnabled) return true;

        IntPtr newBrush = isTransparencyEnabled
            ? CreateBaseAcrylicBrush(isDark)
            : CreateSolidFallbackBrush(isDark);

        if (newBrush == IntPtr.Zero) return false;

        void** spriteVtbl = *(void***)_backdropVisual;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)spriteVtbl[7])(_backdropVisual, newBrush);
        if (hr < 0)
        {
            Release(newBrush);
            return false;
        }

        Release(ref _acrylicBrush);
        _acrylicBrush = newBrush;
        _lastIsDark = isDark;
        _lastTransparency = isTransparencyEnabled;
        _hasState = true;
        return true;
    }

    public bool BeginDraw(uint pixelWidth, uint pixelHeight, float dpi, out IntPtr deviceContext)
    {
        deviceContext = IntPtr.Zero;
        if (_disposed || _surfaceInterop == IntPtr.Zero) return false;

        uint w = Math.Max(1u, pixelWidth);
        uint h = Math.Max(1u, pixelHeight);
        void** vtbl = *(void***)_surfaceInterop;

        if (w != _surfaceWidth || h != _surfaceHeight)
        {
            int hrResize = ((delegate* unmanaged[Stdcall]<IntPtr, NativeSize, int>)vtbl[5])(
                _surfaceInterop, new NativeSize((int)w, (int)h));
            if (hrResize < 0) return false;
            _surfaceWidth = w;
            _surfaceHeight = h;
        }

        var iidDc = IID_ID2D1DeviceContext;
        IntPtr dc = IntPtr.Zero;
        POINT offset = default;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, POINT*, int>)vtbl[3])(
            _surfaceInterop, IntPtr.Zero, &iidDc, &dc, &offset);
        if (hr < 0 || dc == IntPtr.Zero) return false;

        float scale = dpi / 96f;
        Direct2D.SetDpi(dc, dpi, dpi);
        Direct2D.SetTextAntialiasMode(dc, Direct2D.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        Direct2D.SetTransform(dc, new D2D1_MATRIX_3X2_F
        {
            M11 = 1f,
            M22 = 1f,
            M31 = offset.X / scale,
            M32 = offset.Y / scale
        });

        deviceContext = dc;
        return true;
    }

    public void EndDraw(ref IntPtr deviceContext)
    {
        if (deviceContext != IntPtr.Zero)
        {
            Direct2D.SetTransform(deviceContext, D2D1_MATRIX_3X2_F.Identity);
            Direct2D.Release(ref deviceContext);
        }

        if (_surfaceInterop != IntPtr.Zero)
        {
            void** vtbl = *(void***)_surfaceInterop;
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[4])(_surfaceInterop);
        }
    }

    /// <summary>
    /// Creates the exact Windows 11 Shell Base Acrylic effect brush:
    /// HostBackdrop -> GaussianBlur(30px, Hard) -> Blend(COLOR, luminosity) -> Blend(LUMINOSITY, tint).
    /// Dark:  Tint #202020, LuminosityOpacity 0.96, TintOpacity 0.50 (matches Start/Calendar/Quick Settings)
    /// Light: Tint #F3F3F3, LuminosityOpacity 0.90, TintOpacity 0.50
    /// </summary>
    private IntPtr CreateBaseAcrylicBrush(bool isDark)
    {
        float tintR, tintG, tintB, lumOpacity, tintOpacity;
        if (isDark)
        {
            tintR = 0x24 / 255f;
            tintG = 0x24 / 255f;
            tintB = 0x24 / 255f;
            lumOpacity = 0.96f;
            tintOpacity = 0.50f;
        }
        else
        {
            tintR = 0xFC / 255f;
            tintG = 0xFC / 255f;
            tintB = 0xFC / 255f;
            lumOpacity = 0.90f;
            tintOpacity = 0.50f;
        }

        IntPtr backdropParam = CreateEffectSourceParameter("Backdrop");
        if (backdropParam == IntPtr.Zero) return IntPtr.Zero;

        IntPtr blurNode = IntPtr.Zero;
        IntPtr lumFlood = IntPtr.Zero;
        IntPtr lumBlend = IntPtr.Zero;
        IntPtr tintFlood = IntPtr.Zero;
        IntPtr tintBlend = IntPtr.Zero;
        IntPtr factory = IntPtr.Zero;
        IntPtr effectBrush = IntPtr.Zero;
        IntPtr hostAsBrush = IntPtr.Zero;

        try
        {
            IntPtr pSigma = CreateSingleProperty(30.0f);
            IntPtr pOpt = CreateUInt32Property(D2D1_GAUSSIANBLUR_OPTIMIZATION_BALANCED);
            IntPtr pBorder = CreateUInt32Property(D2D1_BORDER_MODE_HARD);
            if (pSigma == IntPtr.Zero || pOpt == IntPtr.Zero || pBorder == IntPtr.Zero)
            {
                Release(pSigma); Release(pOpt); Release(pBorder);
                return IntPtr.Zero;
            }
            blurNode = EffectNode.Create(CLSID_D2D1GaussianBlur, [pSigma, pOpt, pBorder], [backdropParam]);
            backdropParam = IntPtr.Zero;

            // Luminosity pass: D2D1_BLEND_MODE_COLOR preserves backdrop hue/saturation, replaces luminosity
            IntPtr pLumColor = CreateColorProperty(tintR, tintG, tintB, lumOpacity);
            if (pLumColor == IntPtr.Zero) return IntPtr.Zero;
            lumFlood = EffectNode.Create(CLSID_D2D1Flood, [pLumColor], []);

            IntPtr pLumMode = CreateUInt32Property(D2D1_BLEND_MODE_COLOR);
            if (pLumMode == IntPtr.Zero) return IntPtr.Zero;
            lumBlend = EffectNode.Create(CLSID_D2D1Blend, [pLumMode], [blurNode, lumFlood]);
            blurNode = IntPtr.Zero;
            lumFlood = IntPtr.Zero;

            // Tint pass: D2D1_BLEND_MODE_LUMINOSITY preserves luminosity, blends tint color/desaturation
            IntPtr pTintColor = CreateColorProperty(tintR, tintG, tintB, tintOpacity);
            if (pTintColor == IntPtr.Zero) return IntPtr.Zero;
            tintFlood = EffectNode.Create(CLSID_D2D1Flood, [pTintColor], []);

            IntPtr pTintMode = CreateUInt32Property(D2D1_BLEND_MODE_LUMINOSITY);
            if (pTintMode == IntPtr.Zero) return IntPtr.Zero;
            tintBlend = EffectNode.Create(CLSID_D2D1Blend, [pTintMode], [lumBlend, tintFlood]);
            lumBlend = IntPtr.Zero;
            tintFlood = IntPtr.Zero;

            void** compVtbl = *(void***)s_compositor;
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)compVtbl[11])(
                s_compositor, tintBlend, &factory);
            if (hr < 0 || factory == IntPtr.Zero)
            {
                AppLogger.Warn($"Compositor.CreateEffectFactory failed: 0x{hr:X8}");
                return IntPtr.Zero;
            }

            void** factVtbl = *(void***)factory;
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)factVtbl[6])(factory, &effectBrush);
            if (hr < 0 || effectBrush == IntPtr.Zero)
            {
                int extErr = 0;
                ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)factVtbl[7])(factory, &extErr);
                AppLogger.Warn($"EffectFactory.CreateBrush failed: 0x{hr:X8} (extended: 0x{extErr:X8})");
                return IntPtr.Zero;
            }

            hostAsBrush = QueryInterface(_hostBackdrop, IID_ICompositionBrush);
            if (hostAsBrush == IntPtr.Zero) return IntPtr.Zero;

            IntPtr hBackdrop = CreateHString("Backdrop");
            try
            {
                void** brushVtbl = *(void***)effectBrush;
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)brushVtbl[7])(
                    effectBrush, hBackdrop, hostAsBrush);
                if (hr < 0)
                {
                    AppLogger.Warn($"EffectBrush.SetSourceParameter failed: 0x{hr:X8}");
                    return IntPtr.Zero;
                }
            }
            finally
            {
                DeleteHString(hBackdrop);
            }

            return QueryInterface(effectBrush, IID_ICompositionBrush);
        }
        finally
        {
            Release(hostAsBrush);
            Release(effectBrush);
            Release(factory);
            Release(tintBlend);
            Release(tintFlood);
            Release(lumBlend);
            Release(lumFlood);
            Release(blurNode);
            Release(backdropParam);
        }
    }

    private static IntPtr CreateSolidFallbackBrush(bool isDark)
    {
        var color = isDark
            ? new WinRtColor { A = 0xFF, R = 0x20, G = 0x20, B = 0x20 }
            : new WinRtColor { A = 0xFF, R = 0xEE, G = 0xEE, B = 0xEE };

        IntPtr colorBrush = IntPtr.Zero;
        void** compVtbl = *(void***)s_compositor;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, WinRtColor, IntPtr*, int>)compVtbl[8])(
            s_compositor, color, &colorBrush);
        if (hr < 0 || colorBrush == IntPtr.Zero) return IntPtr.Zero;

        try
        {
            return QueryInterface(colorBrush, IID_ICompositionBrush);
        }
        finally
        {
            Release(colorBrush);
        }
    }

    private static void SetFullRelativeSize(IntPtr visualObj)
    {
        IntPtr visual2 = QueryInterface(visualObj, IID_IVisual2);
        if (visual2 == IntPtr.Zero) return;
        try
        {
            void** v2Vtbl = *(void***)visual2;
            ((delegate* unmanaged[Stdcall]<IntPtr, Vector2, int>)v2Vtbl[11])(visual2, new Vector2(1.0f, 1.0f));
        }
        finally
        {
            Release(visual2);
        }
    }

    private static bool EnsureThreadCompositor()
    {
        if (s_compositor != IntPtr.Zero && s_graphicsDevice != IntPtr.Zero) return true;
        if (s_threadInitFailed) return false;

        _ = RoInitialize(0 /* RO_INIT_SINGLETHREADED */);

        if (s_dispatcherQueueController == IntPtr.Zero)
        {
            var opts = new DispatcherQueueOptions
            {
                dwSize = (uint)sizeof(DispatcherQueueOptions),
                threadType = 2 /* DQTYPE_THREAD_CURRENT */,
                apartmentType = 0 /* DQTAT_COM_NONE */
            };
            _ = CreateDispatcherQueueController(opts, out s_dispatcherQueueController);
        }

        IntPtr hCompositor = CreateHString("Windows.UI.Composition.Compositor");
        IntPtr compInspectable = IntPtr.Zero;
        try
        {
            int hr = RoActivateInstance(hCompositor, out compInspectable);
            if (hr < 0 || compInspectable == IntPtr.Zero)
            {
                AppLogger.Warn($"RoActivateInstance(Compositor) failed: 0x{hr:X8}");
                s_threadInitFailed = true;
                return false;
            }

            s_compositor = QueryInterface(compInspectable, IID_ICompositor);
            s_compositor3 = QueryInterface(compInspectable, IID_ICompositor3);
            s_compositorInterop = QueryInterface(compInspectable, IID_ICompositorInterop);
            s_compositorDesktopInterop = QueryInterface(compInspectable, IID_ICompositorDesktopInterop);
        }
        finally
        {
            Release(compInspectable);
            DeleteHString(hCompositor);
        }

        IntPtr hPropVal = CreateHString("Windows.Foundation.PropertyValue");
        try
        {
            var iid = IID_IPropertyValueStatics;
            RoGetActivationFactory(hPropVal, ref iid, out s_propertyValueStatics);
        }
        finally
        {
            DeleteHString(hPropVal);
        }

        IntPtr hSrcParam = CreateHString("Windows.UI.Composition.CompositionEffectSourceParameter");
        try
        {
            var iid = IID_ICompositionEffectSourceParameterFactory;
            RoGetActivationFactory(hSrcParam, ref iid, out s_sourceParamFactory);
        }
        finally
        {
            DeleteHString(hSrcParam);
        }

        if (s_compositor == IntPtr.Zero ||
            s_compositor3 == IntPtr.Zero ||
            s_compositorInterop == IntPtr.Zero ||
            s_compositorDesktopInterop == IntPtr.Zero ||
            s_propertyValueStatics == IntPtr.Zero ||
            s_sourceParamFactory == IntPtr.Zero)
        {
            s_threadInitFailed = true;
            return false;
        }

        // Create D3D11 + D2D1 device and bind to ICompositionGraphicsDevice
        int hrD3d = D3D11CreateDevice(
            IntPtr.Zero, D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT, IntPtr.Zero, 0, D3D11_SDK_VERSION,
            out s_d3dDevice, IntPtr.Zero, IntPtr.Zero);
        if (hrD3d < 0 || s_d3dDevice == IntPtr.Zero)
        {
            hrD3d = D3D11CreateDevice(
                IntPtr.Zero, D3D_DRIVER_TYPE_WARP, IntPtr.Zero,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT, IntPtr.Zero, 0, D3D11_SDK_VERSION,
                out s_d3dDevice, IntPtr.Zero, IntPtr.Zero);
        }
        if (hrD3d < 0 || s_d3dDevice == IntPtr.Zero)
        {
            AppLogger.Warn($"D3D11CreateDevice failed: 0x{hrD3d:X8}");
            s_threadInitFailed = true;
            return false;
        }

        IntPtr dxgiDevice = QueryInterface(s_d3dDevice, IID_IDXGIDevice);
        if (dxgiDevice == IntPtr.Zero)
        {
            s_threadInitFailed = true;
            return false;
        }

        try
        {
            int hrD2d = D2D1CreateDevice(dxgiDevice, IntPtr.Zero, out s_d2dDevice);
            if (hrD2d < 0 || s_d2dDevice == IntPtr.Zero)
            {
                AppLogger.Warn($"D2D1CreateDevice failed: 0x{hrD2d:X8}");
                s_threadInitFailed = true;
                return false;
            }
        }
        finally
        {
            Release(dxgiDevice);
        }

        IntPtr graphicsDevice = IntPtr.Zero;
        void** ciVtbl = *(void***)s_compositorInterop;
        int hrGd = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)ciVtbl[5])(
            s_compositorInterop, s_d2dDevice, &graphicsDevice);
        s_graphicsDevice = graphicsDevice;
        if (hrGd < 0 || s_graphicsDevice == IntPtr.Zero)
        {
            AppLogger.Warn($"CompositorInterop.CreateGraphicsDevice failed: 0x{hrGd:X8}");
            s_threadInitFailed = true;
            return false;
        }

        return true;
    }

    private static IntPtr CreateEffectSourceParameter(string name)
    {
        IntPtr hName = CreateHString(name);
        IntPtr param = IntPtr.Zero;
        try
        {
            void** vtbl = *(void***)s_sourceParamFactory;
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)vtbl[6])(
                s_sourceParamFactory, hName, &param);
            if (hr < 0 || param == IntPtr.Zero) return IntPtr.Zero;
            return QueryInterface(param, IID_IGraphicsEffectSource);
        }
        finally
        {
            Release(param);
            DeleteHString(hName);
        }
    }

    private static IntPtr CreateSingleProperty(float value)
    {
        IntPtr raw = IntPtr.Zero;
        void** vtbl = *(void***)s_propertyValueStatics;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, float, IntPtr*, int>)vtbl[14])(
            s_propertyValueStatics, value, &raw);
        if (hr < 0 || raw == IntPtr.Zero) return IntPtr.Zero;
        try { return QueryInterface(raw, IID_IPropertyValue); }
        finally { Release(raw); }
    }

    private static IntPtr CreateUInt32Property(uint value)
    {
        IntPtr raw = IntPtr.Zero;
        void** vtbl = *(void***)s_propertyValueStatics;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)vtbl[11])(
            s_propertyValueStatics, value, &raw);
        if (hr < 0 || raw == IntPtr.Zero) return IntPtr.Zero;
        try { return QueryInterface(raw, IID_IPropertyValue); }
        finally { Release(raw); }
    }

    private static IntPtr CreateColorProperty(float r, float g, float b, float a)
    {
        float* vec = stackalloc float[4];
        vec[0] = r * a;
        vec[1] = g * a;
        vec[2] = b * a;
        vec[3] = a;

        IntPtr raw = IntPtr.Zero;
        void** vtbl = *(void***)s_propertyValueStatics;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, float*, IntPtr*, int>)vtbl[33])(
            s_propertyValueStatics, 4u, vec, &raw);
        if (hr < 0 || raw == IntPtr.Zero) return IntPtr.Zero;
        try { return QueryInterface(raw, IID_IPropertyValue); }
        finally { Release(raw); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_backdropVisual != IntPtr.Zero)
        {
            void** vtbl = *(void***)_backdropVisual;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtbl[7])(_backdropVisual, IntPtr.Zero);
        }
        if (_contentVisual != IntPtr.Zero)
        {
            void** vtbl = *(void***)_contentVisual;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)vtbl[7])(_contentVisual, IntPtr.Zero);
        }
        if (_target != IntPtr.Zero)
        {
            IntPtr compTarget = QueryInterface(_target, IID_ICompositionTarget);
            if (compTarget != IntPtr.Zero)
            {
                void** targetVtbl = *(void***)compTarget;
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)targetVtbl[7])(compTarget, IntPtr.Zero);
                Release(compTarget);
            }
        }

        Release(ref _surfaceBrush);
        Release(ref _surfaceInterop);
        Release(ref _drawingSurface);
        Release(ref _acrylicBrush);
        Release(ref _hostBackdrop);
        Release(ref _contentVisual);
        Release(ref _backdropVisual);
        Release(ref _rootContainer);
        CloseAndRelease(ref _target);
    }

    private static IntPtr QueryInterface(IntPtr unk, Guid iid)
    {
        if (unk == IntPtr.Zero) return IntPtr.Zero;
        IntPtr ppv = IntPtr.Zero;
        void** vtbl = *(void***)unk;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)vtbl[0])(unk, &iid, &ppv);
        return hr >= 0 ? ppv : IntPtr.Zero;
    }

    private static void AddRef(IntPtr unk)
    {
        if (unk == IntPtr.Zero) return;
        void** vtbl = *(void***)unk;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[1])(unk);
    }

    private static void Release(IntPtr unk)
    {
        if (unk == IntPtr.Zero) return;
        void** vtbl = *(void***)unk;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2])(unk);
    }

    private static void Release(ref IntPtr unk)
    {
        if (unk != IntPtr.Zero)
        {
            Release(unk);
            unk = IntPtr.Zero;
        }
    }

    private static void CloseAndRelease(ref IntPtr unk)
    {
        if (unk != IntPtr.Zero)
        {
            IntPtr closable = QueryInterface(unk, IID_IClosable);
            if (closable != IntPtr.Zero)
            {
                void** vtbl = *(void***)closable;
                ((delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[6])(closable);
                Release(closable);
            }
            Release(unk);
            unk = IntPtr.Zero;
        }
    }

    private static IntPtr CreateHString(string s)
    {
        fixed (char* p = s)
        {
            int hr = WindowsCreateString(p, (uint)s.Length, out IntPtr hstr);
            return hr >= 0 ? hstr : IntPtr.Zero;
        }
    }

    private static void DeleteHString(IntPtr hstr)
    {
        if (hstr != IntPtr.Zero) WindowsDeleteString(hstr);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        public uint dwSize;
        public int threadType;
        public int apartmentType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Vector2
    {
        public float X;
        public float Y;

        public Vector2(float x, float y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;

        public NativeSize(int width, int height)
        {
            Width = width;
            Height = height;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRtColor
    {
        public byte A, R, G, B;
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(
        DispatcherQueueOptions options,
        out IntPtr dispatcherQueueController);

    [DllImport("combase.dll")]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll")]
    private static extern int RoActivateInstance(IntPtr activatableClassId, out IntPtr instance);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll")]
    private static extern int WindowsCreateString(char* sourceString, uint length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        uint driverType,
        IntPtr software,
        uint flags,
        IntPtr pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out IntPtr ppDevice,
        IntPtr pFeatureLevel,
        IntPtr ppImmediateContext);

    [DllImport("d2d1.dll")]
    private static extern int D2D1CreateDevice(
        IntPtr dxgiDevice,
        IntPtr creationProperties,
        out IntPtr d2dDevice);

    /// <summary>
    /// NativeAOT-safe unmanaged COM object implementing IGraphicsEffect + IGraphicsEffectSource
    /// (primary vtable) and IGraphicsEffectD2D1Interop (secondary vtable at offset sizeof(nint)).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct EffectNode
    {
        public void** PrimaryVtbl;
        public void** InteropVtbl;
        public int RefCount;
        public Guid EffectId;
        public uint PropertyCount;
        public uint SourceCount;
        public IntPtr Prop0, Prop1, Prop2;
        public IntPtr Src0, Src1;

        private static readonly void** s_primaryVtbl = BuildPrimaryVtbl();
        private static readonly void** s_interopVtbl = BuildInteropVtbl();

        public static IntPtr Create(Guid effectId, ReadOnlySpan<IntPtr> properties, ReadOnlySpan<IntPtr> sources)
        {
            EffectNode* node = (EffectNode*)NativeMemory.AllocZeroed((nuint)sizeof(EffectNode));
            node->PrimaryVtbl = s_primaryVtbl;
            node->InteropVtbl = s_interopVtbl;
            node->RefCount = 1;
            node->EffectId = effectId;
            node->PropertyCount = (uint)properties.Length;
            node->SourceCount = (uint)sources.Length;
            if (properties.Length > 0) node->Prop0 = properties[0];
            if (properties.Length > 1) node->Prop1 = properties[1];
            if (properties.Length > 2) node->Prop2 = properties[2];
            if (sources.Length > 0) node->Src0 = sources[0];
            if (sources.Length > 1) node->Src1 = sources[1];
            return (IntPtr)node;
        }

        private static void** BuildPrimaryVtbl()
        {
            void** v = (void**)NativeMemory.Alloc((nuint)(8 * sizeof(void*)));
            v[0] = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&Primary_QueryInterface;
            v[1] = (delegate* unmanaged[Stdcall]<IntPtr, uint>)&Primary_AddRef;
            v[2] = (delegate* unmanaged[Stdcall]<IntPtr, uint>)&Primary_Release;
            v[3] = (delegate* unmanaged[Stdcall]<IntPtr, uint*, Guid**, int>)&Primary_GetIids;
            v[4] = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&Primary_GetRuntimeClassName;
            v[5] = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)&Primary_GetTrustLevel;
            v[6] = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&Primary_GetName;
            v[7] = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)&Primary_PutName;
            return v;
        }

        private static void** BuildInteropVtbl()
        {
            void** v = (void**)NativeMemory.Alloc((nuint)(9 * sizeof(void*)));
            v[0] = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&Interop_QueryInterface;
            v[1] = (delegate* unmanaged[Stdcall]<IntPtr, uint>)&Interop_AddRef;
            v[2] = (delegate* unmanaged[Stdcall]<IntPtr, uint>)&Interop_Release;
            v[3] = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, int>)&Interop_GetEffectId;
            v[4] = (delegate* unmanaged[Stdcall]<IntPtr, char*, uint*, uint*, int>)&Interop_GetNamedPropertyMapping;
            v[5] = (delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)&Interop_GetPropertyCount;
            v[6] = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)&Interop_GetProperty;
            v[7] = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)&Interop_GetSource;
            v[8] = (delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)&Interop_GetSourceCount;
            return v;
        }

        private static int QueryInterfaceCore(EffectNode* self, Guid* riid, IntPtr* ppv)
        {
            if (ppv == null) return unchecked((int)0x80004003);
            Guid id = *riid;
            if (id == IID_IGraphicsEffectD2D1Interop)
            {
                *ppv = (IntPtr)((byte*)self + sizeof(void*));
                Interlocked.Increment(ref self->RefCount);
                return S_OK;
            }
            if (id == IID_IUnknown || id == IID_IInspectable || id == IID_IGraphicsEffect || id == IID_IGraphicsEffectSource)
            {
                *ppv = (IntPtr)self;
                Interlocked.Increment(ref self->RefCount);
                return S_OK;
            }
            *ppv = IntPtr.Zero;
            return E_NOINTERFACE;
        }

        private static uint ReleaseCore(EffectNode* self)
        {
            int count = Interlocked.Decrement(ref self->RefCount);
            if (count == 0)
            {
                Release(self->Prop0);
                Release(self->Prop1);
                Release(self->Prop2);
                Release(self->Src0);
                Release(self->Src1);
                NativeMemory.Free(self);
            }
            return (uint)count;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Primary_QueryInterface(IntPtr pThis, Guid* riid, IntPtr* ppv)
            => QueryInterfaceCore((EffectNode*)pThis, riid, ppv);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint Primary_AddRef(IntPtr pThis)
            => (uint)Interlocked.Increment(ref ((EffectNode*)pThis)->RefCount);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint Primary_Release(IntPtr pThis)
            => ReleaseCore((EffectNode*)pThis);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Primary_GetIids(IntPtr pThis, uint* iidCount, Guid** iids)
        {
            if (iidCount != null) *iidCount = 0;
            if (iids != null) *iids = null;
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Primary_GetRuntimeClassName(IntPtr pThis, IntPtr* className)
        {
            if (className != null) *className = IntPtr.Zero;
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Primary_GetTrustLevel(IntPtr pThis, int* trustLevel)
        {
            if (trustLevel != null) *trustLevel = 0;
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Primary_GetName(IntPtr pThis, IntPtr* name)
        {
            if (name != null) *name = IntPtr.Zero;
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Primary_PutName(IntPtr pThis, IntPtr name) => S_OK;

        private static EffectNode* FromInterop(IntPtr pThis)
            => (EffectNode*)((byte*)pThis - sizeof(void*));

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Interop_QueryInterface(IntPtr pThis, Guid* riid, IntPtr* ppv)
            => QueryInterfaceCore(FromInterop(pThis), riid, ppv);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint Interop_AddRef(IntPtr pThis)
            => (uint)Interlocked.Increment(ref FromInterop(pThis)->RefCount);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint Interop_Release(IntPtr pThis)
            => ReleaseCore(FromInterop(pThis));

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Interop_GetEffectId(IntPtr pThis, Guid* id)
        {
            if (id == null) return unchecked((int)0x80004003);
            *id = FromInterop(pThis)->EffectId;
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Interop_GetNamedPropertyMapping(IntPtr pThis, char* name, uint* index, uint* mapping)
            => E_NOTIMPL;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Interop_GetPropertyCount(IntPtr pThis, uint* count)
        {
            if (count == null) return unchecked((int)0x80004003);
            *count = FromInterop(pThis)->PropertyCount;
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Interop_GetProperty(IntPtr pThis, uint index, IntPtr* value)
        {
            if (value == null) return unchecked((int)0x80004003);
            EffectNode* self = FromInterop(pThis);
            IntPtr prop = index switch
            {
                0 => self->Prop0,
                1 => self->Prop1,
                2 => self->Prop2,
                _ => IntPtr.Zero
            };
            if (index >= self->PropertyCount || prop == IntPtr.Zero)
            {
                *value = IntPtr.Zero;
                return E_BOUNDS;
            }
            AddRef(prop);
            *value = prop;
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Interop_GetSource(IntPtr pThis, uint index, IntPtr* source)
        {
            if (source == null) return unchecked((int)0x80004003);
            EffectNode* self = FromInterop(pThis);
            IntPtr src = index switch
            {
                0 => self->Src0,
                1 => self->Src1,
                _ => IntPtr.Zero
            };
            if (index >= self->SourceCount || src == IntPtr.Zero)
            {
                *source = IntPtr.Zero;
                return E_BOUNDS;
            }
            AddRef(src);
            *source = src;
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Interop_GetSourceCount(IntPtr pThis, uint* count)
        {
            if (count == null) return unchecked((int)0x80004003);
            *count = FromInterop(pThis)->SourceCount;
            return S_OK;
        }
    }
}
