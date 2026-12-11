using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Windows.Media.Control;

using WinForms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using MediaFontFamily = System.Windows.Media.FontFamily;
using MediaPoint = System.Windows.Point;
using MediaLinearGradientBrush = System.Windows.Media.LinearGradientBrush;
using IOPath = System.IO.Path;
using UIA = System.Windows.Automation;

namespace SnowLyricsApp
{
    public partial class SnowLyricsWindow : Window
    {
        private static ThemePresetData PresetFromConfig(AppConfig c)
        {
            return new ThemePresetData
            {
                WebSkinName = string.IsNullOrEmpty(c.WebSkinName) ? "snow-night" : c.WebSkinName,
                Theme = c.Theme ?? "SnowWhite",
                UseCustomColors = c.UseCustomColors,
                UseGradientColor = c.UseGradientColor,
                CustomOnColor = c.CustomOnColor ?? "#F0F7FF",
                CustomOnEndColor = c.CustomOnEndColor ?? "#B993FF",
                CustomOffColor = c.CustomOffColor ?? "#8CB2D4",
                CustomGlowColor = c.CustomGlowColor ?? "#6EA8FF",
                UnsungOpacity = c.UnsungOpacity > 0.05 ? c.UnsungOpacity : 0.54,
                FontFamily = string.IsNullOrEmpty(c.FontFamily) ? "Noto Serif SC" : c.FontFamily,
                CustomFontFile = c.CustomFontFile ?? "",
                FontWeight = c.FontWeight > 0 ? c.FontWeight : 500,
                FontSize = c.FontSize >= 16 ? c.FontSize : 36,
                LetterSpacing = c.LetterSpacing,
                GlowScale = c.GlowScale >= 0 ? c.GlowScale : 1.0,
                Opacity = c.Opacity > 0.1 ? c.Opacity : 0.95,
                LyricLayout = string.IsNullOrEmpty(c.LyricLayout) ? "Dual" : c.LyricLayout,
                ShowCoverArt = c.ShowCoverArt,
                CoverStyle = string.IsNullOrEmpty(c.CoverStyle) ? "Vinyl" : c.CoverStyle,
                EnableSpectrumBar = c.EnableSpectrumBar,
                ShowMeta = c.ShowMeta,
                ShowPrevLine = c.ShowPrevLine,
                ShowNextLine = c.ShowNextLine,
                ShowTranslation = c.ShowTranslation,
                ShowRomaji = c.ShowRomaji,
                KaraokeSweep = c.KaraokeSweep,
                EnableWordLift = c.EnableWordLift,
                EnableParticles = c.EnableParticles,
                EnableAudioReactive = c.EnableAudioReactive,
                AnimStyle = string.IsNullOrEmpty(c.AnimStyle) ? "FoliaSpring" : c.AnimStyle,
                MotionSpeed = string.IsNullOrEmpty(c.MotionSpeed) ? "Normal" : c.MotionSpeed,
                TextAlign = string.IsNullOrEmpty(c.TextAlign) ? "Center" : c.TextAlign,
                TextShadowStyle = string.IsNullOrEmpty(c.TextShadowStyle) ? "Soft" : c.TextShadowStyle,
                CustomCss = SanitizeCustomCss(c.CustomCss),
                TiltY = c.TiltY,
                TiltX = c.TiltX,
                TiltZ = c.TiltZ,
                WallpaperAdaptMode = string.IsNullOrEmpty(c.WallpaperAdaptMode) ? "Off" : c.WallpaperAdaptMode,
                AmbientHalo = c.AmbientHalo,
                Shadow3dStyle = NormalizeShadow3dStyle(c.Shadow3dStyle),
                Shadow3dDepth = Math.Round(Math.Max(0.2, Math.Min(2.2, c.Shadow3dDepth > 0.05 ? c.Shadow3dDepth : 1.0)), 2),
                ParticleStyle = NormalizeParticleStyle(c.ParticleStyle),
                SubFontScale = Math.Round(Math.Max(0.35, Math.Min(0.70, c.SubFontScale > 0.25 ? c.SubFontScale : 0.48)), 2),
                LineGapScale = Math.Round(Math.Max(0.60, Math.Min(1.60, c.LineGapScale > 0.30 ? c.LineGapScale : 1.0)), 2)
            };
        }

