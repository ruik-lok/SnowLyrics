using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

using MediaFontFamily = System.Windows.Media.FontFamily;
using IOPath = System.IO.Path;

namespace SnowLyricsApp
{
    public partial class SettingsWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_CAPTION_COLOR = 35;

        private readonly SnowLyricsWindow _host;
        private readonly Dictionary<string, Button> _navButtons = new Dictionary<string, Button>();
        private readonly Dictionary<string, FrameworkElement> _pages = new Dictionary<string, FrameworkElement>();
        private readonly Dictionary<string, RadioButton> _skinRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _weightRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _paletteRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _animRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _motionSpeedRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _layoutRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _displayModeRadios = new Dictionary<string, RadioButton>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RadioButton> _alignRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _shadowRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _sourceRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _adaptRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _shadow3dStyleRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, RadioButton> _particleStyleRadios = new Dictionary<string, RadioButton>();
        private readonly Dictionary<string, Button> _hotkeyBtns = new Dictionary<string, Button>();
        private readonly Dictionary<string, Border> _hotkeyStatusPills = new Dictionary<string, Border>();
        private readonly Dictionary<string, TextBlock> _hotkeyStatusTexts = new Dictionary<string, TextBlock>();
        private string _recordingHotkeyKey = null;

        private TextBox _txtHexOn;
        private TextBox _txtHexOnEnd;
        private TextBox _txtHexGlow;
        private Ellipse _dotHexOn;
        private Ellipse _dotHexOnEnd;
        private Ellipse _dotHexGlow;
        private CheckBox _chkGradient;
        private WrapPanel _presetWrap;
        private readonly Dictionary<string, Border> _recPresetCards = new Dictionary<string, Border>();
        private readonly Dictionary<string, Button> _recPresetBtns = new Dictionary<string, Button>();
        private WrapPanel _fontChipsWrap;
        private Border _skinSegHost;
        private ScrollViewer _mainPageScroll;
        private readonly Dictionary<string, ScrollViewer> _pageScrolls = new Dictionary<string, ScrollViewer>();
        private TextBlock _lblActiveFontBadge;
        private Border _advCustomBadgePill;
        private TextBlock _advCustomBadgeText;
        private string _lastHexOn = "";
        private string _lastHexOnEnd = "";
        private string _lastHexGlow = "";
        private string _cachedPreviewFontKey = "";
        private MediaFontFamily _cachedPreviewFontFam;

        private Border _previewCardBorder;
        private Button _btnPreviewBackdrop;
        private bool _previewLightSky = false;
        private TextBlock _previewUnsung;
        private TextBlock _previewGlowLayer;
        private TextBlock _previewSung;
        private TextBlock _previewNext;

        private TextBox _txtManualSearch;
        private TextBlock _lblSearchPlaceholder;
        private Button _btnManualSearch;
        private Button _btnRefetch;
        private TextBlock _lblSearchStatus;
        private Border _candCard;
        private StackPanel _candStack;

        private TextBlock _lblPageTitle;
        private TextBlock _lblPageSub;
        private TextBlock _lblNowPlaying;
        private TextBlock _lblSourceBadge;
        private TextBlock _sumSkinFont;
        private TextBlock _sumScene;
        private TextBlock _sumAnimLayout;
        private TextBlock _sumSource;
        private TextBlock _sumSystem;
        private WrapPanel _activeModuleWrap;
        private readonly Dictionary<string, Border> _navNumBadges = new Dictionary<string, Border>();
        private readonly Dictionary<string, System.Windows.Shapes.Path> _navIcons = new Dictionary<string, System.Windows.Shapes.Path>();

        private readonly Dictionary<string, string> _tabSubs = new Dictionary<string, string>
        {
            { "Presets", "一键应用精选壁纸场景预设，或管理本地 .snowtheme 备份。" },
            { "Appearance", "定制皮肤配色、字库字号、发光浓度以及文字对齐与阴影可读性。" },
            { "Scene", "按需开关壁纸实时自适应、3D 空间透视与飘雪定位等场景积木模块。" },
            { "Lyrics", "配置 Folia 切句动效、逐字扫光与跳动开关、时间轴校准及歌词源。" },
            { "System", "管理点击穿透、窗口避让、开机自启、全局快捷键与 E 盘缓存维护。" }
        };
        private readonly Dictionary<string, string> _tabTitles = new Dictionary<string, string>
        {
            { "Presets", "预设工坊" },
            { "Appearance", "外观与排版" },
            { "Scene", "壁纸与空间" },
            { "Lyrics", "歌词与动效" },
            { "System", "系统与维护" }
        };

        private TextBlock _lblLiveTimer;
        private Run _runOffsetVal;
        private TextBlock _lblSyncModeBadge;
        private TextBlock _lblBackdropStatus;
        private Border _backdropIconHost;
        private Border _backdropColorSwatch;
        private Border _backdropLumaBarFill;
        private Border _preview3dPlane;
        private System.Windows.Media.SkewTransform _preview3dSkew;
        private System.Windows.Media.RotateTransform _preview3dRot;
        private System.Windows.Media.ScaleTransform _preview3dScale;
        private CheckBox _chkPlayerUiSync;
        private CheckBox _chkAmbientHalo;

        // Modular block toggles (Scheme B)
        private CheckBox _chkWallModule;
        private Action<bool> _setWallModuleExpanded;
        private string _lastNonOffAdaptMode = "FullHarmony";
        private CheckBox _chk3dModule;
        private Action<bool> _set3dModuleExpanded;
        private CheckBox _chkParticlesModule;
        private Action<bool> _setParticlesModuleExpanded;

        private ScrollViewer _lyricListScroll;
        private StackPanel _lyricListStack;
        private readonly List<Border> _lyricRowBorders = new List<Border>();
        private readonly List<TextBlock> _lyricRowTexts = new List<TextBlock>();
        private int _renderedLyricsVer = -1;
        private int _lastHighlightedIdx = -2;

        private TextBlock _lblCacheCount;
        private TextBlock _lblCacheSize;
        private TextBlock _lblCacheEmptyHint;
        private Button _btnClearCache;

        private Border _pillFoliaChannel;
        private TextBlock _lblFoliaChannel;
        private Border _pillFoliaMod;
        private TextBlock _lblFoliaMod;

        private Border _pillUpdateState;
        private TextBlock _lblUpdateState;
        private TextBlock _lblUpdateLog;
        private ProgressBar _pbUpdate;
        private Button _btnCheckUpdate;
        private Button _btnApplyUpdate;
        private AppUpdateInfo _latestUpdateInfo;
        private bool _isUpdatingApp = false;

        private Run _runFontSizeVal;
        private Run _runSubFontScaleVal;
        private Run _runLineGapScaleVal;
        private Run _runLetterSpaceVal;
        private Run _runOpacityVal;
        private Run _runUnsungOpacityVal;
        private Run _runGlowVal;
        private Run _runWidthVal;
        private Run _runTiltYVal, _runTiltXVal, _runTiltZVal, _run3dShadowDepthVal;

        private CheckBox _chkLock;
        private CheckBox _chkHoverFadeLocked;
        private TextBox _txtFullscreenWhitelist;
        private TextBlock _lblHealthSummary;
        private CheckBox _chkAutoPresetLuma;
        private ComboBox _cmbLightPreset;
        private ComboBox _cmbDarkPreset;
        private CheckBox _chkTopmost;
        private CheckBox _chkAntiWinD;
        private CheckBox _chkFullscreenYield;
        private CheckBox _chkAudioReactive;
        private CheckBox _chkStartup;
        private CheckBox _chkSweep;
        private CheckBox _chkWordLift;
        private CheckBox _chkPrev;
        private CheckBox _chkNext;
        private CheckBox _chkTrans;
        private CheckBox _chkRomaji;
        private CheckBox _chkMeta;
        private CheckBox _chkAutoHide;
        private CheckBox _chkShowCoverArt;
        private CheckBox _chkCoverVinyl;
        private CheckBox _chkSpectrumBar;
        private CheckBox _chkShowProgressLine;
        private CheckBox _chkDuetLayout;

        private Slider _sldFontSize;
        private Slider _sldSubFontScale;
        private Slider _sldLineGapScale;
        private Slider _sldLetterSpace;
        private Slider _sldOpacity;
        private Slider _sldUnsungOpacity;
        private Slider _sldWidth;
        private Slider _sldGlow;
        private Slider _sldTiltY, _sldTiltX, _sldTiltZ, _sld3dShadowDepth;

        private DispatcherTimer _statusTimer;
        private bool _suppressEvents = false;
        private bool _isApplyingCandidate = false;
        private bool _isSearching = false;
        private int _searchSeq = 0;
        private string _activeTab = "";

