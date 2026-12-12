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
    public class AppConfig
    {
        [DataMember] public double Left = -99999;
        [DataMember] public double Top = 82;
        [DataMember] public double Width = 720;
        [DataMember] public double FontSize = 36;
        [DataMember] public string FontFamily = "Noto Serif SC";
        [DataMember] public int FontWeight = 500;          // 300 | 400 | 500 | 700
        [DataMember] public double LetterSpacing = 1.0;    // 0 - 8 px
        [DataMember] public string AnimStyle = "FoliaSpring"; // FoliaSpring | CinemaFocus | CascadeWave | RiseFade | MaskedRise | BlurFocus | SlideSilk | Still
        [DataMember] public string MotionSpeed = "Normal"; // Slow | Normal | Snappy
        [DataMember] public string LyricLayout = "Dual";   // Single | Dual | Triple | Vertical
        [DataMember] public bool ShowCoverArt = false;
        [DataMember] public string CoverStyle = "Vinyl";   // Rounded | Vinyl
        [DataMember] public bool EnableSpectrumBar = false;
        [DataMember] public string TextAlign = "Center";   // Left | Center | Right
        [DataMember] public string TextShadowStyle = "Soft"; // Soft | Outline | None
        [DataMember] public bool FilterCredits = true;
        [DataMember] public bool EnableParticles = true;
        [DataMember] public bool UseCustomColors = false;
        [DataMember] public bool UseGradientColor = false;
        [DataMember] public string CustomOnColor = "#F0F7FF";
        [DataMember] public string CustomOnEndColor = "#B993FF";
        [DataMember] public string CustomOffColor = "#8CB2D4";
        [DataMember] public string CustomGlowColor = "#6EA8FF";
        [DataMember] public double UnsungOpacity = 0.72;
        [DataMember] public string CustomFontFile = "";
        [DataMember] public string CustomCss = "";
        [DataMember] public string Theme = "SnowWhite";
        [DataMember] public bool UseWebSkin = true;
        [DataMember] public string WebSkinName = "snow-night";
        [DataMember] public string PreferredSource = "Folia"; // Folia | Kugou | QQMusic | NetEase | LrcLib
        [DataMember] public string GlowLevel = "Normal"; // legacy compat
        [DataMember] public double GlowScale = 1.0;      // 0.0 - 1.5 continuous slider
        [DataMember] public bool Locked = false;
        [DataMember] public bool Topmost = true;
        [DataMember] public bool PreventWinDHide = true;
        [DataMember] public bool ShowMeta = true;
        [DataMember] public string DisplayMode = "Stage";  // Stage | Capsule | Taskbar
        [DataMember] public bool ShowProgressLine = false;
        [DataMember] public bool ShowPrevLine = false;
        [DataMember] public bool ShowNextLine = true;
        [DataMember] public bool ShowTranslation = true;
        [DataMember] public bool KaraokeSweep = true;
        [DataMember] public bool EnableWordLift = false;
        [DataMember] public bool ShowRomaji = true;
        [DataMember] public bool EnableDuetLayout = true;
        [DataMember] public bool AutoHideOnPause = true;
        [DataMember] public bool AutoHideFullscreen = true;
        [DataMember] public bool HoverFadeWhenLocked = false;
        [DataMember] public string FullscreenWhitelist = "Code,devenv,chrome,msedge,firefox,Folia";
        [DataMember] public bool AutoSwitchPresetByLuma = false;
        [DataMember] public string LightBgPresetName = "浅色壁纸描边";
        [DataMember] public string DarkBgPresetName = "雪夜冰晶渐变";
        [DataMember] public bool EnableAudioReactive = false;
        [DataMember] public bool EnablePlayerUiSync = true;
        [DataMember] public double Opacity = 0.95;
        [DataMember] public double TiltY = 0.0;
        [DataMember] public double TiltX = 0.0;
        [DataMember] public double TiltZ = 0.0;
        [DataMember] public bool? Enable3dCastShadow = true;
        [DataMember] public string Shadow3dStyle = "Float"; // Off | Float | Extrude | Floor | Mirror | Chroma
        [DataMember] public double Shadow3dDepth = 1.0;
        [DataMember] public string WallpaperAdaptMode = "Off"; // Off | AutoContrast | FullHarmony | AlbumArt
        [DataMember] public bool AmbientHalo = false;
        [DataMember] public string ParticleStyle = "Snow"; // Snow | Sunbeam | Firefly | Sakura
        [DataMember] public double SubFontScale = 0.48;    // 0.35 - 0.70
        [DataMember] public double LineGapScale = 1.0;     // 0.60 - 1.60
        [DataMember] public string HotkeyToggleVisible = "Ctrl+Alt+L";
        [DataMember] public string HotkeyToggleLock = "Ctrl+Alt+K";
        [DataMember] public string HotkeyOffsetMinus = "Ctrl+Alt+Left";
        [DataMember] public string HotkeyOffsetPlus = "Ctrl+Alt+Right";
        [DataMember] public string HotkeyAlignLine = "Ctrl+Alt+Enter";
        [DataMember] public string HotkeyCycleDisplayMode = "Ctrl+Alt+M";
        [DataMember] public string ActivePresetName = "";
        [DataMember] public Dictionary<string, string> MonitorLayouts = null;
    }

    [DataContract]
    public class CachedLyrics
    {
        [DataMember] public string Source = "";
        [DataMember] public string Format = "lrc"; // krc | lrc
        [DataMember] public string Content = "";
        [DataMember] public string TranslationLrc = "";
        [DataMember] public string RomajiLrc = "";
        [DataMember] public double Duration = 0;
        [DataMember] public double UserOffsetSec = 0;
    }

    [DataContract]
    public class ThemePresetData
    {
        [DataMember] public string WebSkinName = "snow-night";
        [DataMember] public string Theme = "SnowWhite";
        [DataMember] public bool UseCustomColors = false;
        [DataMember] public bool UseGradientColor = false;
        [DataMember] public string CustomOnColor = "#F0F7FF";
        [DataMember] public string CustomOnEndColor = "#B993FF";
        [DataMember] public string CustomOffColor = "#8CB2D4";
        [DataMember] public string CustomGlowColor = "#6EA8FF";
        [DataMember] public double UnsungOpacity = 0.72;
        [DataMember] public string FontFamily = "Noto Serif SC";
        [DataMember] public string CustomFontFile = "";
        [DataMember] public int FontWeight = 500;
        [DataMember] public double FontSize = 36;
        [DataMember] public double LetterSpacing = 1.0;
        [DataMember] public double GlowScale = 1.0;
        [DataMember] public double Opacity = 0.95;
        [DataMember] public string LyricLayout = "Dual";
        [DataMember] public bool? ShowCoverArt;
        [DataMember] public string CoverStyle = "";
        [DataMember] public bool? EnableSpectrumBar;
        [DataMember] public bool? ShowMeta;
        [DataMember] public bool ShowPrevLine = false;
        [DataMember] public bool ShowNextLine = true;
        [DataMember] public bool? ShowTranslation;
        [DataMember] public bool? ShowRomaji;
        [DataMember] public bool? KaraokeSweep;
        [DataMember] public bool EnableWordLift = false;
        [DataMember] public bool EnableParticles = true;
        [DataMember] public bool? EnableAudioReactive;
        [DataMember] public string AnimStyle = "FoliaSpring";
        [DataMember] public string MotionSpeed = "Normal";
        [DataMember] public string TextAlign = "Center";
        [DataMember] public string TextShadowStyle = "Soft";
        [DataMember] public string CustomCss = "";
        [DataMember] public double TiltY = 0.0;
        [DataMember] public double TiltX = 0.0;
        [DataMember] public double TiltZ = 0.0;
        [DataMember] public string WallpaperAdaptMode = "Off";
        [DataMember] public bool AmbientHalo = false;
        [DataMember] public string Shadow3dStyle = "";
        [DataMember] public double? Shadow3dDepth;
        [DataMember] public string ParticleStyle = "";
        [DataMember] public double? SubFontScale;
        [DataMember] public double? LineGapScale;
    }

    public class ThemePalette
    {
        public string Name;
        public string SungColor;
        public string UnsungColor;
        public string GlowColor;
        public double GlowBlur;
        public double GlowOpacity;
        public string PrevColor;
        public string NextColor;
        public string TransColor;
        public string MetaColor;
        public string DotColor;
    }

    public class LyricWord
    {
        public double OffsetSec;
        public double DurationSec;
        public string Text;
        public double WeightStart;
        public double WeightEnd;
    }

    public class LyricLine
    {
        public double Time;
        public double Duration; // >0 if from KRC
        public string Text;
        public string Translation;
        public string Romaji;
        public List<LyricWord> Words;
        public double TotalWeight;
        public int VoicePart = 0; // 0=默认/合唱, 1=声部1/左, 2=声部2/右, 3=和声
    }

    public class LyricCandidateInfo
    {
        public string Source = "";
        public string Title = "";
        public string Artist = "";
        public int DurationSec = 0;
        public string Badge = "";
        public string KugouId = "";
        public string KugouAccessKey = "";
        public string NetEaseSongId = "";
        public string QqSongMid = "";
        public string LrcLibSynced = "";
        public string LrcLibPlain = "";
        public CachedLyrics Prefetched = null;
    }

    public class LyricCandidatePreview
    {
        public bool Ok = false;
        public string SummaryBadge = "";
        public List<string> SampleLines = new List<string>();
        public string ErrorMessage = "";
    }

    public class AppUpdateInfo
    {
        public bool Success = false;
        public string Error = "";
        public string CurrentVersion = SnowLyricsWindow.AppVersion;
        public string LatestVersion = "";
        public bool HasUpdate = false;
        public string ReleaseDate = "";
        public string SizeText = "";
        public string Sha256 = "";
        public string DownloadUrl = "";
        public string ReleaseUrl = "";
        public string Changelog = "";
    }
}