        private void WritePresetToFile(ThemePresetData preset, string path)
        {
            WriteJsonAtomic(path, preset);
        }

        private static T ReadJsonNoBom<T>(string path) where T : class
        {
            byte[] raw = File.ReadAllBytes(path);
            int start = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            if (start >= raw.Length) return null;
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream(raw, start, raw.Length - start))
                return (T)ser.ReadObject(ms);
        }

        private void EnsureStarterPresets()
        {
            try
            {
                Directory.CreateDirectory(PresetsDir);
                var starterShadowDefaults = new Dictionary<string, Tuple<string, double>>(StringComparer.OrdinalIgnoreCase)
                {
                    { "莫奈极光无框", Tuple.Create("Mirror", 1.15) },
                    { "绘光香槟舞台", Tuple.Create("Extrude", 1.05) },
                    { "镜台灵魂出窍", Tuple.Create("Float", 1.15) },
                    { "雪夜冰晶渐变", Tuple.Create("Float", 1.00) },
                    { "浅色壁纸描边", Tuple.Create("Off", 1.00) },
                    { "落日流金暖夜", Tuple.Create("Floor", 1.10) },
                    { "晴空窗景电影感", Tuple.Create("Float", 1.05) },
                    { "清墨浅底", Tuple.Create("Off", 1.00) },
                    { "森系暖阳", Tuple.Create("Float", 0.95) },
                    { "落日余晖", Tuple.Create("Floor", 1.05) },
                    { "赛博霓虹夜", Tuple.Create("Chroma", 1.20) },
                    { "青绿竖排诗词", Tuple.Create("Float", 1.00) },
                    { "黑胶频谱流光", Tuple.Create("Float", 1.05) }
                };
                string[] existing = Directory.GetFiles(PresetsDir, "*.snowtheme");
                foreach (string f in existing)
                {
                    try
                    {
                        string raw = ReadTextSmartEncoding(f);
                        string pName = IOPath.GetFileNameWithoutExtension(f) ?? "";
                        Tuple<string, double> defShadow;
                        bool isStarter = starterShadowDefaults.TryGetValue(pName, out defShadow);
                        bool needMigrateGlow = raw.IndexOf("\"GlowLevel\"", StringComparison.Ordinal) >= 0;
                        bool needMigrateShadow = isStarter && raw.IndexOf("\"Shadow3dStyle\"", StringComparison.Ordinal) < 0;
                        if (needMigrateGlow || needMigrateShadow)
                        {
                            var parsed = ReadJsonNoBom<ThemePresetData>(f);
                            if (parsed != null)
                            {
                                if (!parsed.ShowMeta.HasValue) parsed.ShowMeta = true;
                                if (!parsed.ShowTranslation.HasValue) parsed.ShowTranslation = true;
                                if (!parsed.ShowRomaji.HasValue) parsed.ShowRomaji = true;
                                if (!parsed.KaraokeSweep.HasValue) parsed.KaraokeSweep = true;
                                if (!parsed.EnableAudioReactive.HasValue) parsed.EnableAudioReactive = false;
                                if (isStarter && string.IsNullOrEmpty(parsed.Shadow3dStyle))
                                {
                                    parsed.Shadow3dStyle = defShadow.Item1;
                                    if (!parsed.Shadow3dDepth.HasValue || parsed.Shadow3dDepth.Value < 0.15)
                                        parsed.Shadow3dDepth = defShadow.Item2;
                                }
                                parsed.CustomCss = SanitizeCustomCss(parsed.CustomCss);
                                WritePresetToFile(parsed, f);
                            }
                        }
                    }
                    catch { }
                }

                string pMonetPath = IOPath.Combine(PresetsDir, "莫奈极光无框.snowtheme");
                if (!File.Exists(pMonetPath))
                {
                    var pMonet = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Aurora",
                        CustomOnColor = "#7AEBFF",
                        CustomOnEndColor = "#B993FF",
                        CustomOffColor = "#8CB2D4",
                        CustomGlowColor = "#7E9BFF",
                        UnsungOpacity = 0.90,
                        FontFamily = "Noto Serif SC",
                        FontSize = 42.2,
                        FontWeight = 700,
                        LetterSpacing = 2.86,
                        GlowScale = 1.18,
                        Opacity = 1.0,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaMonet",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = true,
                        Shadow3dStyle = "Mirror",
                        Shadow3dDepth = 1.15
                    };
                    WritePresetToFile(pMonet, pMonetPath);
                }

                string pLumierePath = IOPath.Combine(PresetsDir, "绘光香槟舞台.snowtheme");
                if (!File.Exists(pLumierePath))
                {
                    var pLumiere = new ThemePresetData
                    {
                        WebSkinName = "warm-christmas",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Sunset",
                        CustomOnColor = "#FFE28A",
                        CustomOnEndColor = "#FF8BA7",
                        CustomOffColor = "#E2C4A8",
                        CustomGlowColor = "#FFB86C",
                        UnsungOpacity = 0.72,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 700,
                        LetterSpacing = 2.2,
                        GlowScale = 1.15,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaLumiere",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Extrude",
                        Shadow3dDepth = 1.05
                    };
                    WritePresetToFile(pLumiere, pLumierePath);
                }

                string pDioramaPath = IOPath.Combine(PresetsDir, "镜台灵魂出窍.snowtheme");
                if (!File.Exists(pDioramaPath))
                {
                    var pDiorama = new ThemePresetData
                    {
                        WebSkinName = "snow-night",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Ice",
                        CustomOnColor = "#F0F7FF",
                        CustomOnEndColor = "#7AEBFF",
                        CustomOffColor = "#8CB2D4",
                        CustomGlowColor = "#6EA8FF",
                        UnsungOpacity = 0.75,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 700,
                        LetterSpacing = 2.0,
                        GlowScale = 1.20,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaDiorama",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.15
                    };
                    WritePresetToFile(pDiorama, pDioramaPath);
                }

                string p1Path = IOPath.Combine(PresetsDir, "雪夜冰晶渐变.snowtheme");
                if (!File.Exists(p1Path))
                {
                    var p1 = new ThemePresetData
                    {
                        WebSkinName = "snow-night",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Aurora",
                        CustomOnColor = "#7AEBFF",
                        CustomOnEndColor = "#B993FF",
                        CustomOffColor = "#8CB2D4",
                        CustomGlowColor = "#72B6FF",
                        UnsungOpacity = 0.50,
                        AnimStyle = "MaskedRise",
                        MotionSpeed = "Normal",
                        GlowScale = 1.10,
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.00
                    };
                    WritePresetToFile(p1, p1Path);
                }

                string p2Path = IOPath.Combine(PresetsDir, "浅色壁纸描边.snowtheme");
                if (!File.Exists(p2Path))
                {
                    var p2 = new ThemePresetData
                    {
                        WebSkinName = "cinema-sub",
                        UseCustomColors = true,
                        UseGradientColor = false,
                        Theme = "Moon",
                        CustomOnColor = "#FFFFFF",
                        CustomOffColor = "#DCE6F2",
                        CustomGlowColor = "#4A90E2",
                        UnsungOpacity = 0.76,
                        TextShadowStyle = "Outline",
                        FontWeight = 700,
                        AnimStyle = "RiseFade",
                        MotionSpeed = "Snappy",
                        GlowScale = 0.70,
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = true,
                        Shadow3dStyle = "Off",
                        Shadow3dDepth = 1.00
                    };
                    WritePresetToFile(p2, p2Path);
                }

                string p3Path = IOPath.Combine(PresetsDir, "落日流金暖夜.snowtheme");
                if (!File.Exists(p3Path))
                {
                    var p3 = new ThemePresetData
                    {
                        WebSkinName = "warm-christmas",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Sunset",
                        CustomOnColor = "#FFE28A",
                        CustomOnEndColor = "#FF8BA7",
                        CustomOffColor = "#E2C4A8",
                        CustomGlowColor = "#FFB86C",
                        UnsungOpacity = 0.52,
                        AnimStyle = "RiseFade",
                        MotionSpeed = "Slow",
                        GlowScale = 1.08,
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Floor",
                        Shadow3dDepth = 1.10
                    };
                    WritePresetToFile(p3, p3Path);
                }

                string pSkyPath = IOPath.Combine(PresetsDir, "晴空窗景电影感.snowtheme");
                if (!File.Exists(pSkyPath))
                {
                    var pSky = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Moon",
                        CustomOnColor = "#FFFFFF",
                        CustomOnEndColor = "#DFF4FF",
                        CustomOffColor = "#EAF7FF",
                        CustomGlowColor = "#5EC2FF",
                        UnsungOpacity = 0.88,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 700,
                        LetterSpacing = 2.4,
                        GlowScale = 0.88,
                        Opacity = 1.0,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaMonet",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        TiltY = 0.0,
                        TiltX = 0.0,
                        TiltZ = -2.0,
                        WallpaperAdaptMode = "FullHarmony",
                        AmbientHalo = true,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.05
                    };
                    WritePresetToFile(pSky, pSkyPath);
                }