        public SettingsWindow(SnowLyricsWindow host)
        {
            _host = host;
            Title = "SnowLyrics 设置中心";
            Width = 1080;
            Height = 720;
            MinWidth = 960;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new MediaFontFamily("Microsoft YaHei UI");
            ResizeMode = ResizeMode.CanResize;

            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            LoadAppIcon();
            InjectBlueWhiteResourceDictionary();

            SetResourceReference(BackgroundProperty, "PaperBrush");
            SetResourceReference(ForegroundProperty, "InkBrush");

            SourceInitialized += (s, e) => ApplyWin11Chrome(this);

            AllowDrop = true;
            DragOver += (s, e) =>
            {
                bool allow = false;
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0)
                    {
                        string ext = (IOPath.GetExtension(files[0]) ?? "").ToLowerInvariant();
                        allow = ext == ".lrc" || ext == ".krc" || ext == ".txt" || ext == ".ttf" || ext == ".otf" || ext == ".woff2" || ext == ".snowtheme";
                    }
                }
                e.Effects = allow ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Drop += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null && files.Length > 0)
                    {
                        string ext = (IOPath.GetExtension(files[0]) ?? "").ToLowerInvariant();
                        _host.HandleDroppedFile(files[0]);
                        if (ext != ".ttf" && ext != ".otf" && ext != ".woff2" && ext != ".snowtheme")
                            SyncFromHost();
                    }
                }
            };

            BuildLayout();
            SyncFromHost();
            SwitchTab("Presets", false);

            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _statusTimer.Tick += (s, e) => RefreshLiveStatus();
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible)
                {
                    _statusTimer.Start();
                    SyncFromHost();
                    RefreshLiveStatus();
                }
                else
                {
                    _statusTimer.Stop();
                }
            };
            Closed += (s, e) => { _statusTimer.Stop(); };

            Closing += (s, e) =>
            {
                if (!_host.IsClosingApp)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
        }

        private void LoadAppIcon()
        {
            try
            {
                string asmDir = IOPath.GetDirectoryName(typeof(SettingsWindow).Assembly.Location);
                string baseDir = asmDir ?? AppDomain.CurrentDomain.BaseDirectory;
                string pngPath = IOPath.Combine(baseDir, "SnowLyrics.png");
                if (File.Exists(pngPath))
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.UriSource = new Uri(pngPath, UriKind.Absolute);
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.EndInit();
                    bi.Freeze();
                    Icon = bi;
                    return;
                }
                string icoPath = IOPath.Combine(baseDir, "SnowLyrics-wings.ico");
                if (!File.Exists(icoPath)) icoPath = IOPath.Combine(baseDir, "SnowLyrics.ico");
                if (File.Exists(icoPath))
                {
                    var decoder = new IconBitmapDecoder(new Uri(icoPath, UriKind.Absolute), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var best = decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - 32)).FirstOrDefault();
                    Icon = best ?? decoder.Frames[0];
                }
            }
            catch { }
        }

        private void ApplyWin11Chrome(Window win)
        {
            if (win == null) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
                var paper = (System.Windows.Media.Color)FindResource("PaperColor");
                int captionBgr = (paper.B << 16) | (paper.G << 8) | paper.R;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionBgr, sizeof(int));
            }
            catch { }
        }

        private void InjectBlueWhiteResourceDictionary()
        {
            // ALL colors live exclusively inside this ResourceDictionary (blue-spec.md §1 & §5)
            string xaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <!-- ==================== Color Tokens (Apple iOS System Grouped Light) ==================== -->
    <Color x:Key=""PaperColor"">#F2F2F7</Color>
    <Color x:Key=""Paper2Color"">#EFEFF4</Color>
    <Color x:Key=""Paper3Color"">#E5E5EA</Color>
    <Color x:Key=""SidebarColor"">#EBEBF0</Color>
    <Color x:Key=""CardColor"">#FFFFFF</Color>
    <Color x:Key=""RailFootColor"">#CCFFFFFF</Color>
    <Color x:Key=""InkColor"">#1C1C1E</Color>
    <Color x:Key=""Ink2Color"">#3C3C43</Color>
    <Color x:Key=""Ink3Color"">#8E8E93</Color>
    <Color x:Key=""LineColor"">#12000000</Color>
    <Color x:Key=""LineStrongColor"">#22000000</Color>
    <Color x:Key=""AccentColor"">#007AFF</Color>
    <Color x:Key=""AccentSoftColor"">#1A007AFF</Color>
    <Color x:Key=""OnAccentColor"">#FFFFFF</Color>
    <Color x:Key=""IosGreenColor"">#34C759</Color>
    <Color x:Key=""IosSwitchOffColor"">#D1D1D6</Color>
    <Color x:Key=""DangerColor"">#FF3B30</Color>
    <Color x:Key=""DangerBorderColor"">#4DFF3B30</Color>
    <Color x:Key=""DangerHoverBgColor"">#14FF3B30</Color>
    <Color x:Key=""PreviewBgStartColor"">#0F1A2B</Color>
    <Color x:Key=""PreviewBgEndColor"">#0A111C</Color>
    <Color x:Key=""PreviewSkyStartColor"">#1A82EC</Color>
    <Color x:Key=""PreviewSkyMidColor"">#64C6FF</Color>
    <Color x:Key=""PreviewSkyEndColor"">#C2EEFF</Color>
    <Color x:Key=""PreviewSkyBorderColor"">#74C0F6</Color>
    <Color x:Key=""PreviewSkyShadowColor"">#0E3468</Color>
    <Color x:Key=""PreviewPillBgColor"">#2EFFFFFF</Color>
    <Color x:Key=""PalSkinDotColor"">#8C9EB4</Color>
    <Color x:Key=""LyricOnColor"">#EAF3FF</Color>
    <Color x:Key=""LyricOffColor"">#8CB2D4</Color>
    <Color x:Key=""ShadowInkColor"">#000000</Color>
    <Color x:Key=""SuccessColor"">#34C759</Color>
    <Color x:Key=""SuccessSoftColor"">#1A34C759</Color>

    <!-- DIY Palette Preset Tokens (all inside ResourceDictionary) -->
    <Color x:Key=""PalIceOn"">#F0F7FF</Color>
    <Color x:Key=""PalIceOff"">#8CB2D4</Color>
    <Color x:Key=""PalIceGlow"">#6EA8FF</Color>
    <Color x:Key=""PalWarmOn"">#FFF9EC</Color>
    <Color x:Key=""PalWarmOff"">#D9BE98</Color>
    <Color x:Key=""PalWarmGlow"">#FFC662</Color>
    <Color x:Key=""PalMintOn"">#ECFFF9</Color>
    <Color x:Key=""PalMintOff"">#85C9B8</Color>
    <Color x:Key=""PalMintGlow"">#5EE8C8</Color>
    <Color x:Key=""PalSakuraOn"">#FFF2F8</Color>
    <Color x:Key=""PalSakuraOff"">#D6A4BE</Color>
    <Color x:Key=""PalSakuraGlow"">#FF94C8</Color>
    <Color x:Key=""PalMoonOn"">#F7F9FC</Color>
    <Color x:Key=""PalMoonOff"">#A8B5C8</Color>
    <Color x:Key=""PalMoonGlow"">#C8D8F0</Color>
    <Color x:Key=""PalAuroraOn"">#7AEBFF</Color>
    <Color x:Key=""PalAuroraEnd"">#B993FF</Color>
    <Color x:Key=""PalAuroraOff"">#8CB2D4</Color>
    <Color x:Key=""PalAuroraGlow"">#7E9BFF</Color>
    <Color x:Key=""PalSunsetOn"">#FFE28A</Color>
    <Color x:Key=""PalSunsetEnd"">#FF8BA7</Color>
    <Color x:Key=""PalSunsetOff"">#DFB8B0</Color>
    <Color x:Key=""PalSunsetGlow"">#FFA07A</Color>
    <Color x:Key=""PalSkyOn"">#FFFFFF</Color>
    <Color x:Key=""PalSkyEnd"">#5EC2FF</Color>
    <Color x:Key=""PalInkOn"">#173A5E</Color>
    <Color x:Key=""PalInkEnd"">#4E89B4</Color>
    <Color x:Key=""PalForestOn"">#FFFDF4</Color>
    <Color x:Key=""PalForestEnd"">#8FE06C</Color>
    <Color x:Key=""PalCyberOn"">#56F0FF</Color>
    <Color x:Key=""PalCyberEnd"">#FF6CE5</Color>

    <!-- Scene Miniature Preview Tokens (all inside ResourceDictionary) -->
    <Color x:Key=""ScAuroraBg1"">#0E1A30</Color>
    <Color x:Key=""ScAuroraBg2"">#1B3258</Color>
    <Color x:Key=""ScAuroraWave"">#427AA8FF</Color>
    <Color x:Key=""ScSkyBg1"">#3EA8F6</Color>
    <Color x:Key=""ScSkyBg2"">#BDE6FF</Color>
    <Color x:Key=""ScSkyCloud"">#D8FFFFFF</Color>
    <Color x:Key=""ScSkyRidge"">#68236B9C</Color>
    <Color x:Key=""ScSkyShadow"">#AA164B7A</Color>
    <Color x:Key=""ScInkBg1"">#EEF5FA</Color>
    <Color x:Key=""ScInkBg2"">#DCEAF5</Color>
    <Color x:Key=""ScInkMount"">#9CB8CE</Color>
    <Color x:Key=""ScForestBg1"">#23523B</Color>
    <Color x:Key=""ScForestBg2"">#66A86E</Color>
    <Color x:Key=""ScForestLeaf"">#4A9AE68B</Color>
    <Color x:Key=""ScSunsetBg1"">#582B54</Color>
    <Color x:Key=""ScSunsetBg2"">#EC8A66</Color>
    <Color x:Key=""ScSunsetSun"">#98FFD47A</Color>
    <Color x:Key=""ScDioramaBg1"">#0C172B</Color>
    <Color x:Key=""ScDioramaBg2"">#19345E</Color>
    <Color x:Key=""ScDioramaGrid"">#457AEBFF</Color>
    <Color x:Key=""ScCyberBg1"">#120C24</Color>
    <Color x:Key=""ScCyberBg2"">#281448</Color>
    <Color x:Key=""ScCyberNeon"">#58FF6CE5</Color>
    <Color x:Key=""ScWarmBg1"">#2C1A12</Color>
    <Color x:Key=""ScWarmBg2"">#633822</Color>
    <Color x:Key=""ScWarmBeam"">#44FFD27D</Color>
    <Color x:Key=""ScHaloBg"">#3A0F223D</Color>
    <Color x:Key=""CardEdgeColor"">#1C000000</Color>

    <SolidColorBrush x:Key=""PaperBrush"" Color=""{StaticResource PaperColor}""/>
    <SolidColorBrush x:Key=""Paper2Brush"" Color=""{StaticResource Paper2Color}""/>
    <SolidColorBrush x:Key=""Paper3Brush"" Color=""{StaticResource Paper3Color}""/>
    <SolidColorBrush x:Key=""SidebarBrush"" Color=""{StaticResource SidebarColor}""/>
    <SolidColorBrush x:Key=""CardBrush"" Color=""{StaticResource CardColor}""/>
    <SolidColorBrush x:Key=""RailFootBrush"" Color=""{StaticResource RailFootColor}""/>
    <SolidColorBrush x:Key=""InkBrush"" Color=""{StaticResource InkColor}""/>
    <SolidColorBrush x:Key=""Ink2Brush"" Color=""{StaticResource Ink2Color}""/>
    <SolidColorBrush x:Key=""Ink3Brush"" Color=""{StaticResource Ink3Color}""/>
    <SolidColorBrush x:Key=""LineBrush"" Color=""{StaticResource LineColor}""/>
    <SolidColorBrush x:Key=""LineStrongBrush"" Color=""{StaticResource LineStrongColor}""/>
    <SolidColorBrush x:Key=""AccentBrush"" Color=""{StaticResource AccentColor}""/>
    <SolidColorBrush x:Key=""AccentSoftBrush"" Color=""{StaticResource AccentSoftColor}""/>
    <SolidColorBrush x:Key=""OnAccentBrush"" Color=""{StaticResource OnAccentColor}""/>
    <SolidColorBrush x:Key=""IosGreenBrush"" Color=""{StaticResource IosGreenColor}""/>
    <SolidColorBrush x:Key=""IosSwitchOffBrush"" Color=""{StaticResource IosSwitchOffColor}""/>
    <SolidColorBrush x:Key=""DangerBrush"" Color=""{StaticResource DangerColor}""/>
    <SolidColorBrush x:Key=""DangerBorderBrush"" Color=""{StaticResource DangerBorderColor}""/>
    <SolidColorBrush x:Key=""DangerHoverBgBrush"" Color=""{StaticResource DangerHoverBgColor}""/>
    <SolidColorBrush x:Key=""LyricOnBrush"" Color=""{StaticResource LyricOnColor}""/>
    <SolidColorBrush x:Key=""LyricOffBrush"" Color=""{StaticResource LyricOffColor}""/>
    <SolidColorBrush x:Key=""SuccessBrush"" Color=""{StaticResource SuccessColor}""/>
    <SolidColorBrush x:Key=""SuccessSoftBrush"" Color=""{StaticResource SuccessSoftColor}""/>
    <SolidColorBrush x:Key=""PreviewPillBgBrush"" Color=""{StaticResource PreviewPillBgColor}""/>
    <SolidColorBrush x:Key=""PalSkinDotBrush"" Color=""{StaticResource PalSkinDotColor}""/>
    <SolidColorBrush x:Key=""CardEdgeBrush"" Color=""{StaticResource CardEdgeColor}""/>
    <SolidColorBrush x:Key=""ScAuroraWaveBrush"" Color=""{StaticResource ScAuroraWave}""/>
    <SolidColorBrush x:Key=""ScSkyCloudBrush"" Color=""{StaticResource ScSkyCloud}""/>
    <SolidColorBrush x:Key=""ScSkyShadowBrush"" Color=""{StaticResource ScSkyShadow}""/>
    <SolidColorBrush x:Key=""ScInkMountBrush"" Color=""{StaticResource ScInkMount}""/>
    <SolidColorBrush x:Key=""ScForestLeafBrush"" Color=""{StaticResource ScForestLeaf}""/>
    <SolidColorBrush x:Key=""ScSunsetSunBrush"" Color=""{StaticResource ScSunsetSun}""/>
    <SolidColorBrush x:Key=""ScDioramaGridBrush"" Color=""{StaticResource ScDioramaGrid}""/>
    <SolidColorBrush x:Key=""ScCyberNeonBrush"" Color=""{StaticResource ScCyberNeon}""/>
    <SolidColorBrush x:Key=""ScWarmBeamBrush"" Color=""{StaticResource ScWarmBeam}""/>
    <SolidColorBrush x:Key=""ScHaloBgBrush"" Color=""{StaticResource ScHaloBg}""/>

    <LinearGradientBrush x:Key=""PreviewBgBrush"" StartPoint=""0,0"" EndPoint=""0.8,1"">
        <GradientStop Color=""{StaticResource PreviewBgStartColor}"" Offset=""0""/>
        <GradientStop Color=""{StaticResource PreviewBgEndColor}"" Offset=""1""/>
    </LinearGradientBrush>

    <LinearGradientBrush x:Key=""PreviewSkyBgBrush"" StartPoint=""0,0"" EndPoint=""1,0.9"">
        <GradientStop Color=""{StaticResource PreviewSkyStartColor}"" Offset=""0""/>
        <GradientStop Color=""{StaticResource PreviewSkyMidColor}"" Offset=""0.52""/>
        <GradientStop Color=""{StaticResource PreviewSkyEndColor}"" Offset=""1""/>
    </LinearGradientBrush>
    <SolidColorBrush x:Key=""PreviewSkyBorderBrush"" Color=""{StaticResource PreviewSkyBorderColor}""/>
    <SolidColorBrush x:Key=""PreviewSkyShadowBrush"" Color=""{StaticResource PreviewSkyShadowColor}""/>

    <!-- Pure vector border/focus styles (0 DropShadowEffect rasterization for razor-sharp high-DPI) -->

    <!-- Shared Keyboard Focus Visual -->
    <Style x:Key=""FocusRingStyle"">
        <Setter Property=""Control.Template"">
            <Setter.Value>
                <ControlTemplate>
                    <Border BorderBrush=""{DynamicResource AccentBrush}"" BorderThickness=""2"" CornerRadius=""10"" Margin=""-2"" Opacity=""0.55""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 开关 Switch (Apple iOS 经典翠绿弹性开关) ==================== -->
    <Style x:Key=""BlueSwitchStyle"" TargetType=""CheckBox"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""FontWeight"" Value=""Medium""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <Grid Background=""Transparent"">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width=""*""/>
                            <ColumnDefinition Width=""Auto""/>
                        </Grid.ColumnDefinitions>
                        <ContentPresenter Grid.Column=""0"" VerticalAlignment=""Center"" Margin=""0,0,12,0""/>
                        <Border x:Name=""FocusHalo"" Grid.Column=""1"" CornerRadius=""16"" Padding=""2"" Background=""Transparent"" VerticalAlignment=""Center"">
                            <Border x:Name=""Track"" Width=""44"" Height=""26"" CornerRadius=""13"" Background=""{DynamicResource IosSwitchOffBrush}"">
                                <Border x:Name=""Knob"" Width=""22"" Height=""22"" CornerRadius=""11"" Background=""{DynamicResource CardBrush}""
                                        BorderBrush=""{DynamicResource CardEdgeBrush}"" BorderThickness=""1""
                                        HorizontalAlignment=""Left"" VerticalAlignment=""Center"" Margin=""2,0,0,0""/>
                            </Border>
                        </Border>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""Track"" Property=""Background"" Value=""{DynamicResource IosGreenBrush}""/>
                            <Setter TargetName=""Knob"" Property=""Margin"" Value=""20,0,0,0""/>
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <ThicknessAnimationUsingKeyFrames Storyboard.TargetName=""Knob"" Storyboard.TargetProperty=""Margin"">
                                            <SplineThicknessKeyFrame KeyTime=""0:0:0.20"" Value=""20,0,0,0"" KeySpline=""0.25,0.9,0.3,1""/>
                                        </ThicknessAnimationUsingKeyFrames>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <ThicknessAnimationUsingKeyFrames Storyboard.TargetName=""Knob"" Storyboard.TargetProperty=""Margin"">
                                            <SplineThicknessKeyFrame KeyTime=""0:0:0.20"" Value=""2,0,0,0"" KeySpline=""0.25,0.9,0.3,1""/>
                                        </ThicknessAnimationUsingKeyFrames>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <MultiTrigger>
                            <MultiTrigger.Conditions>
                                <Condition Property=""IsPressed"" Value=""True""/>
                                <Condition Property=""IsChecked"" Value=""False""/>
                            </MultiTrigger.Conditions>
                            <Setter TargetName=""Knob"" Property=""Width"" Value=""26""/>
                        </MultiTrigger>
                        <MultiTrigger>
                            <MultiTrigger.Conditions>
                                <Condition Property=""IsPressed"" Value=""True""/>
                                <Condition Property=""IsChecked"" Value=""True""/>
                            </MultiTrigger.Conditions>
                            <Setter TargetName=""Knob"" Property=""Width"" Value=""26""/>
                            <Setter TargetName=""Knob"" Property=""Margin"" Value=""16,0,0,0""/>
                        </MultiTrigger>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""FocusHalo"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""FocusHalo"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter TargetName=""FocusHalo"" Property=""BorderThickness"" Value=""1""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                            <Setter Property=""Cursor"" Value=""Arrow""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 滑块 Slider (Apple iOS 开关同尺寸饱满胶囊滑块) ==================== -->
    <Style TargetType=""Slider"">
        <Setter Property=""Height"" Value=""32""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""IsMoveToPointEnabled"" Value=""True""/>
        <Setter Property=""IsSnapToTickEnabled"" Value=""False""/>
        <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Slider"">
                    <Grid VerticalAlignment=""Center"" Background=""Transparent"">
                        <Border Height=""26"" CornerRadius=""13"" Background=""{DynamicResource IosSwitchOffBrush}"" VerticalAlignment=""Center""/>
                        <Track x:Name=""PART_Track"">
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Command=""Slider.DecreaseLarge"" Focusable=""False"">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType=""RepeatButton"">
                                            <Border Height=""26"" CornerRadius=""13,0,0,13"" Margin=""0,0,-13,0"" Background=""{DynamicResource AccentBrush}""/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.DecreaseRepeatButton>
                            <Track.IncreaseRepeatButton>
                                <RepeatButton Command=""Slider.IncreaseLarge"" Focusable=""False"">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType=""RepeatButton"">
                                            <Border Height=""26"" Background=""Transparent""/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.IncreaseRepeatButton>
                            <Track.Thumb>
                                <Thumb Focusable=""False"">
                                    <Thumb.Template>
                                        <ControlTemplate TargetType=""Thumb"">
                                            <Border x:Name=""ThumbRing"" Width=""26"" Height=""26"" Padding=""2"" CornerRadius=""13"" Background=""Transparent"">
                                                <Ellipse x:Name=""ThumbDot"" Width=""22"" Height=""22""
                                                         Fill=""{DynamicResource CardBrush}""
                                                         Stroke=""{DynamicResource LineStrongBrush}""
                                                         StrokeThickness=""1.0""/>
                                            </Border>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property=""IsMouseOver"" Value=""True"">
                                                    <Setter TargetName=""ThumbRing"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                                                    <Setter TargetName=""ThumbDot"" Property=""Stroke"" Value=""{DynamicResource AccentBrush}""/>
                                                </Trigger>
                                                <Trigger Property=""IsDragging"" Value=""True"">
                                                    <Setter TargetName=""ThumbRing"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                                                    <Setter TargetName=""ThumbDot"" Property=""Stroke"" Value=""{DynamicResource AccentBrush}""/>
                                                    <Setter TargetName=""ThumbDot"" Property=""StrokeThickness"" Value=""1.2""/>
                                                </Trigger>
                                                <DataTrigger Binding=""{Binding IsKeyboardFocused, RelativeSource={RelativeSource AncestorType=Slider}}"" Value=""True"">
                                                    <Setter TargetName=""ThumbRing"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                                                    <Setter TargetName=""ThumbDot"" Property=""Stroke"" Value=""{DynamicResource AccentBrush}""/>
                                                </DataTrigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 分段控件项 Apple iOS Segmented Control ==================== -->
    <Style x:Key=""SegmentedItemStyle"" TargetType=""RadioButton"">
        <Setter Property=""Foreground"" Value=""{DynamicResource Ink2Brush}""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""FontWeight"" Value=""Normal""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Padding"" Value=""6.5,5.5,6.5,5.5""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource FocusRingStyle}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""RadioButton"">
                    <Grid>
                        <Border x:Name=""SegBg"" Background=""Transparent"" CornerRadius=""7""/>
                        <Border x:Name=""SegBd"" Background=""Transparent"" CornerRadius=""7"" Padding=""{TemplateBinding Padding}"">
                            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                        </Border>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
                            <Setter TargetName=""SegBg"" Property=""Background"" Value=""{DynamicResource RailFootBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                            <Setter TargetName=""SegBg"" Property=""Background"" Value=""{DynamicResource CardBrush}""/>
                            <Setter TargetName=""SegBg"" Property=""BorderBrush"" Value=""{DynamicResource LineStrongBrush}""/>
                            <Setter TargetName=""SegBg"" Property=""BorderThickness"" Value=""1""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 侧边栏导航按钮 Apple iOS Sidebar Pill ==================== -->
    <Style x:Key=""NavButtonStyle"" TargetType=""Button"">
        <Setter Property=""Foreground"" Value=""{DynamicResource Ink2Brush}""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""BorderBrush"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""FontWeight"" Value=""Medium""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""HorizontalContentAlignment"" Value=""Left""/>
        <Setter Property=""Padding"" Value=""11,9,12,9""/>
        <Setter Property=""Margin"" Value=""0,0,0,4""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource FocusRingStyle}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""NavBd"" Background=""{TemplateBinding Background}""
                            CornerRadius=""10"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""NavBd"" Property=""Background"" Value=""{DynamicResource RailFootBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
                        </Trigger>
                        <Trigger Property=""Tag"" Value=""Active"">
                            <Setter TargetName=""NavBd"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource OnAccentBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 轻量文字操作按钮 Apple Text Link Button ==================== -->
    <Style x:Key=""SubtleGhostButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""BorderBrush"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""9,5,9,5""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource FocusRingStyle}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""Bd"" Background=""{TemplateBinding Background}""
                            CornerRadius=""8"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.72""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Foreground"" Value=""{DynamicResource Ink3Brush}""/>
                            <Setter Property=""Opacity"" Value=""0.5""/>
                            <Setter Property=""Cursor"" Value=""Arrow""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 普通按钮 Apple Tinted Gray Pill Button ==================== -->
    <Style TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource Paper2Brush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""13,7,13,7""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""FontWeight"" Value=""Medium""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource FocusRingStyle}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""Bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{DynamicResource LineBrush}"" BorderThickness=""1""
                            CornerRadius=""10"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""{DynamicResource Paper3Brush}""/>
                            <Setter TargetName=""Bd"" Property=""BorderBrush"" Value=""{DynamicResource LineStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.78""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""{DynamicResource Paper2Brush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource Ink3Brush}""/>
                            <Setter Property=""Opacity"" Value=""0.55""/>
                            <Setter Property=""Cursor"" Value=""Arrow""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 主强调按钮 Apple System Blue Filled Pill ==================== -->
    <Style x:Key=""AccentButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource OnAccentBrush}""/>
        <Setter Property=""BorderBrush"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""15,7,15,7""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource FocusRingStyle}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""Bd"" Background=""{TemplateBinding Background}""
                            CornerRadius=""10"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.90""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.74""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""{DynamicResource Paper3Brush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource Ink3Brush}""/>
                            <Setter Property=""FontWeight"" Value=""Normal""/>
                            <Setter Property=""Cursor"" Value=""Arrow""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 危险按钮 Apple Destructive Soft Pill ==================== -->
    <Style x:Key=""DangerButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource DangerHoverBgBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource DangerBrush}""/>
        <Setter Property=""BorderBrush"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""12,7,12,7""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource FocusRingStyle}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""Bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{DynamicResource DangerBorderBrush}"" BorderThickness=""1""
                            CornerRadius=""10"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.88""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Opacity"" Value=""0.72""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""{DynamicResource Paper2Brush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource Ink3Brush}""/>
                            <Setter Property=""Cursor"" Value=""Arrow""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 输入框 Apple Rounded Search / Text Field ==================== -->
    <Style TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""{DynamicResource Paper2Brush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""BorderBrush"" Value=""Transparent""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""Padding"" Value=""10,0,10,0""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <Border x:Name=""FocusWrap"" Padding=""2"" CornerRadius=""11"" Background=""Transparent"">
                        <Border x:Name=""InputBd"" Background=""{TemplateBinding Background}""
                                BorderBrush=""{TemplateBinding BorderBrush}""
                                BorderThickness=""1.5"" CornerRadius=""10"" Padding=""{TemplateBinding Padding}"">
                            <ScrollViewer x:Name=""PART_ContentHost"" VerticalAlignment=""Center""/>
                        </Border>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""InputBd"" Property=""Background"" Value=""{DynamicResource Paper3Brush}""/>
                        </Trigger>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""FocusWrap"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""InputBd"" Property=""Background"" Value=""{DynamicResource CardBrush}""/>
                            <Setter TargetName=""InputBd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== 极细滚动条 ScrollBar ==================== -->
    <Style TargetType=""ScrollBar"">
        <Setter Property=""Width"" Value=""6""/>
        <Setter Property=""MinWidth"" Value=""6""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ScrollBar"">
                    <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                        <Track.Thumb>
                            <Thumb>
                                <Thumb.Template>
                                    <ControlTemplate TargetType=""Thumb"">
                                        <Border CornerRadius=""3"" Background=""{DynamicResource LineStrongBrush}"" Margin=""1,2""/>
                                    </ControlTemplate>
                                </Thumb.Template>
                            </Thumb>
                        </Track.Thumb>
                    </Track>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
</ResourceDictionary>";

            var dict = (ResourceDictionary)XamlReader.Parse(xaml);
            Resources.MergedDictionaries.Add(dict);
        }

        public void SyncFromHost()
        {
            _suppressEvents = true;
            var cfg = _host.Config;

            if (_sldFontSize != null) { _sldFontSize.Value = cfg.FontSize; _runFontSizeVal.Text = ((int)cfg.FontSize).ToString(); }
            if (_sldSubFontScale != null)
            {
                double sf = Math.Round(Math.Max(0.35, Math.Min(0.70, cfg.SubFontScale > 0.25 ? cfg.SubFontScale : 0.48)) * 100.0);
                _sldSubFontScale.Value = sf;
                _runSubFontScaleVal.Text = ((int)sf).ToString();
            }
            if (_sldLineGapScale != null)
            {
                double lg = Math.Round(Math.Max(0.60, Math.Min(1.60, cfg.LineGapScale > 0.30 ? cfg.LineGapScale : 1.0)) * 100.0);
                _sldLineGapScale.Value = lg;
                _runLineGapScaleVal.Text = ((int)lg).ToString();
            }
            if (_sldLetterSpace != null) { _sldLetterSpace.Value = cfg.LetterSpacing; _runLetterSpaceVal.Text = string.Format("{0:0.0}", cfg.LetterSpacing); }
            if (_sldOpacity != null) { _sldOpacity.Value = Math.Round(cfg.Opacity * 100); _runOpacityVal.Text = ((int)Math.Round(cfg.Opacity * 100)).ToString(); }
            if (_sldGlow != null) { _sldGlow.Value = Math.Round(cfg.GlowScale * 100); _runGlowVal.Text = ((int)Math.Round(cfg.GlowScale * 100)).ToString(); }
            if (_sldUnsungOpacity != null)
            {
                double uPct = Math.Max(15, Math.Min(90, Math.Round((cfg.UnsungOpacity > 0.05 ? cfg.UnsungOpacity : 0.54) * 100)));
                _sldUnsungOpacity.Value = uPct;
                _runUnsungOpacityVal.Text = ((int)uPct).ToString();
            }
            if (_sldWidth != null)
            {
                double wClamped = Math.Max(420, Math.Min(1280, cfg.Width));
                _sldWidth.Value = wClamped;
                _runWidthVal.Text = ((int)Math.Round(wClamped)).ToString();
            }
            if (_sldTiltY != null)
            {
                double v = Math.Max(-35, Math.Min(35, cfg.TiltY));
                _sldTiltY.Value = v;
                _runTiltYVal.Text = string.Format("{0:+0;-0;0}", (int)Math.Round(v));
            }
            if (_sldTiltX != null)
            {
                double v = Math.Max(-25, Math.Min(25, cfg.TiltX));
                _sldTiltX.Value = v;
                _runTiltXVal.Text = string.Format("{0:+0;-0;0}", (int)Math.Round(v));
            }
            if (_sldTiltZ != null)
            {
                double v = Math.Max(-15, Math.Min(15, cfg.TiltZ));
                _sldTiltZ.Value = v;
                _runTiltZVal.Text = string.Format("{0:+0;-0;0}", (int)Math.Round(v));
            }
            string s3d = string.IsNullOrEmpty(cfg.Shadow3dStyle)
                ? ((cfg.Enable3dCastShadow ?? true) ? "Float" : "Off")
                : cfg.Shadow3dStyle;
            RadioButton rb3d;
            if (_shadow3dStyleRadios.TryGetValue(s3d, out rb3d)) rb3d.IsChecked = true;
            else if (_shadow3dStyleRadios.TryGetValue("Float", out rb3d)) rb3d.IsChecked = true;
            if (_sld3dShadowDepth != null)
            {
                double rawD = cfg.Shadow3dDepth > 0.15 ? cfg.Shadow3dDepth : 1.0;
                double dv = Math.Round(Math.Max(0.2, Math.Min(2.2, rawD)) * 100.0);
                _sld3dShadowDepth.Value = dv;
                _run3dShadowDepthVal.Text = ((int)dv).ToString();
                _sld3dShadowDepth.IsEnabled = !string.Equals(s3d, "Off", StringComparison.OrdinalIgnoreCase);
            }

            RadioButton rb;
            if (_skinRadios.TryGetValue(cfg.WebSkinName ?? "snow-night", out rb)) rb.IsChecked = true;
            if (_weightRadios.TryGetValue((cfg.FontWeight > 0 ? cfg.FontWeight : 500).ToString(), out rb)) rb.IsChecked = true;
            if (_paletteRadios.TryGetValue(cfg.UseCustomColors ? (cfg.Theme ?? "Ice") : "Skin", out rb))
            {
                rb.IsChecked = true;
            }
            else
            {
                foreach (var palRb in _paletteRadios.Values) palRb.IsChecked = false;
            }
            if (_animRadios.TryGetValue(cfg.AnimStyle ?? "RiseFade", out rb)) rb.IsChecked = true;
            if (_motionSpeedRadios.TryGetValue(cfg.MotionSpeed ?? "Normal", out rb)) rb.IsChecked = true;
            if (_layoutRadios.TryGetValue(cfg.LyricLayout ?? "Dual", out rb)) rb.IsChecked = true;
            if (_displayModeRadios.TryGetValue(string.IsNullOrEmpty(cfg.DisplayMode) ? "Stage" : cfg.DisplayMode, out rb)) rb.IsChecked = true;
            else if (_displayModeRadios.TryGetValue("Stage", out rb)) rb.IsChecked = true;
            if (_alignRadios.TryGetValue(cfg.TextAlign ?? "Center", out rb)) rb.IsChecked = true;
            if (_shadowRadios.TryGetValue(cfg.TextShadowStyle ?? "Soft", out rb)) rb.IsChecked = true;
            if (_sourceRadios.TryGetValue(cfg.PreferredSource ?? "Kugou", out rb)) rb.IsChecked = true;

            bool wallOn = !string.Equals(cfg.WallpaperAdaptMode ?? "Off", "Off", StringComparison.OrdinalIgnoreCase);
            if (wallOn) _lastNonOffAdaptMode = cfg.WallpaperAdaptMode;
            if (_chkWallModule != null) _chkWallModule.IsChecked = wallOn;
            if (_setWallModuleExpanded != null) _setWallModuleExpanded(wallOn);
            if (_adaptRadios.TryGetValue(wallOn ? (cfg.WallpaperAdaptMode ?? "FullHarmony") : _lastNonOffAdaptMode, out rb))
                rb.IsChecked = true;
            if (_chkAmbientHalo != null) _chkAmbientHalo.IsChecked = cfg.AmbientHalo;
            if (_lblBackdropStatus != null) _lblBackdropStatus.Text = _host.BackdropStatusSummary;

            bool has3d = Math.Abs(cfg.TiltY) > 0.1 || Math.Abs(cfg.TiltX) > 0.1 || Math.Abs(cfg.TiltZ) > 0.1;
            if (_chk3dModule != null) _chk3dModule.IsChecked = has3d;
            if (_set3dModuleExpanded != null) _set3dModuleExpanded(has3d);

            if (_chkParticlesModule != null) _chkParticlesModule.IsChecked = cfg.EnableParticles;
            if (_setParticlesModuleExpanded != null) _setParticlesModuleExpanded(cfg.EnableParticles);
            RadioButton rbPart;
            if (_particleStyleRadios.TryGetValue(cfg.ParticleStyle ?? "Snow", out rbPart)) rbPart.IsChecked = true;
            else if (_particleStyleRadios.TryGetValue("Snow", out rbPart)) rbPart.IsChecked = true;

            _lastHexOn = cfg.CustomOnColor ?? "";
            _lastHexOnEnd = cfg.CustomOnEndColor ?? "";
            _lastHexGlow = cfg.CustomGlowColor ?? "";
            if (_txtHexOn != null) _txtHexOn.Text = _lastHexOn;
            if (_txtHexOnEnd != null) _txtHexOnEnd.Text = _lastHexOnEnd;
            if (_txtHexGlow != null) _txtHexGlow.Text = _lastHexGlow;
            if (_chkGradient != null) _chkGradient.IsChecked = cfg.UseGradientColor;
            UpdateAdvCustomBadge();
            if (_lblActiveFontBadge != null)
            {
                if (string.IsNullOrEmpty(cfg.CustomFontFile))
                {
                    string fam = cfg.FontFamily ?? "Noto Serif SC";
                    bool hasCjk = IsSystemFontSupportingCjk(fam);
                    _lblActiveFontBadge.Text = hasCjk ? ("当前：" + fam) : ("当前：" + fam + "（仅拉丁）");
                }
                else
                {
                    _lblActiveFontBadge.Text = "外部字体：" + (cfg.FontFamily ?? cfg.CustomFontFile);
                }
            }
            if (_host != null && !_host.BackdropHasSample)
                _host.TriggerBackdropSampleAsync(true);
            RebuildPresetPills();
            RebuildSkinPills();
            RebuildFontPills();

            if (_chkLock != null) _chkLock.IsChecked = cfg.Locked;
            if (_chkHoverFadeLocked != null) _chkHoverFadeLocked.IsChecked = cfg.HoverFadeWhenLocked;
            if (_txtFullscreenWhitelist != null && !_txtFullscreenWhitelist.IsFocused)
                _txtFullscreenWhitelist.Text = cfg.FullscreenWhitelist ?? "";
            if (_chkAutoPresetLuma != null) _chkAutoPresetLuma.IsChecked = cfg.AutoSwitchPresetByLuma;
            RefreshLumaPresetCombos();
            if (_chkTopmost != null) _chkTopmost.IsChecked = cfg.Topmost;
            if (_chkAntiWinD != null) _chkAntiWinD.IsChecked = cfg.PreventWinDHide;
            if (_chkFullscreenYield != null) _chkFullscreenYield.IsChecked = cfg.AutoHideFullscreen;
            if (_chkStartup != null) _chkStartup.IsChecked = _host.IsStartupEnabled();

            if (_chkAudioReactive != null) _chkAudioReactive.IsChecked = cfg.EnableAudioReactive;
            if (_chkSweep != null) _chkSweep.IsChecked = cfg.KaraokeSweep;
            if (_chkWordLift != null) _chkWordLift.IsChecked = cfg.EnableWordLift;
            if (_chkPrev != null) _chkPrev.IsChecked = cfg.ShowPrevLine;
            if (_chkNext != null) _chkNext.IsChecked = cfg.ShowNextLine;
            if (_chkTrans != null) _chkTrans.IsChecked = cfg.ShowTranslation;
            if (_chkRomaji != null) _chkRomaji.IsChecked = cfg.ShowRomaji;
            if (_chkMeta != null) _chkMeta.IsChecked = cfg.ShowMeta;
            if (_chkAutoHide != null) _chkAutoHide.IsChecked = cfg.AutoHideOnPause;
            if (_chkShowCoverArt != null) _chkShowCoverArt.IsChecked = cfg.ShowCoverArt;
            if (_chkCoverVinyl != null) _chkCoverVinyl.IsChecked = !string.Equals(cfg.CoverStyle, "Rounded", StringComparison.OrdinalIgnoreCase);
            if (_chkSpectrumBar != null) _chkSpectrumBar.IsChecked = cfg.EnableSpectrumBar;
            if (_chkShowProgressLine != null) _chkShowProgressLine.IsChecked = cfg.ShowProgressLine;
            if (_chkDuetLayout != null) _chkDuetLayout.IsChecked = cfg.EnableDuetLayout;
            if (_chkPlayerUiSync != null) _chkPlayerUiSync.IsChecked = cfg.EnablePlayerUiSync;

            UpdateSceneVisuals();
            UpdateSummaryAside();
            UpdateLivePreview();
            RefreshLiveStatus();
            RefreshCacheInfo();
            RefreshHotkeyRows();
            RefreshFoliaCard();
            UpdateManualSearchButtonState();
            UpdateRecommendedCardStates();
            _suppressEvents = false;
        }

        private void RefreshLiveStatus()
        {
            if (!IsVisible) return;
            string npText = _host.GetNowPlayingDisplay();
            string srcBadge = _host.GetLyricSourceBadge();
            _lblNowPlaying.Text = npText;
            _lblNowPlaying.ToolTip = npText;
            _lblSourceBadge.Text = srcBadge;
            _lblSourceBadge.ToolTip = srcBadge;
            if (_lblLiveTimer != null) _lblLiveTimer.Text = _host.GetCurrentTimeDisplay();
            if (_runOffsetVal != null) _runOffsetVal.Text = string.Format("{0:+0.0;-0.0;0.0}", _host.GetTimeOffset());
            if (_lblSyncModeBadge != null) _lblSyncModeBadge.Text = _host.GetSyncModeDisplay();
            UpdateSceneVisuals();

            if (_btnRefetch != null) _btnRefetch.IsEnabled = _host.HasActiveSong();
            UpdateManualSearchButtonState();
            bool lockDiff = _chkLock != null && _chkLock.IsChecked != _host.Config.Locked;
            bool fontDiff = _sldFontSize != null && Math.Abs(_sldFontSize.Value - _host.Config.FontSize) >= 0.5;
            if (lockDiff || fontDiff)
            {
                _suppressEvents = true;
                if (lockDiff) _chkLock.IsChecked = _host.Config.Locked;
                if (fontDiff)
                {
                    _sldFontSize.Value = _host.Config.FontSize;
                    _runFontSizeVal.Text = Math.Round(_host.Config.FontSize).ToString();
                    UpdateLivePreview();
                }
                _suppressEvents = false;
            }
            if (_activeTab == "Lyrics") UpdateLyricSyncPicker();
            if (_activeTab == "System")
            {
                RefreshFoliaCard();
                if (_lblHealthSummary != null) _lblHealthSummary.Text = _host.GetRuntimeHealthSummary();
            }
            UpdateSummaryAside();
        }

        private void BuildLayout()
        {
            var rootGrid = new Grid { Margin = new Thickness(20, 18, 20, 16) };
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(206) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(246) });

            // ==================== Column 0: Left Navigation Rail ====================
            var sideDock = new DockPanel();

            var brandRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 2, 0, 22)
            };
            string asmDirBrand = IOPath.GetDirectoryName(typeof(SettingsWindow).Assembly.Location);
            string brandPngPath = IOPath.Combine(asmDirBrand ?? AppDomain.CurrentDomain.BaseDirectory, "SnowLyrics.png");
            if (File.Exists(brandPngPath))
            {
                var biBrand = new BitmapImage();
                biBrand.BeginInit();
                biBrand.UriSource = new Uri(brandPngPath, UriKind.Absolute);
                biBrand.CacheOption = BitmapCacheOption.OnLoad;
                biBrand.DecodePixelWidth = 68;
                biBrand.EndInit();
                biBrand.Freeze();
                var brandImg = new Image
                {
                    Source = biBrand,
                    Width = 34,
                    Height = 34,
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Stretch = Stretch.Uniform
                };
                RenderOptions.SetBitmapScalingMode(brandImg, BitmapScalingMode.HighQuality);
                brandRow.Children.Add(brandImg);
            }
            else
            {
                var brandMark = new Border
                {
                    Width = 34,
                    Height = 34,
                    CornerRadius = new CornerRadius(10),
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                brandMark.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                brandMark.Child = MakeVectorIcon("brand", 19, "OnAccentBrush", 1.75);
                brandRow.Children.Add(brandMark);
            }

            var brandStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var lblBrand = new TextBlock
            {
                Text = "SnowLyrics",
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold
            };
            lblBrand.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            var lblVer = new TextBlock
            {
                Text = "模块化设置 · v" + SnowLyricsWindow.AppVersion,
                FontSize = 11.5,
                Margin = new Thickness(0, 1, 0, 0)
            };
            lblVer.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            brandStack.Children.Add(lblBrand);
            brandStack.Children.Add(lblVer);
            brandRow.Children.Add(brandStack);
            DockPanel.SetDock(brandRow, Dock.Top);
            sideDock.Children.Add(brandRow);

            var footCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 14, 0, 0)
            };
            footCard.SetResourceReference(Border.BackgroundProperty, "RailFootBrush");
            footCard.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            var footStack = new StackPanel();
            var footTitle = new TextBlock
            {
                Text = "实时同步生效",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            };
            footTitle.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            var footDesc = new TextBlock
            {
                Text = "功能按独立模块拆分，带总开关的进阶积木关闭即自动收起，所有改动实时生效。",
                FontSize = 11,
                LineHeight = 16.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            footDesc.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            footStack.Children.Add(footTitle);
            footStack.Children.Add(footDesc);

            var btnToggle = new Button
            {
                Content = "显示 / 隐藏歌词",
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(10, 6, 10, 6)
            };
            btnToggle.Click += (s, e) => _host.ToggleVisibility();
            footStack.Children.Add(btnToggle);

            var btnExit = new Button
            {
                Content = "退出程序",
                Style = (Style)FindResource("DangerButtonStyle")
            };
            btnExit.Click += (s, e) => _host.ExitApplication();
            footStack.Children.Add(btnExit);
            footCard.Child = footStack;
            DockPanel.SetDock(footCard, Dock.Bottom);
            sideDock.Children.Add(footCard);

            var navStack = new StackPanel();
            var navGroupLbl = new TextBlock
            {
                Text = "功能模块",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(10, 0, 0, 8)
            };
            navGroupLbl.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            navStack.Children.Add(navGroupLbl);
            navStack.Children.Add(MakeNavButton("Presets", "presets", "预设工坊"));
            navStack.Children.Add(MakeNavButton("Appearance", "style", "外观与排版"));
            navStack.Children.Add(MakeNavButton("Scene", "scene", "壁纸与空间"));
            navStack.Children.Add(MakeNavButton("Lyrics", "lyrics", "歌词与动效"));
            navStack.Children.Add(MakeNavButton("System", "system", "系统与维护"));
            sideDock.Children.Add(navStack);

            Grid.SetColumn(sideDock, 0);
            rootGrid.Children.Add(sideDock);

            // ==================== Column 2: Center Main Column ====================
            var centerDock = new DockPanel();

            var topGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleBlock = new StackPanel();
            _lblPageTitle = new TextBlock
            {
                Text = "预设工坊",
                FontSize = 21,
                FontWeight = FontWeights.SemiBold
            };
            _lblPageTitle.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            _lblPageSub = new TextBlock
            {
                Text = _tabSubs["Presets"],
                FontSize = 12,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _lblPageSub.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            titleBlock.Children.Add(_lblPageTitle);
            titleBlock.Children.Add(_lblPageSub);
            Grid.SetColumn(titleBlock, 0);
            topGrid.Children.Add(titleBlock);

            var npCard = new Border
            {
                CornerRadius = new CornerRadius(999),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 8, 5),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                MaxWidth = 330
            };
            npCard.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            npCard.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var npRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var greenDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            greenDot.SetResourceReference(Ellipse.FillProperty, "SuccessBrush");
            npRow.Children.Add(greenDot);

            _lblNowPlaying = new TextBlock
            {
                Text = "已与本地配置同步",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                MaxWidth = 150,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            _lblNowPlaying.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            npRow.Children.Add(_lblNowPlaying);

            var badge = new Border
            {
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            _lblSourceBadge = new TextBlock
            {
                Text = "待机中",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                MaxWidth = 118,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _lblSourceBadge.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            badge.Child = _lblSourceBadge;
            npRow.Children.Add(badge);

            npCard.Child = npRow;
            Grid.SetColumn(npCard, 1);
            topGrid.Children.Add(npCard);

            DockPanel.SetDock(topGrid, Dock.Top);
            centerDock.Children.Add(topGrid);

            var pageHost = new Grid();
            _pages["Presets"] = WrapInPageScroll("Presets", BuildPresetsPage());
            _pages["Appearance"] = BuildAppearancePage();
            _pages["Scene"] = WrapInPageScroll("Scene", BuildScenePage());
            _pages["Lyrics"] = WrapInPageScroll("Lyrics", BuildLyricsPage());
            _pages["System"] = WrapInPageScroll("System", BuildSystemPage());

            foreach (var p in _pages.Values)
            {
                p.Visibility = Visibility.Collapsed;
                p.RenderTransform = new TranslateTransform(0, 0);
                pageHost.Children.Add(p);
            }
            centerDock.Children.Add(pageHost);

            Grid.SetColumn(centerDock, 2);
            rootGrid.Children.Add(centerDock);

            // ==================== Column 4: Right Live Summary Aside ====================
            var asideCard = BuildSummaryAside();
            Grid.SetColumn(asideCard, 4);
            rootGrid.Children.Add(asideCard);

            Content = rootGrid;
        }

        private Grid BuildSummaryAside()
        {
            var aside = new Border
            {
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1, 1, 1, 1.5),
                Padding = new Thickness(18, 16, 18, 16),
                VerticalAlignment = VerticalAlignment.Top
            };
            aside.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            aside.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var st = new StackPanel();

            var hdr = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hTitle = new TextBlock { Text = "模块总览", FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            hTitle.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            Grid.SetColumn(hTitle, 0);
            hdr.Children.Add(hTitle);

            var syncPill = new Border { CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 2, 8, 2) };
            syncPill.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            var syncTxt = new TextBlock { Text = "已同步", FontSize = 11, FontWeight = FontWeights.SemiBold };
            syncTxt.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            syncPill.Child = syncTxt;
            Grid.SetColumn(syncPill, 1);
            hdr.Children.Add(syncPill);
            st.Children.Add(hdr);

            var modLbl = new TextBlock { Text = "已启用积木", FontSize = 11, Margin = new Thickness(0, 0, 0, 6) };
            modLbl.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            st.Children.Add(modLbl);

            _activeModuleWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            st.Children.Add(_activeModuleWrap);

            st.Children.Add(MakeRowDivider());
            st.Children.Add(MakeSummaryRow("外观与字号", "Appearance", out _sumSkinFont));
            st.Children.Add(MakeRowDivider());
            st.Children.Add(MakeSummaryRow("壁纸与 3D 空间", "Scene", out _sumScene));
            st.Children.Add(MakeRowDivider());
            st.Children.Add(MakeSummaryRow("动效与布局", "Lyrics", out _sumAnimLayout));
            st.Children.Add(MakeRowDivider());
            st.Children.Add(MakeSummaryRow("优先歌词源", "Lyrics", out _sumSource));
            st.Children.Add(MakeRowDivider());
            st.Children.Add(MakeSummaryRow("系统与穿透", "System", out _sumSystem));
            st.Children.Add(MakeRowDivider());

            var foot = new TextBlock
            {
                Text = "点击任意模块标签或摘要行，可直达对应独立设置页面。",
                FontSize = 11,
                LineHeight = 17,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 10, 2, 0)
            };
            foot.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            st.Children.Add(foot);

            aside.Child = st;
            var asideHost = new Grid { VerticalAlignment = VerticalAlignment.Top };
            asideHost.Children.Add(aside);
            return asideHost;
        }

        private Border MakeSummaryRow(string label, string targetTab, out TextBlock valTb)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 8, 6, 8),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            var sp = new StackPanel();
            var lbl = new TextBlock { Text = label, FontSize = 11.5 };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            valTb = new TextBlock
            {
                Text = "—",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 0)
            };
            valTb.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            sp.Children.Add(lbl);
            sp.Children.Add(valTb);
            row.Child = sp;
            row.MouseEnter += (s, e) => row.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (s, e) => SwitchTab(targetTab, true);
            return row;
        }

        private void AddModuleTag(string text, string targetTab, bool active)
        {
            var tag = new Border
            {
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 5, 5),
                Cursor = Cursors.Hand
            };
            tag.SetResourceReference(Border.BackgroundProperty, active ? "AccentSoftBrush" : "Paper2Brush");
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, active ? "AccentBrush" : "Ink3Brush");
            tag.Child = tb;
            tag.MouseLeftButtonUp += (s, e) => SwitchTab(targetTab, true);
            _activeModuleWrap.Children.Add(tag);
        }

        private void UpdateSummaryAside()
        {
            if (_host == null || _host.Config == null || _sumSkinFont == null) return;
            var cfg = _host.Config;
            string skin = cfg.WebSkinName ?? "snow-night";
            _sumSkinFont.Text = string.Format("{0} · {1}px", skin, Math.Round(cfg.FontSize));

            bool wallOn = !string.Equals(cfg.WallpaperAdaptMode ?? "Off", "Off", StringComparison.OrdinalIgnoreCase);
            bool has3d = Math.Abs(cfg.TiltY) > 0.1 || Math.Abs(cfg.TiltX) > 0.1 || Math.Abs(cfg.TiltZ) > 0.1;
            string wallLabel = wallOn ? (string.Equals(cfg.WallpaperAdaptMode, "FullHarmony", StringComparison.OrdinalIgnoreCase) ? "取色融合" : "明暗自适应") : "自适应关";
            _sumScene.Text = wallLabel + (has3d ? string.Format(" · 3D ({0:+0;-0;0}°)", (int)Math.Round(cfg.TiltY)) : " · 平面 0°");

            string anim = cfg.AnimStyle ?? "FoliaSpring";
            string layout = cfg.LyricLayout == "Single"
                ? "单行"
                : (cfg.LyricLayout == "Triple"
                    ? "三行"
                    : (string.Equals(cfg.LyricLayout, "Vertical", StringComparison.OrdinalIgnoreCase) ? "竖排诗词" : "双行"));
            _sumAnimLayout.Text = anim + " · " + layout;

            string src = cfg.PreferredSource ?? "Folia";
            _sumSource.Text = src == "Folia" ? "Folia 直连优先" : (src == "Kugou" ? "酷狗逐字 KRC" : (src == "QQMusic" ? "QQ 音乐优先" : (src == "NetEase" ? "网易云歌词" : "LRCLIB")));

            _sumSystem.Text = (cfg.Locked ? "已锁定穿透" : "已解锁可拖") + " · " + (cfg.Topmost ? "置顶开" : "置顶关");

            if (_activeModuleWrap != null)
            {
                _activeModuleWrap.Children.Clear();
                if (wallOn) AddModuleTag("壁纸适配", "Scene", true);
                if (cfg.AmbientHalo) AddModuleTag("柔光底托", "Scene", true);
                if (has3d) AddModuleTag("3D 透视", "Scene", true);
                if (cfg.EnableParticles) AddModuleTag("飘雪粒子", "Scene", true);
                if (cfg.EnableAudioReactive) AddModuleTag("节拍跳动", "Lyrics", true);
                if (cfg.EnableWordLift) AddModuleTag("逐字抬升", "Lyrics", true);
                if (cfg.ShowCoverArt) AddModuleTag(string.Equals(cfg.CoverStyle, "Rounded", StringComparison.OrdinalIgnoreCase) ? "迷你封面" : "黑胶封面", "Lyrics", true);
                if (cfg.EnableSpectrumBar) AddModuleTag("流光频谱", "Lyrics", true);
                if (_activeModuleWrap.Children.Count == 0)
                    AddModuleTag("纯享极简", "Presets", false);
            }
        }

        private ScrollViewer WrapInPageScroll(string key, UIElement content)
        {
            var sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 6, 0),
                Content = content
            };
            _pageScrolls[key] = sv;
            return sv;
        }

        private static string GetVectorPathData(string iconKey)
        {
            switch (iconKey)
            {
                case "brand":
                    return "M12,2.5 L12,21.5 M3.8,7.2 L20.2,16.8 M20.2,7.2 L3.8,16.8 M10,4.5 L12,6.5 L14,4.5 M10,19.5 L12,17.5 L14,19.5";
                case "presets":
                    return "M12,3 L14.1,9.2 L20.5,11.3 L14.1,13.4 L12,19.6 L9.9,13.4 L3.5,11.3 L9.9,9.2 Z M18.5,3.5 L19.2,5.3 L21,6 L19.2,6.7 L18.5,8.5 L17.8,6.7 L16,6 L17.8,5.3 Z";
                case "style":
                case "palette":
                    return "M12,3 C7,3 3,6.8 3,11.5 C3,15.4 6.1,18.2 9.4,18.2 C10.6,18.2 11.2,19 10.9,20.1 C10.7,20.8 11.2,21.2 12.1,21.2 C17.1,21.2 21,17.1 21,11.8 C21,6.9 17,3 12,3 Z M7.5,10 A1,1 0 1,1 7.6,10 M11,7.3 A1,1 0 1,1 11.1,7.3 M15.4,8.6 A1,1 0 1,1 15.5,8.6";
                case "scene":
                case "eyedropper":
                    return "M3.5,16.5 L8.5,10.5 L13,15 L16.2,11.2 L20.5,16.5 Z M3,5.5 L21,5.5 L21,18.5 L3,18.5 Z M7.5,9 A1.2,1.2 0 1,1 7.6,9";
                case "lyrics":
                case "wave":
                    return "M9.5,17.5 A2.2,2.2 0 1,1 5.1,17.5 A2.2,2.2 0 1,1 9.5,17.5 M18.5,15.5 A2.2,2.2 0 1,1 14.1,15.5 A2.2,2.2 0 1,1 18.5,15.5 M9.5,17.5 L9.5,5.5 L18.5,3.8 L18.5,15.5";
                case "system":
                case "shield":
                    return "M12,2.8 L19.2,5.8 L19.2,11.5 C19.2,16.2 16,19.6 12,21.2 C8,19.6 4.8,16.2 4.8,11.5 L4.8,5.8 Z M9.2,12 L11.2,14 L15.2,9.8";
                case "font":
                    return "M4.5,19 L10.2,5 L11.8,5 L17.5,19 M6.6,14.2 L15.4,14.2 M18.5,18.8 L21.5,18.8";
                case "sliders":
                    return "M4,7 L20,7 M4,12 L20,12 M4,17 L20,17 M9,4.5 L9,9.5 M15,9.5 L15,14.5 M11,14.5 L11,19.5";
                case "cube3d":
                    return "M12,2.8 L20,7.2 L20,16.8 L12,21.2 L4,16.8 L4,7.2 Z M12,12 L20,7.2 M12,12 L4,7.2 M12,12 L12,21.2";
                case "snowflake":
                    return "M12,2.5 L12,21.5 M3.8,7.2 L20.2,16.8 M20.2,7.2 L3.8,16.8 M9.5,4.2 L12,6.2 L14.5,4.2 M9.5,19.8 L12,17.8 L14.5,19.8";
                case "layout":
                    return "M3.5,4.5 L20.5,4.5 L20.5,19.5 L3.5,19.5 Z M3.5,10 L20.5,10 M10.5,10 L10.5,19.5";
                case "clock":
                    return "M12,3.2 A8.8,8.8 0 1,1 11.9,3.2 Z M12,7.2 L12,12.2 L15.6,14.2";
                case "search":
                    return "M10.5,3.8 A6.7,6.7 0 1,1 10.4,3.8 Z M15.6,15.6 L20.4,20.4";
                case "keyboard":
                    return "M2.8,6.5 L21.2,6.5 L21.2,17.5 L2.8,17.5 Z M6.2,10.2 L7.8,10.2 M10.4,10.2 L12,10.2 M14.6,10.2 L16.2,10.2 M7.2,14 L16.8,14";
                case "database":
                    return "M5,6.5 C5,4.8 8.1,3.6 12,3.6 C15.9,3.6 19,4.8 19,6.5 C19,8.2 15.9,9.4 12,9.4 C8.1,9.4 5,8.2 5,6.5 Z M5,6.5 L5,17.5 C5,19.2 8.1,20.4 12,20.4 C15.9,20.4 19,19.2 19,17.5 L19,6.5 M5,12 C5,13.7 8.1,14.9 12,14.9 C15.9,14.9 19,13.7 19,12";
                case "sun":
                    return "M12,7.2 A4.8,4.8 0 1,1 11.9,7.2 Z M12,2.2 L12,4.4 M12,19.6 L12,21.8 M2.2,12 L4.4,12 M19.6,12 L21.8,12 M5.1,5.1 L6.6,6.6 M17.4,17.4 L18.9,18.9 M18.9,5.1 L17.4,6.6 M6.6,17.4 L5.1,18.9";
                case "moon":
                    return "M19.5,14.2 A7.8,7.8 0 0,1 9.8,4.5 A8.2,8.2 0 1,0 19.5,14.2 Z";
                case "layers":
                default:
                    return "M12,3.5 L20.5,8 L12,12.5 L3.5,8 Z M3.5,12.2 L12,16.7 L20.5,12.2 M3.5,16.2 L12,20.7 L20.5,16.2";
            }
        }

        private UIElement MakeVectorIcon(string iconKey, double size, string brushResourceKey, double strokeThickness = 1.65)
        {
            var p = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(GetVectorPathData(iconKey)),
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                StrokeThickness = strokeThickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            p.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, brushResourceKey);
            return p;
        }

        private Button MakeNavButton(string key, string iconKey, string label)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var numBadge = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            numBadge.SetResourceReference(Border.BackgroundProperty, "Paper3Brush");
            var ico = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(GetVectorPathData(iconKey)),
                Width = 12.5,
                Height = 12.5,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.75,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            ico.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, "Ink2Brush");
            numBadge.Child = ico;
            row.Children.Add(numBadge);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });

            _navNumBadges[key] = numBadge;
            _navIcons[key] = ico;

            var btn = new Button
            {
                Content = row,
                Style = (Style)FindResource("NavButtonStyle")
            };
            btn.Click += (s, e) => SwitchTab(key, true);
            _navButtons[key] = btn;
            return btn;
        }

        private void SwitchTab(string key, bool animate)
        {
            if (_activeTab == key) return;
            _activeTab = key;
            ScrollViewer sv;
            if (_pageScrolls.TryGetValue(key, out sv) && sv != null) sv.ScrollToTop();
            else if (_mainPageScroll != null) _mainPageScroll.ScrollToTop();

            string title;
            if (_tabTitles.TryGetValue(key, out title)) _lblPageTitle.Text = title;
            string sub;
            if (_lblPageSub != null && _tabSubs.TryGetValue(key, out sub)) _lblPageSub.Text = sub;

            foreach (var nk in _navNumBadges.Keys)
            {
                bool active = nk == key;
                _navNumBadges[nk].SetResourceReference(Border.BackgroundProperty, active ? "PreviewPillBgBrush" : "Paper3Brush");
                System.Windows.Shapes.Path ico;
                if (_navIcons.TryGetValue(nk, out ico) && ico != null)
                    ico.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, active ? "OnAccentBrush" : "Ink2Brush");
            }

            foreach (var kv in _pages)
            {
                bool show = kv.Key == key;
                kv.Value.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show && animate)
                {
                    var fade = new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(180))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    kv.Value.BeginAnimation(OpacityProperty, fade);

                    var tr = kv.Value.RenderTransform as TranslateTransform;
                    if (tr != null)
                    {
                        var slide = new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(180))
                        {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                        };
                        tr.BeginAnimation(TranslateTransform.YProperty, slide);
                    }
                }
            }

            foreach (var kv in _navButtons)
                kv.Value.Tag = (kv.Key == key) ? "Active" : null;

            if (key == "System")
            {
                RefreshCacheInfo();
                RefreshFoliaCard();
                RefreshSilentUpdateStatus();
            }
            if (key == "Lyrics") UpdateLyricSyncPicker();
        }

        public void OpenLyricsSearch()
        {
            SwitchTab("Lyrics", true);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ScrollViewer sv;
                if (_pageScrolls.TryGetValue("Lyrics", out sv) && sv != null)
                    sv.ScrollToBottom();
                if (_txtManualSearch != null)
                {
                    if (string.IsNullOrWhiteSpace(_txtManualSearch.Text))
                    {
                        string seed = _host.GetActiveSearchSeed();
                        if (!string.IsNullOrEmpty(seed))
                            _txtManualSearch.Text = seed;
                    }
                    _txtManualSearch.Focus();
                    _txtManualSearch.SelectAll();
                }
                if (_host.HasActiveSong() && !_isSearching)
                    ExecuteManualSearch();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private Grid MakeSectionCard(string title, string subtitle, UIElement body, UIElement headerRight = null, bool collapsible = false, bool defaultExpanded = true, string iconKey = null)
        {
            var cardWrap = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            var card = new Border
            {
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1, 1, 1, 1.5),
                Padding = new Thickness(20, 16, 20, 16)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var st = new StackPanel();
            bool isExpanded = !collapsible || defaultExpanded;

            var hdrGrid = new Grid
            {
                Margin = new Thickness(0, 0, 0, isExpanded ? 14 : 0),
                Background = Brushes.Transparent,
                Cursor = collapsible ? Cursors.Hand : Cursors.Arrow
            };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftMeta = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(iconKey))
            {
                var iconBadge = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(9),
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                iconBadge.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                iconBadge.Child = MakeVectorIcon(iconKey, 15.5, "AccentBrush", 1.7);
                leftMeta.Children.Add(iconBadge);
            }
            TextBlock chevron = null;
            if (collapsible)
            {
                chevron = new TextBlock
                {
                    Text = isExpanded ? "▾" : "▸",
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                };
                chevron.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                leftMeta.Children.Add(chevron);
            }
            Grid.SetColumn(leftMeta, 0);
            hdrGrid.Children.Add(leftMeta);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock
            {
                Text = title,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold
            };
            t.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            titleStack.Children.Add(t);

            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                titleStack.Children.Add(sub);
            }
            Grid.SetColumn(titleStack, 1);
            hdrGrid.Children.Add(titleStack);

            if (headerRight != null)
            {
                var rightWrap = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Child = headerRight };
                Grid.SetColumn(rightWrap, 2);
                hdrGrid.Children.Add(rightWrap);
            }

            var bodyHost = new ContentPresenter
            {
                Content = body,
                Visibility = isExpanded ? Visibility.Visible : Visibility.Collapsed
            };

            if (collapsible)
            {
                hdrGrid.MouseLeftButtonUp += (s, e) =>
                {
                    var dep = e.OriginalSource as DependencyObject;
                    if (headerRight != null && dep != null)
                    {
                        var cur = dep;
                        while (cur != null && cur != hdrGrid)
                        {
                            if (cur == headerRight) return;
                            cur = VisualTreeHelper.GetParent(cur);
                        }
                    }
                    isExpanded = !isExpanded;
                    bodyHost.Visibility = isExpanded ? Visibility.Visible : Visibility.Collapsed;
                    hdrGrid.Margin = new Thickness(0, 0, 0, isExpanded ? 14 : 0);
                    if (chevron != null) chevron.Text = isExpanded ? "▾" : "▸";
                };
            }

            st.Children.Add(hdrGrid);
            st.Children.Add(bodyHost);
            card.Child = st;
            cardWrap.Children.Add(card);
            return cardWrap;
        }

        private Grid MakeToggleModuleCard(
            string title,
            string subtitle,
            UIElement body,
            string iconKey,
            bool initialEnabled,
            Action<bool> onToggle,
            out CheckBox toggleOut,
            out Action<bool> setExpandedOut,
            UIElement extraRight = null)
        {
            var cardWrap = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            var card = new Border
            {
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1, 1, 1, 1.5),
                Padding = new Thickness(20, 16, 20, 16)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var st = new StackPanel();
            var hdrGrid = new Grid
            {
                Margin = new Thickness(0, 0, 0, initialEnabled ? 14 : 0),
                Background = Brushes.Transparent
            };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (!string.IsNullOrEmpty(iconKey))
            {
                var iconBadge = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(9),
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                iconBadge.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                iconBadge.Child = MakeVectorIcon(iconKey, 15.5, "AccentBrush", 1.7);
                Grid.SetColumn(iconBadge, 0);
                hdrGrid.Children.Add(iconBadge);
            }

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold };
            t.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            titleStack.Children.Add(t);
            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                titleStack.Children.Add(sub);
            }
            Grid.SetColumn(titleStack, 1);
            hdrGrid.Children.Add(titleStack);

            var rightRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            if (extraRight != null)
            {
                var extraWrap = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Child = extraRight };
                rightRow.Children.Add(extraWrap);
            }
            var chk = new CheckBox
            {
                IsChecked = initialEnabled,
                Style = (Style)FindResource("BlueSwitchStyle"),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "开启 / 关闭此功能模块（关闭后自动折叠）"
            };
            rightRow.Children.Add(chk);
            Grid.SetColumn(rightRow, 2);
            hdrGrid.Children.Add(rightRow);

            var bodyHost = new ContentPresenter
            {
                Content = body,
                Visibility = initialEnabled ? Visibility.Visible : Visibility.Collapsed
            };

            Action<bool> applyExpanded = exp =>
            {
                bodyHost.Visibility = exp ? Visibility.Visible : Visibility.Collapsed;
                hdrGrid.Margin = new Thickness(0, 0, 0, exp ? 14 : 0);
                if (extraRight != null) extraRight.Visibility = exp ? Visibility.Visible : Visibility.Collapsed;
            };
            applyExpanded(initialEnabled);

            chk.Checked += (s, e) =>
            {
                applyExpanded(true);
                if (!_suppressEvents) onToggle(true);
            };
            chk.Unchecked += (s, e) =>
            {
                applyExpanded(false);
                if (!_suppressEvents) onToggle(false);
            };

            toggleOut = chk;
            setExpandedOut = applyExpanded;

            st.Children.Add(hdrGrid);
            st.Children.Add(bodyHost);
            card.Child = st;
            cardWrap.Children.Add(card);
            return cardWrap;
        }

        private Grid MakeFormRow(string label, UIElement control, double bottomMargin = 10)
        {
            var g = new Grid { MinHeight = 36, Margin = new Thickness(0, 0, 0, bottomMargin) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var tb = new TextBlock
            {
                Text = label,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            g.Children.Add(tb);

            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        private void AttachWheelPassThrough(ScrollViewer sv)
        {
            if (sv == null) return;
            sv.PreviewMouseWheel += (s, e) =>
            {
                bool pass = sv.ScrollableHeight <= 0
                    || (e.Delta > 0 && sv.VerticalOffset <= 0.1)
                    || (e.Delta < 0 && sv.VerticalOffset >= sv.ScrollableHeight - 0.1);
                if (pass)
                {
                    e.Handled = true;
                    var ev = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                    {
                        RoutedEvent = UIElement.MouseWheelEvent,
                        Source = sv
                    };
                    var parent = VisualTreeHelper.GetParent(sv) as UIElement;
                    if (parent != null) parent.RaiseEvent(ev);
                }
            };
        }

        private Border MakeCollapsibleSection(string title, string badgeText, FrameworkElement content, bool initiallyOpen, out Border badgePillOut, out TextBlock badgeTextOut)
        {
            var wrap = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 9, 14, 10),
                Margin = new Thickness(0, 4, 0, 0)
            };
            wrap.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            wrap.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var st = new StackPanel();
            var hdr = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var chev = new TextBlock
            {
                Text = initiallyOpen ? "▾" : "▸",
                FontSize = 12,
                Width = 16,
                VerticalAlignment = VerticalAlignment.Center
            };
            chev.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            hdr.Children.Add(chev);

            var lbl = new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            Grid.SetColumn(lbl, 1);
            hdr.Children.Add(lbl);

            var pill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = string.IsNullOrEmpty(badgeText) ? Visibility.Collapsed : Visibility.Visible
            };
            pill.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            var pt = new TextBlock { Text = badgeText ?? "", FontSize = 11, FontWeight = FontWeights.Medium };
            pt.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            pill.Child = pt;
            Grid.SetColumn(pill, 2);
            hdr.Children.Add(pill);
            badgePillOut = pill;
            badgeTextOut = pt;

            content.Visibility = initiallyOpen ? Visibility.Visible : Visibility.Collapsed;
            hdr.MouseLeftButtonDown += (s, e) =>
            {
                bool nextOpen = content.Visibility != Visibility.Visible;
                content.Visibility = nextOpen ? Visibility.Visible : Visibility.Collapsed;
                chev.Text = nextOpen ? "▾" : "▸";
            };

            st.Children.Add(hdr);
            st.Children.Add(content);
            wrap.Child = st;
            return wrap;
        }

        public void ExportTabScreenshots(string outDir)
        {
            try
            {
                Directory.CreateDirectory(outDir);
                string prevTab = string.IsNullOrEmpty(_activeTab) ? "Presets" : _activeTab;
                var visual = Content as Visual;
                if (visual == null) return;

                var dpi = VisualTreeHelper.GetDpi(this);
                foreach (string tab in new[] { "Presets", "Appearance", "Scene", "Lyrics", "System" })
                {
                    SwitchTab(tab, false);
                    UpdateLayout();
                    int pw = Math.Max(1, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
                    int ph = Math.Max(1, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
                    var rtb = new RenderTargetBitmap(pw, ph, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                    rtb.Render(visual);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    string outPath = IOPath.Combine(outDir, "settings-" + tab.ToLowerInvariant() + ".png");
                    using (var fs = File.Create(outPath))
                        enc.Save(fs);
                }

                SwitchTab(prevTab, false);
                UpdateLayout();
            }
            catch { }
        }

        public void RefreshBackdropFromHost()
        {
            UpdateSceneVisuals();
        }

        private static bool IsSystemFontSupportingCjk(string familyName)
        {
            string raw = (familyName ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return true;
            if (raw.IndexOf("Noto", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("YaHei", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("SimSun", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("Kai", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("Song", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("Hei", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            try
            {
                foreach (var sf in Fonts.SystemFontFamilies)
                {
                    bool matched = string.Equals(sf.Source, raw, StringComparison.OrdinalIgnoreCase);
                    if (!matched)
                    {
                        foreach (var v in sf.FamilyNames.Values)
                        {
                            if (string.Equals(v, raw, StringComparison.OrdinalIgnoreCase)) { matched = true; break; }
                        }
                    }
                    if (matched) return CheckFontSupportsCjk(sf);
                }
            }
            catch { }
            return true;
        }

        private Border MakeSegmentedControl(List<Tuple<string, string>> items, string groupName, Dictionary<string, RadioButton> map, Action<string> onSelect, bool applyFontFamily = false, bool allowWrap = false)
        {
            var container = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3)
            };
            container.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            container.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            Panel row;
            if (allowWrap && items.Count == 6)
            {
                row = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Rows = 2 };
            }
            else if (allowWrap)
            {
                row = new WrapPanel();
            }
            else
            {
                row = new StackPanel { Orientation = Orientation.Horizontal };
            }
            foreach (var it in items)
            {
                string key = it.Item2;
                var rb = new RadioButton
                {
                    Content = it.Item1,
                    GroupName = groupName,
                    Style = (Style)FindResource("SegmentedItemStyle")
                };
                if (applyFontFamily) rb.FontFamily = new MediaFontFamily(key);
                rb.Checked += (s, e) => { if (!_suppressEvents) onSelect(key); };
                map[key] = rb;
                row.Children.Add(rb);
            }
            container.Child = row;
            return container;
        }

        private Border MakeKpiTile(string label, string initVal, string unit, string subtext, out TextBlock valueBlock)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 12, 16, 12),
                MinHeight = 88,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            card.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lbl = new TextBlock { Text = label, FontSize = 12 };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            Grid.SetRow(lbl, 0);
            g.Children.Add(lbl);

            var valRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            valueBlock = new TextBlock
            {
                Text = initVal,
                FontFamily = new MediaFontFamily("Consolas"),
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            valueBlock.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            var unitTb = new TextBlock
            {
                Text = unit,
                FontFamily = new MediaFontFamily("Consolas"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 2)
            };
            unitTb.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            valRow.Children.Add(valueBlock);
            valRow.Children.Add(unitTb);
            Grid.SetRow(valRow, 1);
            g.Children.Add(valRow);

            var sub = new TextBlock { Text = subtext, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            Grid.SetRow(sub, 2);
            g.Children.Add(sub);

            card.Child = g;
            return card;
        }

        private StackPanel MakeSectionHeader(string title, string subtitle)
        {
            var st = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var t = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold };
            t.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            st.Children.Add(t);

            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = new TextBlock { Text = subtitle, FontSize = 11.5, LineHeight = 18, Margin = new Thickness(0, 2, 0, 0) };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                st.Children.Add(sub);
            }
            return st;
        }

        private Border MakeRowDivider()
        {
            var div = new Border { Height = 1, Margin = new Thickness(0, 2, 0, 2) };
            div.SetResourceReference(Border.BackgroundProperty, "LineBrush");
            return div;
        }

        private CheckBox MakeSwitchRow(string title, Action<bool> onChange)
        {
            var chk = new CheckBox
            {
                Content = title,
                Style = (Style)FindResource("BlueSwitchStyle"),
                MinHeight = 38
            };
            chk.Checked += (s, e) => { if (!_suppressEvents) onChange(true); };
            chk.Unchecked += (s, e) => { if (!_suppressEvents) onChange(false); };
            return chk;
        }

        private CheckBox MakeFullSwitchRow(string title, string desc, Action<bool> onChange)
        {
            var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.Medium };
            t.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            var d = new TextBlock { Text = desc, FontSize = 11.5, LineHeight = 18, Margin = new Thickness(0, 2, 0, 0) };
            d.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            st.Children.Add(t);
            st.Children.Add(d);

            var chk = new CheckBox
            {
                Content = st,
                Style = (Style)FindResource("BlueSwitchStyle"),
                MinHeight = 52
            };
            chk.Checked += (s, e) => { if (!_suppressEvents) onChange(true); };
            chk.Unchecked += (s, e) => { if (!_suppressEvents) onChange(false); };
            return chk;
        }

        private Grid MakeSliderRow(string label, string unit, double min, double max, double tick, out Slider slider, out Run valRun, Action<double> onChange)
        {
            var g = new Grid { MinHeight = 36, Margin = new Thickness(0, 0, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });

            var tb = new TextBlock
            {
                Text = label,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            g.Children.Add(tb);

            var sld = new Slider
            {
                Minimum = min,
                Maximum = max,
                SmallChange = Math.Max(0.1, tick / 5.0),
                LargeChange = tick,
                IsSnapToTickEnabled = false,
                IsMoveToPointEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 12, 0)
            };
            bool trackDragging = false;
            const double thumbPad = 13.0;
            sld.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (sld.ActualWidth <= 0) return;
                sld.Focus();
                trackDragging = true;
                sld.CaptureMouse();
                double span = Math.Max(1.0, sld.ActualWidth - thumbPad * 2.0);
                double ratio = Math.Max(0.0, Math.Min(1.0, (e.GetPosition(sld).X - thumbPad) / span));
                sld.Value = sld.Minimum + ratio * (sld.Maximum - sld.Minimum);
                e.Handled = true;
            };
            sld.PreviewMouseMove += (s, e) =>
            {
                if (!trackDragging || e.LeftButton != MouseButtonState.Pressed || sld.ActualWidth <= 0) return;
                double span = Math.Max(1.0, sld.ActualWidth - thumbPad * 2.0);
                double ratio = Math.Max(0.0, Math.Min(1.0, (e.GetPosition(sld).X - thumbPad) / span));
                sld.Value = sld.Minimum + ratio * (sld.Maximum - sld.Minimum);
            };
            sld.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (trackDragging)
                {
                    trackDragging = false;
                    sld.ReleaseMouseCapture();
                }
            };
            sld.LostMouseCapture += (s, e) => { trackDragging = false; };
            sld.ValueChanged += (s, e) => { if (!_suppressEvents) onChange(e.NewValue); };
            slider = sld;
            Grid.SetColumn(slider, 1);
            g.Children.Add(slider);

            var valTb = new TextBlock
            {
                FontFamily = new MediaFontFamily("Consolas"),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            valRun = new Run("") { FontWeight = FontWeights.SemiBold };
            valRun.SetResourceReference(Run.ForegroundProperty, "Ink2Brush");
            var unitRun = new Run(unit);
            unitRun.SetResourceReference(Run.ForegroundProperty, "Ink3Brush");
            valTb.Inlines.Add(valRun);
            valTb.Inlines.Add(unitRun);
            Grid.SetColumn(valTb, 2);
            g.Children.Add(valTb);
            return g;
        }

        private Button MakeSyncBtn(string text, Action onClick, bool accent = false)
        {
            var btn = new Button
            {
                Content = text,
                FontSize = 11.5,
                Padding = new Thickness(2, 6, 2, 6),
                Margin = new Thickness(2, 0, 2, 0)
            };
            if (accent) btn.Style = (Style)FindResource("AccentButtonStyle");
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private Grid MakeShortcutRow(string keys, string desc, string scope)
        {
            var g = new Grid { MinHeight = 36 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(156) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var kb = new Border
            {
                BorderThickness = new Thickness(1, 1, 1, 2),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            kb.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            kb.SetResourceReference(Border.BorderBrushProperty, "LineStrongBrush");

            var kt = new TextBlock
            {
                Text = keys,
                FontFamily = new MediaFontFamily("Consolas"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
            kt.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            kb.Child = kt;
            g.Children.Add(kb);

            var tb = new TextBlock
            {
                Text = desc,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);

            var tag = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            tag.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            var tt = new TextBlock { Text = scope, FontSize = 11.5 };
            tt.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            tag.Child = tt;
            Grid.SetColumn(tag, 2);
            g.Children.Add(tag);
            return g;
        }
    }
}
