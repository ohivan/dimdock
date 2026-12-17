using System.IO;
using DimDock.Models;
using DimDock.Services;
using Xunit;

namespace DimDock.Tests;

public sealed class AppSettingsAndHelpersTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _originalLogPath;

    public AppSettingsAndHelpersTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "DimDockHelpers_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _originalLogPath = AppLogger.LogPath;
    }

    [Theory]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 5)]
    [InlineData(5, 5)]
    [InlineData(6, 10)]
    [InlineData(50, 10)]
    public void AppSettingsNormalize_QuantizesScrollStep(int input, int expected)
    {
        var settings = new AppSettings { ScrollStep = input, TrayScrollTarget = "  " }.Normalize();

        Assert.Equal(expected, settings.ScrollStep);
        Assert.Equal(AppSettings.AllMonitorsTarget, settings.TrayScrollTarget);
    }

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 5)]
    [InlineData(47, 45)]
    [InlineData(48, 50)]
    [InlineData(98, 100)]
    [InlineData(120, 100)]
    public void TrayIconQuantizeBucket_RoundsToNearest5AndClamps(int percent, int expectedBucket)
    {
        Assert.Equal(expectedBucket, TrayIconService.QuantizeBucket(percent));
    }

    [Theory]
    [InlineData(96u, 16, 16)]
    [InlineData(120u, 20, 20)]
    [InlineData(144u, 24, 24)]
    [InlineData(192u, 32, 32)]
    [InlineData(216u, 36, 36)]
    [InlineData(288u, 48, 48)]
    [InlineData(480u, 80, 80)]
    [InlineData(216u, 0, 36)]
    [InlineData(0u, 0, 16)]
    [InlineData(960u, 200, 128)]
    public void TrayIconComputeTargetIconSize_UsesDpiMetricWithFallbackAndClamp(uint dpi, int metricSize, int expected)
    {
        Assert.Equal(expected, TrayIconService.ComputeTargetIconSize(dpi, metricSize));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(36)]
    [InlineData(48)]
    public void TrayIconRenderSunIconPixels_ProducesStraightAlphaBgra32AtTargetScale(int size)
    {
        byte[] darkPixels = TrayIconService.RenderSunIconPixels(isDarkTaskbar: true, brightnessPercent: 100, size);
        Assert.Equal(size * size * 4, darkPixels.Length);

        int nonZeroAlphaCount = 0;
        int fullOpacityCount = 0;
        for (int i = 0; i < darkPixels.Length; i += 4)
        {
            byte b = darkPixels[i];
            byte g = darkPixels[i + 1];
            byte r = darkPixels[i + 2];
            byte a = darkPixels[i + 3];
            if (a > 0)
            {
                nonZeroAlphaCount++;
                // Straight BGRA32 keeps un-premultiplied white RGB near 255 even on partial-alpha edges.
                Assert.True(r >= 250 && g >= 250 && b >= 250, $"Expected straight white RGB at pixel {i / 4}, got ({r},{g},{b},A={a})");
                if (a == 255) fullOpacityCount++;
            }
        }

        Assert.True(nonZeroAlphaCount > 0);
        Assert.True(fullOpacityCount > 0);
    }

    [Theory]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("shell_secondarytraywnd", true)]
    [InlineData("NotifyIconOverflowWindow", true)]
    [InlineData("TopLevelWindowForOverflowXamlIsland", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("", false)]
    public void TrayScrollHook_IsTaskbarClassName_MatchesExpectedWindowClasses(string className, bool expected)
    {
        Assert.Equal(expected, TrayScrollHookService.IsTaskbarClassName(className.AsSpan()));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    public void SystemThemeService_ComputeFlyoutPalette_UsesTranslucentLayersForDwmBackdropAndOpaqueFallback(
        bool isDark,
        bool useDwmBackdrop,
        bool isTransparencyEnabled)
    {
        var palette = SystemThemeService.ComputeFlyoutPalette(isDark, useDwmBackdrop, isTransparencyEnabled);

        if (useDwmBackdrop)
        {
            Assert.True(palette.BodyTint.A < 0xFF,
                $"Expected translucent body over DWM Acrylic, got alpha {palette.BodyTint.A}");
            Assert.True(palette.FooterTint.A > 0 && palette.FooterTint.A < 0xFF,
                $"Expected translucent footer over DWM Acrylic, got alpha {palette.FooterTint.A}");
            Assert.True(palette.Divider.A > 0 && palette.Divider.A < 0xFF,
                $"Expected translucent divider over DWM Acrylic, got alpha {palette.Divider.A}");
        }
        else
        {
            Assert.Equal(0xFF, palette.BodyTint.A);
            Assert.Equal(0xFF, palette.Divider.A);
            Assert.Equal(0xFF, palette.FooterTint.A);
        }
    }

    [Fact]
    public void SystemThemeService_ComputeFlyoutPalette_DarkAcrylicMatchesNativeShellAcrossBlackAndWhiteBackgrounds()
    {
        var palette = SystemThemeService.ComputeFlyoutPalette(
            isDark: true,
            useDwmBackdrop: true,
            isTransparencyEnabled: true);

        // Measured raw DWMSBT_TRANSIENTWINDOW output in dark mode: ~53 over black, ~145 over white.
        static double CompositeWithNoise(ArgbColor tint, double dwmBackdrop)
        {
            double a = tint.A / 255.0;
            double outA = 0.02 + (a * 0.98);
            double outPremul = 2.55 + (a * tint.R * 0.98);
            return outPremul + ((1.0 - outA) * dwmBackdrop);
        }

        static double CompositeNoNoise(ArgbColor tint, double dwmBackdrop)
        {
            double a = tint.A / 255.0;
            return (a * tint.R) + ((1.0 - a) * dwmBackdrop);
        }

        double bodyBlack = CompositeWithNoise(palette.BodyTint, 53.0);
        double bodyWhite = CompositeWithNoise(palette.BodyTint, 145.0);
        double footerBlack = CompositeWithNoise(palette.FooterTint, 53.0);
        double footerWhite = CompositeWithNoise(palette.FooterTint, 145.0);
        double dividerBlack = CompositeNoNoise(palette.Divider, 53.0);
        double dividerWhite = CompositeNoNoise(palette.Divider, 145.0);

        Assert.InRange(bodyBlack, 39.0, 44.0);
        Assert.InRange(bodyWhite, 48.0, 53.0);
        Assert.InRange(footerBlack, 30.0, 35.0);
        Assert.InRange(footerWhite, 39.0, 44.0);
        Assert.InRange(dividerBlack, 27.0, 32.0);
        Assert.InRange(dividerWhite, 36.0, 41.0);
        Assert.True(bodyWhite - bodyBlack <= 12.0, $"Body shifted too much across backgrounds: {bodyWhite - bodyBlack:F1}");
        Assert.True(footerWhite - footerBlack <= 12.0, $"Footer shifted too much across backgrounds: {footerWhite - footerBlack:F1}");
        Assert.True(dividerBlack < footerBlack && footerBlack < bodyBlack);
        Assert.True(dividerWhite < footerWhite && footerWhite < bodyWhite);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SystemThemeService_ComputeCompositionFlyoutPalette_UsesTranslucentLayerOverBaseAcrylic(bool isDark)
    {
        var palette = SystemThemeService.ComputeCompositionFlyoutPalette(isDark);

        Assert.True(palette.BodyTint.A > 0 && palette.BodyTint.A < 0xFF);
        Assert.True(palette.Divider.A > 0 && palette.Divider.A < 0xFF);
        Assert.True(palette.FooterTint.A < 0xFF);
    }

    [Fact]
    public void FluentProgressRing_ComputeArcAngles_BreathesAndRotatesWithinBounds()
    {
        var (start0, sweep0) = DimDock.UI.FluentProgressRing.ComputeArcAngles(0.0);
        var (startMid, sweepMid) = DimDock.UI.FluentProgressRing.ComputeArcAngles(0.6665);
        var (startEnd, sweepEnd) = DimDock.UI.FluentProgressRing.ComputeArcAngles(1.333);

        Assert.InRange(start0, 0.0, 360.0);
        Assert.InRange(sweep0, 17.9, 18.1);
        Assert.True(sweepMid > 240.0 && sweepMid <= 245.1, $"Expected expanded mid-cycle arc, got {sweepMid}");
        Assert.InRange(sweepEnd, 17.9, 18.1);
        Assert.NotEqual(start0, startEnd);
    }

    [Fact]
    public void DimDockAssembly_EmbedsAcrylicNoiseResource()
    {
        var assembly = typeof(SystemThemeService).Assembly;
        using var stream = assembly.GetManifestResourceStream("DimDock.Assets.NoiseAsset_256x256.png");
        Assert.NotNull(stream);
        Assert.True(stream!.Length > 0);
    }

    [Fact]
    public void AppLogger_WritesFormattedLineAndRotatesOversizedLog()
    {
        string logPath = Path.Combine(_tempDir, "dimdock.log");
        AppLogger.ConfigurePathForTests(logPath);

        AppLogger.Warn("Test warning", new InvalidOperationException("boom"));

        string text = File.ReadAllText(logPath);
        Assert.Contains("[WARN] Test warning :: InvalidOperationException: boom", text);

        // Exceed 256 KB rotation threshold and verify rollover to .old
        File.WriteAllBytes(logPath, new byte[260 * 1024]);
        AppLogger.Info("After rotation");

        Assert.True(File.Exists(logPath + ".old"));
        Assert.Contains("[INFO] After rotation", File.ReadAllText(logPath));
    }

    public void Dispose()
    {
        AppLogger.ConfigurePathForTests(_originalLogPath);
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