                string pInkPath = IOPath.Combine(PresetsDir, "清墨浅底.snowtheme");
                if (!File.Exists(pInkPath))
                {
                    var pInk = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Moon",
                        CustomOnColor = "#173A5E",
                        CustomOnEndColor = "#2A638C",
                        CustomOffColor = "#4A7496",
                        CustomGlowColor = "#FFFFFF",
                        UnsungOpacity = 0.72,
                        FontFamily = "Noto Serif SC",
                        FontSize = 39.0,
                        FontWeight = 700,
                        LetterSpacing = 2.0,
                        GlowScale = 0.85,
                        Opacity = 1.0,
                        TextShadowStyle = "None",
                        TextAlign = "Center",
                        AnimStyle = "FoliaMonet",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = false,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Off",
                        Shadow3dDepth = 1.00
                    };
                    WritePresetToFile(pInk, pInkPath);
                }

                string pForestPath = IOPath.Combine(PresetsDir, "森系暖阳.snowtheme");
                if (!File.Exists(pForestPath))
                {
                    var pForest = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "SnowWhite",
                        CustomOnColor = "#FFFDF4",
                        CustomOnEndColor = "#C9F2A8",
                        CustomOffColor = "#B8D9B0",
                        CustomGlowColor = "#9BE078",
                        UnsungOpacity = 0.84,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 600,
                        LetterSpacing = 2.2,
                        GlowScale = 0.85,
                        Opacity = 1.0,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaLumiere",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "FullHarmony",
                        AmbientHalo = true,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 0.95
                    };
                    WritePresetToFile(pForest, pForestPath);
                }

                string pSunsetPath = IOPath.Combine(PresetsDir, "落日余晖.snowtheme");
                if (!File.Exists(pSunsetPath))
                {
                    var pSunset = new ThemePresetData
                    {
                        WebSkinName = "warm-christmas",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Sunset",
                        CustomOnColor = "#FFE08A",
                        CustomOnEndColor = "#FF849B",
                        CustomOffColor = "#E5C3B0",
                        CustomGlowColor = "#FFA26B",
                        UnsungOpacity = 0.80,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 700,
                        LetterSpacing = 2.2,
                        GlowScale = 1.05,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaLumiere",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "FullHarmony",
                        AmbientHalo = true,
                        Shadow3dStyle = "Floor",
                        Shadow3dDepth = 1.05
                    };
                    WritePresetToFile(pSunset, pSunsetPath);
                }

                string pCyberPath = IOPath.Combine(PresetsDir, "赛博霓虹夜.snowtheme");
                if (!File.Exists(pCyberPath))
                {
                    var pCyber = new ThemePresetData
                    {
                        WebSkinName = "snow-night",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Aurora",
                        CustomOnColor = "#56F0FF",
                        CustomOnEndColor = "#FF6CE5",
                        CustomOffColor = "#7C92C4",
                        CustomGlowColor = "#B35CFF",
                        UnsungOpacity = 0.72,
                        FontFamily = "Noto Serif SC",
                        FontSize = 42.0,
                        FontWeight = 700,
                        LetterSpacing = 2.4,
                        GlowScale = 1.25,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaDiorama",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "Off",
                        AmbientHalo = false,
                        Shadow3dStyle = "Chroma",
                        Shadow3dDepth = 1.20
                    };
                    WritePresetToFile(pCyber, pCyberPath);
                }

                string pVertPath = IOPath.Combine(PresetsDir, "青绿竖排诗词.snowtheme");
                if (!File.Exists(pVertPath))
                {
                    var pVert = new ThemePresetData
                    {
                        WebSkinName = "snow-night",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "SnowWhite",
                        CustomOnColor = "#F2FFF8",
                        CustomOnEndColor = "#8AE8D2",
                        CustomOffColor = "#8EC8B8",
                        CustomGlowColor = "#5CD6B8",
                        UnsungOpacity = 0.70,
                        FontFamily = "朱雀仿宋",
                        FontSize = 38.0,
                        FontWeight = 500,
                        LetterSpacing = 3.2,
                        GlowScale = 1.0,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaLumiere",
                        MotionSpeed = "Normal",
                        LyricLayout = "Vertical",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        ShowCoverArt = true,
                        CoverStyle = "Vinyl",
                        EnableSpectrumBar = false,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        ParticleStyle = "Sakura",
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "FullHarmony",
                        AmbientHalo = false,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.00,
                        TiltY = -6.0,
                        TiltX = 2.0,
                        TiltZ = 0.0
                    };
                    WritePresetToFile(pVert, pVertPath);
                }

                string pVinylPath = IOPath.Combine(PresetsDir, "黑胶频谱流光.snowtheme");
                if (!File.Exists(pVinylPath))
                {
                    var pVinyl = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Aurora",
                        CustomOnColor = "#7AEBFF",
                        CustomOnEndColor = "#B993FF",
                        CustomOffColor = "#8CB2D4",
                        CustomGlowColor = "#7E9BFF",
                        UnsungOpacity = 0.74,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 500,
                        LetterSpacing = 1.8,
                        GlowScale = 1.15,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaMonet",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        ShowCoverArt = true,
                        CoverStyle = "Vinyl",
                        EnableSpectrumBar = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        ParticleStyle = "Snow",
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AlbumArt",
                        AmbientHalo = false,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.05,
                        TiltY = -8.0,
                        TiltX = 2.0,
                        TiltZ = -2.0
                    };
                    WritePresetToFile(pVinyl, pVinylPath);
                }
            }
            catch { }
        }

        public List<string> GetSavedPresetNames()
        {
            var list = new List<string>();
            try
            {
                EnsureStarterPresets();
                if (Directory.Exists(PresetsDir))
                {
                    foreach (var f in Directory.GetFiles(PresetsDir, "*.snowtheme").OrderBy(x => x))
                        list.Add(IOPath.GetFileNameWithoutExtension(f));
                }
            }
            catch { }
            return list;
        }

        public bool SaveCurrentAsPreset(string name)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(name)) return false;
                string clean = name.Trim();
                foreach (char c in IOPath.GetInvalidFileNameChars())
                    clean = clean.Replace(c.ToString(), "");
                if (string.IsNullOrEmpty(clean)) return false;
                Directory.CreateDirectory(PresetsDir);
                WritePresetToFile(PresetFromConfig(_cfg), IOPath.Combine(PresetsDir, clean + ".snowtheme"));
                _cfg.ActivePresetName = clean;
                SaveConfig();
                ShowToast("已保存预设：" + clean);
                return true;
            }
            catch { return false; }
        }

        public bool ExportPresetToFile(string dstPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dstPath)) return false;
                WritePresetToFile(PresetFromConfig(_cfg), dstPath);
                ShowToast("已导出预设：" + IOPath.GetFileName(dstPath));
                return true;
            }
            catch { return false; }
        }

        public bool ApplyPresetFromFile(string filePath)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return false;
                var p = ReadJsonNoBom<ThemePresetData>(filePath);
                if (p == null) return false;

                // Apply visual & motion DIY properties while preserving window position/lock/sync settings
                _cfg.WebSkinName = string.IsNullOrEmpty(p.WebSkinName) ? "snow-night" : p.WebSkinName;
                _cfg.UseCustomColors = p.UseCustomColors;
                _cfg.UseGradientColor = p.UseGradientColor;
                _cfg.Theme = p.Theme ?? "SnowWhite";
                _cfg.CustomOnColor = p.CustomOnColor ?? "#F0F7FF";
                _cfg.CustomOnEndColor = p.CustomOnEndColor ?? "#B993FF";
                _cfg.CustomOffColor = p.CustomOffColor ?? "#8CB2D4";
                _cfg.CustomGlowColor = p.CustomGlowColor ?? "#6EA8FF";
                _cfg.UnsungOpacity = p.UnsungOpacity > 0.05 ? p.UnsungOpacity : 0.54;
                _cfg.FontFamily = string.IsNullOrEmpty(p.FontFamily) ? "Noto Serif SC" : p.FontFamily;
                _cfg.CustomFontFile = p.CustomFontFile ?? "";
                _cfg.FontWeight = p.FontWeight > 0 ? p.FontWeight : 500;
                _cfg.FontSize = p.FontSize >= 16 ? p.FontSize : 36;
                _cfg.LetterSpacing = p.LetterSpacing;
                _cfg.GlowScale = p.GlowScale >= 0 ? p.GlowScale : 1.0;
                _cfg.Opacity = p.Opacity > 0.1 ? p.Opacity : 0.95;
                _cfg.LyricLayout = string.IsNullOrEmpty(p.LyricLayout) ? "Dual" : p.LyricLayout;
                if (p.ShowCoverArt.HasValue) _cfg.ShowCoverArt = p.ShowCoverArt.Value;
                if (!string.IsNullOrWhiteSpace(p.CoverStyle))
                    _cfg.CoverStyle = string.Equals(p.CoverStyle, "Rounded", StringComparison.OrdinalIgnoreCase) ? "Rounded" : "Vinyl";
                if (p.EnableSpectrumBar.HasValue) _cfg.EnableSpectrumBar = p.EnableSpectrumBar.Value;
                _cfg.ShowMeta = p.ShowMeta.HasValue ? p.ShowMeta.Value : true;
                _cfg.ShowPrevLine = p.ShowPrevLine;
                _cfg.ShowNextLine = p.ShowNextLine;
                _cfg.ShowTranslation = p.ShowTranslation.HasValue ? p.ShowTranslation.Value : true;
                _cfg.ShowRomaji = p.ShowRomaji.HasValue ? p.ShowRomaji.Value : true;
                _cfg.KaraokeSweep = p.KaraokeSweep.HasValue ? p.KaraokeSweep.Value : true;
                _cfg.AnimStyle = string.IsNullOrEmpty(p.AnimStyle) ? "RiseFade" : p.AnimStyle;
                _cfg.MotionSpeed = string.IsNullOrEmpty(p.MotionSpeed) ? "Normal" : p.MotionSpeed;
                _cfg.TextAlign = string.IsNullOrEmpty(p.TextAlign) ? "Center" : p.TextAlign;
                _cfg.TextShadowStyle = string.IsNullOrEmpty(p.TextShadowStyle) ? "Soft" : p.TextShadowStyle;
                _cfg.EnableParticles = p.EnableParticles;
                _cfg.EnableWordLift = p.EnableWordLift;
                _cfg.EnableAudioReactive = p.EnableAudioReactive.HasValue ? p.EnableAudioReactive.Value : false;
                _cfg.CustomCss = SanitizeCustomCss(p.CustomCss ?? "");
                // 窗口位置、锁定状态与 3D 空间姿态均属于用户桌面布局，切换视觉预设不破坏已调好的 3D 角度
                // 仅当预设明确非空指定了 WallpaperAdaptMode 时才更新适配开关，防止旧预设误关用户壁纸适配
                if (!string.IsNullOrEmpty(p.WallpaperAdaptMode))
                {
                    _cfg.WallpaperAdaptMode = p.WallpaperAdaptMode;
                    _cfg.AmbientHalo = p.AmbientHalo;
                }
                if (!string.IsNullOrWhiteSpace(p.Shadow3dStyle))
                {
                    _cfg.Shadow3dStyle = NormalizeShadow3dStyle(p.Shadow3dStyle);
                    _cfg.Enable3dCastShadow = !string.Equals(_cfg.Shadow3dStyle, "Off", StringComparison.OrdinalIgnoreCase);
                }
                if (p.Shadow3dDepth.HasValue && p.Shadow3dDepth.Value >= 0.15)
                {
                    _cfg.Shadow3dDepth = Math.Max(0.2, Math.Min(2.2, p.Shadow3dDepth.Value));
                }
                if (!string.IsNullOrWhiteSpace(p.ParticleStyle))
                {
                    _cfg.ParticleStyle = NormalizeParticleStyle(p.ParticleStyle);
                }
                if (p.SubFontScale.HasValue && p.SubFontScale.Value >= 0.25)
                {
                    _cfg.SubFontScale = Math.Max(0.35, Math.Min(0.70, p.SubFontScale.Value));
                }
                if (p.LineGapScale.HasValue && p.LineGapScale.Value >= 0.30)
                {
                    _cfg.LineGapScale = Math.Max(0.60, Math.Min(1.60, p.LineGapScale.Value));
                }
                _cfg.ActivePresetName = IOPath.GetFileNameWithoutExtension(filePath) ?? "";

                SelectWebSkin(_cfg.WebSkinName);
                ApplyAndSaveFromSettings("已切换预设：" + IOPath.GetFileNameWithoutExtension(filePath));
                if (!string.Equals(_cfg.WallpaperAdaptMode, "Off", StringComparison.OrdinalIgnoreCase))
                    TriggerBackdropSampleAsync();
                if (_settingsWin != null && _settingsWin.IsVisible) _settingsWin.SyncFromHost();
                return true;
            }
            catch { return false; }
        }

        public bool ImportPresetFile(string srcPath)
        {
            try
            {
                if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return false;
                Directory.CreateDirectory(PresetsDir);
                string fn = IOPath.GetFileName(srcPath);
                if (!fn.EndsWith(".snowtheme", StringComparison.OrdinalIgnoreCase))
                    fn = IOPath.GetFileNameWithoutExtension(fn) + ".snowtheme";
                string dst = IOPath.Combine(PresetsDir, fn);
                if (!string.Equals(IOPath.GetFullPath(srcPath), IOPath.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
                    File.Copy(srcPath, dst, true);
                return ApplyPresetFromFile(dst);
            }
            catch { return false; }
        }

        public void ApplyNamedPreset(string presetName)
        {
            ApplyPresetFromFile(IOPath.Combine(PresetsDir, presetName + ".snowtheme"));
        }
    }
}