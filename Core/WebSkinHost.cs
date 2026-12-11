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
        private System.Threading.Tasks.Task<CoreWebView2Environment> CreateWebViewEnvAsync()
        {
            string userDataDir = IOPath.Combine(_baseDir, "webview_data");
            Directory.CreateDirectory(userDataDir);
            var envOpts = new CoreWebView2EnvironmentOptions(
                "--disable-features=msEdgeTranslate,AutofillServerCommunication,OptimizationHints --disable-background-networking --disable-extensions --disable-component-update --disable-sync --disable-gpu-shader-disk-cache --js-flags=--max-old-space-size=48");
            return CoreWebView2Environment.CreateAsync(null, userDataDir, envOpts);
        }

        private async void InitWebSkinAsync()
        {
            if (!_cfg.UseWebSkin || !Directory.Exists(_themesDir)) return;
            if (_webSkinIniting) return;
            if (_overlayForm != null && !_overlayForm.IsDisposed) return;
            _webSkinIniting = true;
            try
            {
                UpdateDpiScale();
                _appliedOverlayTopmost = null;
                _overlayForm = new WebSkinOverlayForm(_cfg.Locked);
                _overlayForm.Text = "SnowLyricsOverlay";
                SyncOverlayGeometry();
                _overlayForm.OnDpiChangedRect = rc =>
                {
                    UpdateDpiScale();
                    if (_compCtrl != null)
                    {
                        if (Math.Abs(_compCtrl.RasterizationScale - _dpiScale) > 0.001)
                            _compCtrl.RasterizationScale = _dpiScale;
                        _compCtrl.Bounds = new System.Drawing.Rectangle(0, 0, _overlayForm.ClientSize.Width, _overlayForm.ClientSize.Height);
                        DCompInterop.Commit(_dcompDev);
                    }
                };
                _overlayForm.Resize += (s, e) =>
                {
                    if (_compCtrl != null)
                    {
                        _compCtrl.Bounds = new System.Drawing.Rectangle(0, 0, _overlayForm.ClientSize.Width, _overlayForm.ClientSize.Height);
                        DCompInterop.Commit(_dcompDev);
                    }
                };
                _overlayForm.LocationChanged += (s, e) =>
                {
                    if (_compCtrl != null)
                    {
                        try { _compCtrl.NotifyParentWindowPositionChanged(); } catch { }
                    }
                };
                _overlayForm.DragEnter += (s, e) =>
                {
                    if (e.Data.GetDataPresent(WinForms.DataFormats.FileDrop))
                        e.Effect = WinForms.DragDropEffects.Copy;
                };
                _overlayForm.DragDrop += (s, e) =>
                {
                    var files = e.Data.GetData(WinForms.DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0) HandleDroppedFile(files[0]);
                };
                _overlayForm.Show();
                Win32Helper.DisableWin11BorderAndShadow(_overlayForm.Handle);
                Win32Helper.SetClickThrough(_overlayForm.Handle, _cfg.Locked);

                object rootVisual = DCompInterop.InitVisualTree(_overlayForm.Handle, out _dcompDev, out _dcompTarget, out _dcompVisual);

                var envTask = _preEnvTask ?? CreateWebViewEnvAsync();
                _preEnvTask = null;
                var env = await envTask;
                _pendingWebEnvMs = _coldStartSw.ElapsedMilliseconds;
                _compCtrl = await env.CreateCoreWebView2CompositionControllerAsync(_overlayForm.Handle);
                _pendingWebCtrlMs = _coldStartSw.ElapsedMilliseconds;
                _compCtrl.DefaultBackgroundColor = System.Drawing.Color.Transparent;
                _compCtrl.BoundsMode = CoreWebView2BoundsMode.UseRawPixels;
                _compCtrl.ShouldDetectMonitorScaleChanges = false;
                _compCtrl.RasterizationScale = _dpiScale;
                _compCtrl.Bounds = new System.Drawing.Rectangle(0, 0, _overlayForm.ClientSize.Width, _overlayForm.ClientSize.Height);
                _compCtrl.RootVisualTarget = rootVisual;
                _compCtrl.IsVisible = true;
                DCompInterop.Commit(_dcompDev);
                _overlayForm.CompCtrl = _compCtrl;

                _webCore = _compCtrl.CoreWebView2;
                _webCore.Settings.AreDefaultContextMenusEnabled = false;
                _webCore.Settings.IsStatusBarEnabled = false;
                _webCore.SetVirtualHostNameToFolderMapping(
                    "snowlyrics.local", _themesDir, CoreWebView2HostResourceAccessKind.Allow);
                try
                {
                    string userFontsDir = IOPath.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Microsoft", "Windows", "Fonts");
                    if (Directory.Exists(userFontsDir))
                    {
                        _webCore.SetVirtualHostNameToFolderMapping(
                            "snowuserfonts.local", userFontsDir, CoreWebView2HostResourceAccessKind.Allow);
                    }
                }
                catch { }

                _webCore.WebMessageReceived += OnWebMessageReceived;
                _webCore.ProcessFailed += OnWebProcessFailed;
                _webCore.NavigationCompleted += OnWebNavigationCompleted;

                NavigateToCurrentWebSkin();
                StartSkinWatcher();
            }
            catch
            {
                FallbackToNativeWpf();
            }
            finally
            {
                _webSkinIniting = false;
            }
        }

        private long _pendingWebEnvMs = 0;
        private long _pendingWebCtrlMs = 0;

        private void OnWebProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs pe)
        {
            if (pe.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                pe.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited ||
                pe.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            {
                Dispatcher.BeginInvoke(new Action(FallbackToNativeWpf));
            }
        }

        private void OnWebNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                _webReady = true;
                _webHovering = false;
                if (_coldStartMs < 0)
                {
                    _coldStartMs = _coldStartSw.ElapsedMilliseconds;
                    try
                    {
                        string metrics = string.Format(
                            "HostVisibleMs={0}{1}WebEnvMs={2}{1}WebCtrlMs={3}{1}ColdStartMs={4}{1}",
                            _hostVisibleMs, Environment.NewLine, _pendingWebEnvMs, _pendingWebCtrlMs, _coldStartMs);
                        File.WriteAllText(IOPath.Combine(_baseDir, "perf-metrics.txt"), metrics);
                    }
                    catch { }
                }
                // Park the WPF controller window off-screen while keeping its HWND alive for global hotkeys & IPC
                _rootBorder.Visibility = Visibility.Collapsed;
                Opacity = 0;
                Width = 1;
                Height = 1;
                Left = -32000;
                Top = -32000;

                _lastPushedWordsLineIdx = -2;
                _webFullSyncNeeded = true;
                _effectiveClickThrough = null;
                if (_cfg.Locked) ApplyLockState(true, false);
                else UpdateDynamicHitPassthrough();
                PushStateToWebSkin(true);
            }
        }

        private void UnhookWebCoreEvents()
        {
            if (_webCore == null) return;
            try
            {
                _webCore.WebMessageReceived -= OnWebMessageReceived;
                _webCore.ProcessFailed -= OnWebProcessFailed;
                _webCore.NavigationCompleted -= OnWebNavigationCompleted;
            }
            catch { }
        }

        private void ReleaseWebCompositionResources()
        {
            UnhookWebCoreEvents();
            if (_overlayForm != null) _overlayForm.CompCtrl = null;
            if (_compCtrl != null)
            {
                try { _compCtrl.RootVisualTarget = null; } catch { }
                try { DCompInterop.Commit(_dcompDev); } catch { }
                try { _compCtrl.Close(); } catch { }
                _compCtrl = null;
            }
            _webCore = null;
            if (_dcompTarget != IntPtr.Zero)
            {
                try { DCompInterop.SetRoot(_dcompTarget, IntPtr.Zero); DCompInterop.Commit(_dcompDev); } catch { }
            }
            DCompInterop.SafeRelease(ref _dcompVisual);
            DCompInterop.SafeRelease(ref _dcompTarget);
            DCompInterop.SafeRelease(ref _dcompDev);
        }

        private void FallbackToNativeWpf()
        {
            _webReady = false;
            ReleaseWebCompositionResources();
            try { if (_overlayForm != null) { _overlayForm.Hide(); _overlayForm.Dispose(); } } catch { }
            _overlayForm = null;
            _appliedOverlayTopmost = null;
            _effectiveClickThrough = null;
            try
            {
                var h = new WindowInteropHelper(this).Handle;
                if (h != IntPtr.Zero)
                {
                    if (_hwndSource != null && _hwndSource.CompositionTarget != null)
                        _hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
                    Win32Helper.EnableFullGlass(h);
                    Win32Helper.DisableWin11BorderAndShadow(h);
                }
                SizeToContent = SizeToContent.Height;
                Left = _cfg.Left;
                Top = _cfg.Top;
                Width = _cfg.Width;
                Opacity = 1.0;
                _rootBorder.Opacity = _isAutoFaded ? 0.0 : _cfg.Opacity;
                _metaText.Text = _curMetaText;
                _prevLyric.Text = _curPrevText;
                _unsungLyric.Text = _curLineText;
                _sungLyric.Text = _curLineText;
                _transLyric.Text = _curTransText;
                _nextLyric.Text = _curNextText;
                _interludePanel.Visibility = _curInInterlude ? Visibility.Visible : Visibility.Collapsed;
                _rootBorder.Visibility = Visibility.Visible;
                ApplyVisualSettings();
                ApplyLockState(_cfg.Locked, false);
            }
            catch { }
        }

        private void NavigateToCurrentWebSkin()
        {
            if (_webCore == null) return;
            string skin = _cfg.WebSkinName ?? "snow-night";
            string idx = IOPath.Combine(_themesDir, skin, "index.html");
            if (!File.Exists(idx))
            {
                var first = GetAvailableWebSkins().FirstOrDefault();
                if (string.IsNullOrEmpty(first)) return;
                skin = first;
                _cfg.WebSkinName = skin;
            }
            string url = "https://snowlyrics.local/" + Uri.EscapeDataString(skin) + "/index.html?t=" + DateTime.UtcNow.Ticks;
            _webCore.Navigate(url);
        }

        private void StartSkinWatcher()
        {
            if (_skinWatcher != null || !Directory.Exists(_themesDir)) return;
            try
            {
                _skinReloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                _skinReloadTimer.Tick += (s, e) =>
                {
                    _skinReloadTimer.Stop();
                    if (_cfg.UseWebSkin && _webCore != null)
                        NavigateToCurrentWebSkin();
                };
                _skinWatcher = new FileSystemWatcher(_themesDir)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                    EnableRaisingEvents = true
                };
                FileSystemEventHandler onChange = (s, e) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_skinReloadTimer != null)
                        {
                            _skinReloadTimer.Stop();
                            _skinReloadTimer.Start();
                        }
                    }));
                };
                _skinWatcher.Changed += onChange;
                _skinWatcher.Created += onChange;
                _skinWatcher.Renamed += (s, e) => onChange(s, e);
            }
            catch { }
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var msg = _webJss.DeserializeObject(e.WebMessageAsJson) as Dictionary<string, object>;
                if (msg == null || !msg.ContainsKey("action")) return;
                string action = Convert.ToString(msg["action"]);
                double val = msg.ContainsKey("value") ? Convert.ToDouble(msg["value"]) : 0;

                if (action == "drag" && (!_cfg.Locked || _tempAltUnlock))
                {
                    if (_overlayForm != null && !_overlayForm.IsDisposed)
                    {
                        if (_compCtrl != null)
                        {
                            try
                            {
                                _compCtrl.SendMouseInput(
                                    CoreWebView2MouseEventKind.LeftButtonUp,
                                    CoreWebView2MouseEventVirtualKeys.None,
                                    0,
                                    new System.Drawing.Point(0, 0));
                            }
                            catch { }
                        }
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (_overlayForm == null || _overlayForm.IsDisposed || (_cfg.Locked && !_tempAltUnlock)) return;
                            Win32Helper.BeginNativeDrag(_overlayForm.Handle);
                            try
                            {
                                var scr = WinForms.Screen.FromHandle(_overlayForm.Handle);
                                int centerX = scr.WorkingArea.Left + scr.WorkingArea.Width / 2;
                                int winCenterX = _overlayForm.Left + _overlayForm.Width / 2;
                                if (Math.Abs(winCenterX - centerX) <= 18)
                                {
                                    _overlayForm.Left = centerX - _overlayForm.Width / 2;
                                    ShowToast("已磁吸至屏幕水平居中");
                                }
                            }
                            catch { }
                            UpdateDpiScale();
                            _cfg.Left = Math.Round(_overlayForm.Left / _dpiScale);
                            _cfg.Top = Math.Round(_overlayForm.Top / _dpiScale);
                            if (_compCtrl != null)
                            {
                                try { _compCtrl.NotifyParentWindowPositionChanged(); } catch { }
                            }
                            SaveConfig();
                            UpdateDynamicHitPassthrough();
                        }));
                    }
                }
                else if (action == "wheel" && (!_cfg.Locked || _tempAltUnlock))
                {
                    _cfg.FontSize = Math.Max(16, Math.Min(88, _cfg.FontSize + val));
                    ApplyVisualSettings();
                    PushStateToWebSkin(true);
                    if (_settingsWin != null) _settingsWin.SyncFromHost();
                    SaveConfig();
                }
                else if (action == "stageBounds" || action == "resizeHeight")
                {
                    if (msg.ContainsKey("left")) _stageLeft = Convert.ToDouble(msg["left"]);
                    if (msg.ContainsKey("top")) _stageTop = Convert.ToDouble(msg["top"]);
                    if (msg.ContainsKey("right")) _stageRight = Convert.ToDouble(msg["right"]);
                    if (msg.ContainsKey("bottom")) _stageBottom = Convert.ToDouble(msg["bottom"]);
                    if (msg.ContainsKey("left")) _hasStageBounds = true;
                    _targetDipHeight = Math.Max(52, Math.Min(560, Math.Ceiling(val)));
                    SyncOverlayGeometry();
                }
                else if (action == "offset") AdjustOffset(val);
                else if (action == "reset") ResetTimerToZero();
                else if (action == "clearOffset") ResetOffsetOnlyPublic();
                else if (action == "mediaPrev") TriggerMediaControlAsync("prev");
                else if (action == "mediaPlayPause") TriggerMediaControlAsync("playPause");
                else if (action == "mediaNext") TriggerMediaControlAsync("next");
                else if (action == "mediaFavorite") TriggerMediaControlAsync("favorite");
                else if (action == "cycleDisplayMode") CycleDisplayMode();
                else if (action == "cycleShadow3d")
                {
                    string[] order = new string[] { "Float", "Extrude", "Floor", "Mirror", "Chroma", "Off" };
                    string[] labels = new string[] { "悬浮投射", "立体浮雕", "斜投长影", "柔光倒影", "光学色散", "关闭" };
                    string curS = NormalizeShadow3dStyle(_cfg.Shadow3dStyle);
                    int idxS = Array.FindIndex(order, x => string.Equals(x, curS, StringComparison.OrdinalIgnoreCase));
                    int nextIdxS = (idxS < 0) ? 0 : (idxS + 1) % order.Length;
                    _cfg.Shadow3dStyle = order[nextIdxS];
                    _cfg.Enable3dCastShadow = !string.Equals(_cfg.Shadow3dStyle, "Off", StringComparison.OrdinalIgnoreCase);
                    ApplyVisualSettings();
                    SaveConfig();
                    PushStateToWebSkin(true);
                    if (_settingsWin != null && _settingsWin.IsVisible)
                        _settingsWin.SyncFromHost();
                    ShowToast("3D 投影：" + labels[nextIdxS]);
                }
                else if (action == "setTilt3d" && !_cfg.Locked)
                {
                    double nextTy = msg.ContainsKey("tiltY") ? Convert.ToDouble(msg["tiltY"], CultureInfo.InvariantCulture) : _cfg.TiltY;
                    double nextTx = msg.ContainsKey("tiltX") ? Convert.ToDouble(msg["tiltX"], CultureInfo.InvariantCulture) : _cfg.TiltX;
                    bool isFinal = msg.ContainsKey("final") && Convert.ToBoolean(msg["final"]);
                    _cfg.TiltY = Math.Round(Math.Max(-35.0, Math.Min(35.0, nextTy)), 1);
                    _cfg.TiltX = Math.Round(Math.Max(-25.0, Math.Min(25.0, nextTx)), 1);
                    Flash3dAlignGuide();
                    if (isFinal)
                    {
                        ApplyVisualSettings();
                        SaveConfig();
                        PushStateToWebSkin(true);
                        if (_settingsWin != null && _settingsWin.IsVisible)
                            _settingsWin.SyncFromHost();
                        ShowToast(string.Format("3D 视角：Y {0:+0;-0;0}° · X {1:+0;-0;0}°", (int)Math.Round(_cfg.TiltY), (int)Math.Round(_cfg.TiltX)));
                    }
                }
                else if (action == "cycleAdapt")
                {
                    string cur = _cfg.WallpaperAdaptMode ?? "Off";
                    string next = string.Equals(cur, "Off", StringComparison.OrdinalIgnoreCase)
                        ? "AutoContrast"
                        : (string.Equals(cur, "AutoContrast", StringComparison.OrdinalIgnoreCase)
                            ? "FullHarmony"
                            : (string.Equals(cur, "FullHarmony", StringComparison.OrdinalIgnoreCase) ? "AlbumArt" : "Off"));
                    _cfg.WallpaperAdaptMode = next;
                    ApplyVisualSettings();
                    SaveConfig();
                    PushStateToWebSkin(true);
                    if (!string.Equals(next, "Off", StringComparison.OrdinalIgnoreCase))
                        TriggerBackdropSampleAsync();
                    if (_settingsWin != null && _settingsWin.IsVisible)
                        _settingsWin.SyncFromHost();
                    string msgLabel = next == "AlbumArt"
                        ? "壁纸适配：专辑封面流光"
                        : (next == "FullHarmony" ? "壁纸适配：全彩融合" : (next == "AutoContrast" ? "壁纸适配：智能对比" : "壁纸适配：已关闭"));
                    ShowToast(msgLabel);
                }
                else if (action == "settings") OpenSettingsWindow();
                else if (action == "searchLyrics") OpenSettingsToLyricsSearch();
                else if (action == "copyLine") CopyCurrentLyricLine();
                else if (action == "quoteCard") ExportCurrentLyricQuoteCard();
                else if (action == "lock") ApplyLockState(true, true);
            }
            catch { }
        }

        private void PushStateToWebSkin(bool force)
        {
            if (!_webReady || _webCore == null) return;
            double minIntervalMs = (!_isPlaying || _isAutoFaded || !_lyricsVisible) ? 500.0 : 32.0;
            if (!force && (DateTime.UtcNow - _lastWebPush).TotalMilliseconds < minIntervalMs) return;
            _lastWebPush = DateTime.UtcNow;

            try
            {
                double nowSec = Math.Max(0.0, GetPlaybackSeconds() + _timeOffset);
                double progress = 1.0;
                int activeIdx = (_lyrics.Count > 0 && _currentIndex >= 0 && _currentIndex < _lyrics.Count)
                    ? _currentIndex
                    : (_lyrics.Count > 0 && _currentIndex < 0 ? 0 : -1);
                double lineElapsed = activeIdx >= 0 ? (nowSec - _lyrics[activeIdx].Time) : 0.0;
                if (_lyrics.Count > 0 && _currentIndex >= 0 && _currentIndex < _lyrics.Count)
                    progress = Math.Max(0.0, Math.Min(1.0, ComputeLineProgress(_lyrics[_currentIndex], _currentIndex, nowSec)));

                bool wantFft = _cfg.EnableSpectrumBar && _isPlaying && _lyricsVisible && !_isAutoFaded && !_lowPowerSleeping;
                WasapiSpectrumEngine.SetActive(wantFft);
                _hasFftBands = wantFft && WasapiSpectrumEngine.TryGetBands(_fftBands);

                double songProg = (_currentDurationSec > 1.0 && HasActiveSong())
                    ? Math.Max(0.0, Math.Min(1.0, nowSec / _currentDurationSec))
                    : 0.0;
                string dispMode = string.Equals(_cfg.DisplayMode, "Capsule", StringComparison.OrdinalIgnoreCase) ? "capsule" : "stage";

                if ((_cfg.EnableAudioReactive || _cfg.EnableSpectrumBar) && _isPlaying)
                {
                    float pk = AudioPeakHelper.GetMasterPeak();
                    double raw = pk > 0f ? Math.Min(1.0, pk * 1.45) : 0.0;
                    _smoothedAudioLevel = raw > _smoothedAudioLevel
                        ? (_smoothedAudioLevel + (raw - _smoothedAudioLevel) * 0.45)
                        : (_smoothedAudioLevel * 0.82);
                }
                else
                {
                    _smoothedAudioLevel *= 0.75;
                }

                bool effLocked = _cfg.Locked && !_tempAltUnlock;
                bool needFull = force
                    || _webFullSyncNeeded
                    || activeIdx != _lastFullLineIdx
                    || _lyricsVersion != _lastFullLyricsVer
                    || _isPlaying != _lastFullPlaying
                    || effLocked != _lastFullLocked
                    || _lockedHoverFadeActive != _lastFullLockedHoverFade
                    || !string.Equals(dispMode, _lastFullDisplayMode, StringComparison.Ordinal)
                    || _cfg.ShowProgressLine != _lastFullShowProgressLine
                    || _isAutoFaded != _lastFullFaded
                    || _curInInterlude != _lastFullInterlude
                    || _curPreSong != _lastFullPreSong
                    || !string.Equals(_curLineText, _lastFullLineText, StringComparison.Ordinal);

                if (!needFull)
                {
                    double audioVal = (_cfg.EnableAudioReactive || _cfg.EnableSpectrumBar) ? Math.Round(_smoothedAudioLevel, 3) : 0.0;
                    _fastPushSb.Clear();
                    _fastPushSb.Append("{\"fast\":true,\"lineElapsed\":");
                    _fastPushSb.Append(Math.Round(lineElapsed, 3).ToString(CultureInfo.InvariantCulture));
                    _fastPushSb.Append(",\"progress\":");
                    _fastPushSb.Append(Math.Round(progress, 4).ToString(CultureInfo.InvariantCulture));
                    _fastPushSb.Append(",\"audioLevel\":");
                    _fastPushSb.Append(audioVal.ToString(CultureInfo.InvariantCulture));
                    _fastPushSb.Append(",\"timeText\":\"");
                    _fastPushSb.Append(GetCurrentTimeDisplay());
                    _fastPushSb.Append("\",\"isPlaying\":");
                    _fastPushSb.Append(_isPlaying ? "true" : "false");
                    _fastPushSb.Append(",\"inInterlude\":");
                    _fastPushSb.Append(_curInInterlude ? "true" : "false");
                    _fastPushSb.Append(",\"interludeRemain\":");
                    _fastPushSb.Append(Math.Round(_curInterludeRemain, 2).ToString(CultureInfo.InvariantCulture));
                    _fastPushSb.Append(",\"preSong\":");
                    _fastPushSb.Append(_curPreSong ? "true" : "false");
                    _fastPushSb.Append(",\"songProgress\":");
                    _fastPushSb.Append(Math.Round(songProg, 4).ToString(CultureInfo.InvariantCulture));
                    if (_hasFftBands)
                    {
                        _fastPushSb.Append(",\"bands\":[");
                        for (int bi = 0; bi < WasapiSpectrumEngine.BandCount; bi++)
                        {
                            if (bi > 0) _fastPushSb.Append(",");
                            _fastPushSb.Append(Math.Round(_fftBands[bi], 2).ToString(CultureInfo.InvariantCulture));
                        }
                        _fastPushSb.Append("]");
                    }
                    _fastPushSb.Append("}");
                    _webCore.PostWebMessageAsJson(_fastPushSb.ToString());
                    return;
                }

                _webFullSyncNeeded = false;
                _lastFullLineIdx = activeIdx;
                _lastFullLyricsVer = _lyricsVersion;
                _lastFullPlaying = _isPlaying;
                _lastFullLocked = effLocked;
                _lastFullLockedHoverFade = _lockedHoverFadeActive;
                _lastFullDisplayMode = dispMode;
                _lastFullShowProgressLine = _cfg.ShowProgressLine;
                _lastFullFaded = _isAutoFaded;
                _lastFullInterlude = _curInInterlude;
                _lastFullPreSong = _curPreSong;
                _lastFullLineText = _curLineText;

                int effWeight = _cfg.FontWeight > 0 ? _cfg.FontWeight : 500;
                string userFontFile = string.IsNullOrEmpty(_cfg.CustomFontFile)
                    ? ResolveUserFontFile(_cfg.FontFamily, effWeight)
                    : "";

                var payload = new Dictionary<string, object>
                {
                    { "fast", false },
                    { "meta", _curMetaText ?? "" },
                    { "prev", _curPrevText ?? "" },
                    { "current", _curLineText ?? "" },
                    { "next", _curNextText ?? "" },
                    { "translation", _curTransText ?? "" },
                    { "romaji", _currentRomaji ?? "" },
                    { "showRomaji", _cfg.ShowRomaji },
                    { "enableWordLift", _cfg.EnableWordLift },
                    { "lineElapsed", Math.Round(lineElapsed, 3) },
                    { "progress", progress },
                    { "audioLevel", (_cfg.EnableAudioReactive || _cfg.EnableSpectrumBar) ? Math.Round(_smoothedAudioLevel, 3) : 0.0 },
                    { "enableAudioReactive", _cfg.EnableAudioReactive },
                    { "enableSpectrumBar", _cfg.EnableSpectrumBar },
                    { "displayMode", dispMode },
                    { "showProgressLine", _cfg.ShowProgressLine },
                    { "songProgress", Math.Round(songProg, 4) },
                    { "showCoverArt", _cfg.ShowCoverArt },
                    { "coverStyle", string.Equals(_cfg.CoverStyle, "Rounded", StringComparison.OrdinalIgnoreCase) ? "rounded" : "vinyl" },
                    { "inInterlude", _curInInterlude },
                    { "interludeRemain", Math.Round(_curInterludeRemain, 2) },
                    { "preSong", _curPreSong },
                    { "offsetSec", Math.Round(_timeOffset, 2) },
                    { "timeText", GetCurrentTimeDisplay() },
                    { "isPlaying", _isPlaying },
                    { "locked", effLocked },
                    { "lockedHoverFade", _lockedHoverFadeActive },
                    { "tempAltDrag", _tempAltUnlock },
                    { "duetActive", _cfg.EnableDuetLayout && _isDuetSong && !string.Equals(_cfg.LyricLayout, "Vertical", StringComparison.OrdinalIgnoreCase) },
                    { "voicePart", (activeIdx >= 0 && activeIdx < _lyrics.Count) ? _lyrics[activeIdx].VoicePart : 0 },
                    { "customCss", SanitizeCustomCss(_cfg.CustomCss) },
                    { "fontSize", _cfg.FontSize },
                    { "subFontScale", Math.Round(Math.Max(0.35, Math.Min(0.70, _cfg.SubFontScale > 0.25 ? _cfg.SubFontScale : 0.48)), 2) },
                    { "lineGapScale", Math.Round(Math.Max(0.60, Math.Min(1.60, _cfg.LineGapScale > 0.30 ? _cfg.LineGapScale : 1.0)), 2) },
                    { "fontFamily", ResolveWebFontFamily(_cfg.FontFamily) },
                    { "fontWeight", effWeight },
                    { "letterSpacing", _cfg.LetterSpacing },
                    { "animStyle", _cfg.AnimStyle ?? "RiseFade" },
                    { "motionSpeed", _cfg.MotionSpeed ?? "Normal" },
                    { "lyricLayout", _cfg.LyricLayout ?? "Dual" },
                    { "textAlign", _cfg.TextAlign ?? "Center" },
                    { "shadowStyle", _cfg.TextShadowStyle ?? "Soft" },
                    { "enableParticles", _cfg.EnableParticles },
                    { "particleStyle", NormalizeParticleStyle(_cfg.ParticleStyle).ToLowerInvariant() },
                    { "useCustomColors", _cfg.UseCustomColors },
                    { "useGradient", _cfg.UseGradientColor },
                    { "customOn", _cfg.CustomOnColor ?? "#F0F7FF" },
                    { "customOnEnd", _cfg.CustomOnEndColor ?? "#B993FF" },
                    { "customOff", _cfg.CustomOffColor ?? "#8CB2D4" },
                    { "customGlow", _cfg.CustomGlowColor ?? "#6EA8FF" },
                    { "unsungOpacity", _cfg.UnsungOpacity > 0.05 ? _cfg.UnsungOpacity : 0.54 },
                    { "customFontFile", _cfg.CustomFontFile ?? "" },
                    { "userFontFile", userFontFile },
                    { "glowScale", _cfg.GlowScale },
                    { "opacity", _cfg.Opacity },
                    { "autoFaded", _isAutoFaded },
                    { "karaokeSweep", _cfg.KaraokeSweep },
                    { "showMeta", _cfg.ShowMeta },
                    { "showPrev", _cfg.ShowPrevLine },
                    { "showNext", _cfg.ShowNextLine },
                    { "showTrans", _cfg.ShowTranslation },
                    { "tiltY", Math.Round(_cfg.TiltY, 1) },
                    { "tiltX", Math.Round(_cfg.TiltX, 1) },
                    { "tiltZ", Math.Round(_cfg.TiltZ, 1) },
                    { "enable3dShadow", !string.Equals(_cfg.Shadow3dStyle, "Off", StringComparison.OrdinalIgnoreCase) },
                    { "shadow3dStyle", (_cfg.Shadow3dStyle ?? "Float").ToLowerInvariant() },
                    { "shadow3dDepth", Math.Round(Math.Max(0.2, Math.Min(2.2, _cfg.Shadow3dDepth > 0.05 ? _cfg.Shadow3dDepth : 1.0)), 2) },
                    { "backdropAdapt", string.Equals(_cfg.WallpaperAdaptMode, "AlbumArt", StringComparison.OrdinalIgnoreCase) ? "album" : (string.Equals(_cfg.WallpaperAdaptMode, "FullHarmony", StringComparison.OrdinalIgnoreCase) ? "harmony" : (string.Equals(_cfg.WallpaperAdaptMode, "AutoContrast", StringComparison.OrdinalIgnoreCase) ? "contrast" : "off")) },
                    { "albumHasColors", _albumHasColors },
                    { "albumOn", _albumOnHex ?? "" },
                    { "albumEnd", _albumEndHex ?? "" },
                    { "albumGlow", _albumGlowHex ?? "" },
                    { "albumParticleRgb", _albumParticleRgb ?? "" },
                    { "backdropTone", _backdropTone ?? "dark" },
                    { "backdropLuma", Math.Round(_backdropLuma, 3) },
                    { "backdropRgb", _backdropRgb ?? "64,148,226" },
                    { "backdropShadowRgb", _backdropShadowRgb ?? "14,34,64" },
                    { "ambientHalo", _cfg.AmbientHalo },
                    { "show3dGuide", DateTime.UtcNow < _guide3dUntilUtc }
                };
                if (_hasFftBands)
                {
                    var bandsArr = new double[WasapiSpectrumEngine.BandCount];
                    for (int bi = 0; bi < WasapiSpectrumEngine.BandCount; bi++)
                        bandsArr[bi] = Math.Round(_fftBands[bi], 2);
                    payload["bands"] = bandsArr;
                }
                string curCov = _currentCoverDataUri ?? "";
                if (force || !string.Equals(curCov, _lastPushedCoverUri, StringComparison.Ordinal))
                {
                    _lastPushedCoverUri = curCov;
                    payload["coverUri"] = curCov;
                }
                if (force || activeIdx != _lastPushedWordsLineIdx || _lyricsVersion != _lastPushedWordsVer)
                {
                    _lastPushedWordsLineIdx = activeIdx;
                    _lastPushedWordsVer = _lyricsVersion;
                    if (activeIdx >= 0 && _lyrics[activeIdx].Words != null && _lyrics[activeIdx].Words.Count > 0)
                    {
                        var wArr = new List<Dictionary<string, object>>(_lyrics[activeIdx].Words.Count);
                        foreach (var w in _lyrics[activeIdx].Words)
                        {
                            wArr.Add(new Dictionary<string, object>
                            {
                                { "o", Math.Round(w.OffsetSec, 3) },
                                { "d", Math.Round(w.DurationSec, 3) },
                                { "t", w.Text ?? "" }
                            });
                        }
                        payload["words"] = wArr;
                    }
                    else
                    {
                        payload["words"] = new object[0];
                    }
                }
                string json = _webJss.Serialize(payload);
                _webCore.PostWebMessageAsJson(json);
            }
            catch { }
        }

        public List<string> GetAvailableWebSkins()
        {
            var list = new List<string>();
            try
            {
                if (Directory.Exists(_themesDir))
                {
                    foreach (var d in Directory.GetDirectories(_themesDir))
                    {
                        if (File.Exists(IOPath.Combine(d, "index.html")))
                            list.Add(IOPath.GetFileName(d));
                    }
                }
            }
            catch { }
            return list;
        }

        public void SelectWebSkin(string skinName)
        {
            _cfg.WebSkinName = skinName;
            _cfg.UseWebSkin = true;
            _webFullSyncNeeded = true;
            SaveConfig();
            if (_webCore == null) InitWebSkinAsync();
            else NavigateToCurrentWebSkin();
        }

        public void ReloadWebSkin()
        {
            if (_webCore != null)
                NavigateToCurrentWebSkin();
        }


        public void OpenCurrentSkinFolder()
        {
            try
            {
                string folder = IOPath.Combine(_themesDir, _cfg.WebSkinName ?? "snow-night");
                if (!Directory.Exists(folder)) folder = _themesDir;
                if (Directory.Exists(folder)) Process.Start("explorer.exe", folder);
            }
            catch { }
        }

        public string CreateCustomSkinCopy()
        {
            try
            {
                string src = IOPath.Combine(_themesDir, _cfg.WebSkinName ?? "snow-night");
                if (!Directory.Exists(src)) src = IOPath.Combine(_themesDir, "snow-night");
                string newName = "diy-" + DateTime.Now.ToString("HHmmss");
                string dst = IOPath.Combine(_themesDir, newName);
                Directory.CreateDirectory(dst);
                foreach (var f in Directory.GetFiles(src))
                    File.Copy(f, IOPath.Combine(dst, IOPath.GetFileName(f)), true);
                SelectWebSkin(newName);
                Process.Start("explorer.exe", dst);
                return newName;
            }
            catch { return ""; }
        }
    }
}