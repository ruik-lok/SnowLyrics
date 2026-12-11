using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

using MediaFontFamily = System.Windows.Media.FontFamily;

namespace SnowLyricsApp
{
    public partial class SettingsWindow
    {
        private FrameworkElement BuildLyricsPage()
        {
            var panel = new StackPanel();

            // ==================== Card 1: Layout, Motion & Display Switches ====================
            var card1Body = new StackPanel();
            var modeItems = new List<Tuple<string, string>>
            {
                Tuple.Create("宽屏舞台", "Stage"),
                Tuple.Create("灵动胶囊", "Capsule"),
                Tuple.Create("任务栏嵌入", "Taskbar")
            };
            var segMode = MakeSegmentedControl(modeItems, "DisplayModeGroup", _displayModeRadios, m =>
            {
                _host.SetDisplayMode(m, true);
                UpdateSummaryAside();
            });
            card1Body.Children.Add(MakeFormRow("显示形态", segMode, 10));

            var layoutItems = new List<Tuple<string, string>>
            {
                Tuple.Create("单行极简", "Single"),
                Tuple.Create("双行清爽", "Dual"),
                Tuple.Create("三行诗意", "Triple"),
                Tuple.Create("竖排诗词", "Vertical")
            };
            var segLayout = MakeSegmentedControl(layoutItems, "LayoutGroup", _layoutRadios, ly =>
            {
                _host.Config.LyricLayout = ly;
                if (ly == "Single") { _host.Config.ShowPrevLine = false; _host.Config.ShowNextLine = false; }
                else if (ly == "Dual" || ly == "Vertical") { _host.Config.ShowPrevLine = false; _host.Config.ShowNextLine = true; }
                else { _host.Config.ShowPrevLine = true; _host.Config.ShowNextLine = true; }
                _suppressEvents = true;
                if (_chkPrev != null) _chkPrev.IsChecked = _host.Config.ShowPrevLine;
                if (_chkNext != null) _chkNext.IsChecked = _host.Config.ShowNextLine;
                _suppressEvents = false;
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
                UpdateSummaryAside();
            });
            card1Body.Children.Add(MakeFormRow("歌词布局", segLayout, 10));

            var animItems = new List<Tuple<string, string>>
            {
                Tuple.Create("Folia 莫奈", "FoliaMonet"),
                Tuple.Create("Folia 绘光", "FoliaLumiere"),
                Tuple.Create("Folia 镜台", "FoliaDiorama"),
                Tuple.Create("灵动弹簧", "FoliaSpring"),
                Tuple.Create("景深聚焦", "CinemaFocus"),
                Tuple.Create("云阶波浪", "CascadeWave"),
                Tuple.Create("柔光上浮", "RiseFade"),
                Tuple.Create("遮罩升起", "MaskedRise"),
                Tuple.Create("焦点渐清", "BlurFocus"),
                Tuple.Create("丝滑推入", "SlideSilk"),
                Tuple.Create("静态极简", "Still")
            };
            var segAnim = MakeSegmentedControl(animItems, "AnimGroup", _animRadios, a =>
            {
                _host.Config.AnimStyle = a;
                _host.ApplyAndSaveFromSettings(null);
                UpdateSummaryAside();
            }, false, true);
            card1Body.Children.Add(MakeFormRow("切句动效", segAnim, 10));

            var speedItems = new List<Tuple<string, string>>
            {
                Tuple.Create("柔和 1.6x", "Slow"),
                Tuple.Create("标准 1.0x", "Normal"),
                Tuple.Create("利落 0.55x", "Snappy")
            };
            var segSpeed = MakeSegmentedControl(speedItems, "MotionSpeedGroup", _motionSpeedRadios, sp =>
            {
                _host.Config.MotionSpeed = sp;
                _host.ApplyAndSaveFromSettings(null);
            });
            card1Body.Children.Add(MakeFormRow("动效节奏", segSpeed, 12));

            var switchWell = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 6, 14, 6)
            };
            switchWell.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            switchWell.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var toggleGrid = new Grid();
            toggleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toggleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            toggleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var leftCol = new StackPanel();
            _chkSweep = MakeSwitchRow("逐字丝绒扫光 (KRC)", v => { _host.Config.KaraokeSweep = v; _host.ApplyAndSaveFromSettings(null); });
            _chkWordLift = MakeSwitchRow("逐字物理跳动", v =>
            {
                _host.Config.EnableWordLift = v;
                _host.ApplyAndSaveFromSettings(null);
                UpdateSummaryAside();
            });
            _chkAudioReactive = MakeSwitchRow("随音乐节拍跳动", v =>
            {
                _host.Config.EnableAudioReactive = v;
                _host.ApplyAndSaveFromSettings(null);
                UpdateSummaryAside();
            });
            _chkNext = MakeSwitchRow("显示下一句预告", v => { _host.Config.ShowNextLine = v; SyncLayoutFromLineSwitches(); });
            _chkMeta = MakeSwitchRow("显示歌曲名与歌手", v => { _host.Config.ShowMeta = v; _host.ApplyAndSaveFromSettings(null); });
            _chkShowCoverArt = MakeSwitchRow("迷你专辑封面角标", v =>
            {
                _host.Config.ShowCoverArt = v;
                _host.ApplyAndSaveFromSettings(null);
                UpdateSummaryAside();
            });
            _chkDuetLayout = MakeSwitchRow("双人合唱左右分轨", v =>
            {
                _host.Config.EnableDuetLayout = v;
                _host.ApplyAndSaveFromSettings(null);
            });
            leftCol.Children.Add(_chkSweep);
            leftCol.Children.Add(_chkWordLift);
            leftCol.Children.Add(_chkAudioReactive);
            leftCol.Children.Add(_chkNext);
            leftCol.Children.Add(_chkMeta);
            leftCol.Children.Add(_chkShowCoverArt);
            leftCol.Children.Add(_chkDuetLayout);
            Grid.SetColumn(leftCol, 0);
            toggleGrid.Children.Add(leftCol);

            var rightCol = new StackPanel();
            _chkPrev = MakeSwitchRow("显示上一句余韵", v => { _host.Config.ShowPrevLine = v; SyncLayoutFromLineSwitches(); });
            _chkTrans = MakeSwitchRow("外文双语翻译", v => { _host.Config.ShowTranslation = v; _host.ApplyAndSaveFromSettings(null); });
            _chkRomaji = MakeSwitchRow("罗马音 / 粤拼注音行", v => { _host.Config.ShowRomaji = v; _host.ApplyAndSaveFromSettings(null); });
            _chkAutoHide = MakeSwitchRow("暂停 5 秒自动渐隐", v => { _host.Config.AutoHideOnPause = v; _host.ApplyAndSaveFromSettings(null); });
            _chkCoverVinyl = MakeSwitchRow("黑胶唱片旋转样式", v =>
            {
                _host.Config.CoverStyle = v ? "Vinyl" : "Rounded";
                _host.ApplyAndSaveFromSettings(null);
                UpdateSummaryAside();
            });
            _chkSpectrumBar = MakeSwitchRow("WASAPI 24段流光频谱", v =>
            {
                _host.Config.EnableSpectrumBar = v;
                _host.ApplyAndSaveFromSettings(null);
                UpdateSummaryAside();
            });
            _chkShowProgressLine = MakeSwitchRow("1.5px 极细播放进度发丝线", v =>
            {
                _host.Config.ShowProgressLine = v;
                _host.ApplyAndSaveFromSettings(null);
            });
            rightCol.Children.Add(_chkPrev);
            rightCol.Children.Add(_chkTrans);
            rightCol.Children.Add(_chkRomaji);
            rightCol.Children.Add(_chkAutoHide);
            rightCol.Children.Add(_chkCoverVinyl);
            rightCol.Children.Add(_chkSpectrumBar);
            rightCol.Children.Add(_chkShowProgressLine);
            Grid.SetColumn(rightCol, 2);
            toggleGrid.Children.Add(rightCol);

            switchWell.Child = toggleGrid;
            card1Body.Children.Add(switchWell);
            panel.Children.Add(MakeSectionCard("布局与 Folia 动效", "切换排版、弹簧/景深动效与显示元素", card1Body, null, true, true, "wave"));

            // ==================== Card 2: Real-time Timeline & Click-to-Sync ====================
            var card2Body = new StackPanel();
            _btnRefetch = new Button { Content = "跳过缓存重拉", Style = (Style)FindResource("SubtleGhostButtonStyle") };
            _btnRefetch.Click += (s, e) => _host.RefetchCurrentLyrics();

            var metricBar = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 10)
            };
            metricBar.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            metricBar.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var leftMetrics = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var lblT1 = new TextBlock { Text = "当前计时", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            lblT1.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            leftMetrics.Children.Add(lblT1);

            _lblLiveTimer = new TextBlock
            {
                Text = "00:00",
                FontFamily = new MediaFontFamily("Consolas"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 24, 0)
            };
            _lblLiveTimer.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            leftMetrics.Children.Add(_lblLiveTimer);

            var lblT2 = new TextBlock { Text = "时间偏移", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            lblT2.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            leftMetrics.Children.Add(lblT2);

            var offsetTb = new TextBlock { FontFamily = new MediaFontFamily("Consolas"), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center };
            _runOffsetVal = new Run("0.0") { FontWeight = FontWeights.SemiBold };
            _runOffsetVal.SetResourceReference(Run.ForegroundProperty, "InkBrush");
            var runOffUnit = new Run(" s");
            runOffUnit.SetResourceReference(Run.ForegroundProperty, "Ink3Brush");
            offsetTb.Inlines.Add(_runOffsetVal);
            offsetTb.Inlines.Add(runOffUnit);
            leftMetrics.Children.Add(offsetTb);

            var syncBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(16, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            syncBadge.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            _lblSyncModeBadge = new TextBlock
            {
                Text = "待机",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium
            };
            _lblSyncModeBadge.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            syncBadge.Child = _lblSyncModeBadge;
            leftMetrics.Children.Add(syncBadge);

            metricBar.Child = leftMetrics;
            card2Body.Children.Add(metricBar);

            var btnGrid = new UniformGrid { Columns = 8, Margin = new Thickness(0, 0, 0, 10) };
            btnGrid.Children.Add(MakeSyncBtn("« -10s", () => _host.AdjustOffsetPublic(-10.0)));
            btnGrid.Children.Add(MakeSyncBtn("-2s", () => _host.AdjustOffsetPublic(-2.0)));
            btnGrid.Children.Add(MakeSyncBtn("-0.5s", () => _host.AdjustOffsetPublic(-0.5)));
            btnGrid.Children.Add(MakeSyncBtn("偏移归零", () => _host.ResetOffsetOnlyPublic(), true));
            btnGrid.Children.Add(MakeSyncBtn("重对 0:00", () => _host.ResetTimerPublic()));
            btnGrid.Children.Add(MakeSyncBtn("+0.5s", () => _host.AdjustOffsetPublic(0.5)));
            btnGrid.Children.Add(MakeSyncBtn("+2s", () => _host.AdjustOffsetPublic(2.0)));
            btnGrid.Children.Add(MakeSyncBtn("+10s »", () => _host.AdjustOffsetPublic(10.0)));
            card2Body.Children.Add(btnGrid);

            var pickerCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Height = 148,
                Padding = new Thickness(4),
                Margin = new Thickness(0, 0, 0, 10)
            };
            pickerCard.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            pickerCard.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            _lyricListStack = new StackPanel();
            _lyricListScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _lyricListStack
            };
            _lyricListScroll.RequestBringIntoView += (s, e) => { e.Handled = true; };
            AttachWheelPassThrough(_lyricListScroll);
            pickerCard.Child = _lyricListScroll;
            card2Body.Children.Add(pickerCard);

            _chkPlayerUiSync = MakeFullSwitchRow(
                "酷狗窗口进度条自动跟随",
                "仅对不上报 SMTC 进度的播放器生效（Folia 已原生毫秒级同步，无需开启此项）",
                v => { _host.Config.EnablePlayerUiSync = v; _host.ApplyAndSaveFromSettings(null); });
            card2Body.Children.Add(_chkPlayerUiSync);

            panel.Children.Add(MakeSectionCard("时间轴校准", "点句秒对齐与偏移微调", card2Body, _btnRefetch, true, false, "clock"));

            // ==================== Card 3: Lyric Sources & Manual Search ====================
            var card3Body = new StackPanel();
            var lrcIoBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnExport = new Button { Content = "导出当前 .lrc", Style = (Style)FindResource("SubtleGhostButtonStyle"), Margin = new Thickness(0, 0, 4, 0) };
            btnExport.Click += (s, e) =>
            {
                var dlg = new SaveFileDialog
                {
                    Filter = "LRC 歌词文件 (*.lrc)|*.lrc|文本文件 (*.txt)|*.txt",
                    FileName = _host.GetSuggestedExportLrcFileName()
                };
                if (dlg.ShowDialog() == true)
                    _host.ExportCurrentLyricsToLrc(dlg.FileName);
            };
            var btnImport = new Button { Content = "导入本地 .lrc", Style = (Style)FindResource("SubtleGhostButtonStyle") };
            btnImport.Click += (s, e) =>
            {
                var dlg = new OpenFileDialog { Filter = "歌词文件 (*.lrc;*.txt)|*.lrc;*.txt|所有文件 (*.*)|*.*" };
                if (dlg.ShowDialog() == true)
                    _host.LoadLocalLrcFile(dlg.FileName);
            };
            lrcIoBtns.Children.Add(btnExport);
            lrcIoBtns.Children.Add(btnImport);

            var srcItems = new List<Tuple<string, string>>
            {
                Tuple.Create("Folia 直连", "Folia"),
                Tuple.Create("酷狗逐字 KRC", "Kugou"),
                Tuple.Create("QQ 音乐", "QQMusic"),
                Tuple.Create("网易云歌词", "NetEase"),
                Tuple.Create("LRCLIB", "LrcLib")
            };
            var segSrc = MakeSegmentedControl(srcItems, "SourceGroup", _sourceRadios, sk =>
            {
                _host.Config.PreferredSource = sk;
                _host.ApplyAndSaveFromSettings("已切换优先歌词源");
                _host.RefetchCurrentLyrics();
                UpdateSummaryAside();
            }, false, true);
            card3Body.Children.Add(MakeFormRow("优先歌词源", segSrc, 12));

            var searchGrid = new Grid();
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var inputBoxGrid = new Grid { Margin = new Thickness(0, 0, 8, 0) };
            _txtManualSearch = new TextBox
            {
                Height = 36,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _txtManualSearch.TextChanged += (s, e) => UpdateManualSearchButtonState();
            _txtManualSearch.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) ExecuteManualSearch();
            };
            _lblSearchPlaceholder = new TextBlock
            {
                Text = "输入歌名检索多版本候选（留空点击「检索候选」可直接搜当前歌曲）",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 0),
                IsHitTestVisible = false
            };
            _lblSearchPlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            inputBoxGrid.Children.Add(_txtManualSearch);
            inputBoxGrid.Children.Add(_lblSearchPlaceholder);
            Grid.SetColumn(inputBoxGrid, 0);
            searchGrid.Children.Add(inputBoxGrid);

            _btnManualSearch = new Button
            {
                Content = "检索候选",
                Style = (Style)FindResource("AccentButtonStyle"),
                Height = 32,
                VerticalAlignment = VerticalAlignment.Center
            };
            _btnManualSearch.Click += (s, e) => ExecuteManualSearch();
            Grid.SetColumn(_btnManualSearch, 1);
            searchGrid.Children.Add(_btnManualSearch);
            card3Body.Children.Add(searchGrid);

            _lblSearchStatus = new TextBlock
            {
                Text = "支持 酷狗 KRC / QQ 音乐 / 网易云 / LRCLIB 四源并行检索，可先点「预览」核对歌词再「选用」",
                FontSize = 11.5,
                LineHeight = 18,
                Margin = new Thickness(2, 6, 0, 0)
            };
            _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            card3Body.Children.Add(_lblSearchStatus);

            _candCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                MaxHeight = 260,
                Padding = new Thickness(4),
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed
            };
            _candCard.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            _candCard.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            _candStack = new StackPanel();
            var candScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _candStack
            };
            candScroll.RequestBringIntoView += (s, e) => { e.Handled = true; };
            AttachWheelPassThrough(candScroll);
            _candCard.Child = candScroll;
            card3Body.Children.Add(_candCard);

            panel.Children.Add(MakeSectionCard("歌词源与匹配", "默认优先 Folia 本地接口，支持多源搜词与导入/导出 LRC", card3Body, lrcIoBtns, true, true, "search"));

            return panel;
        }

        private void SyncLayoutFromLineSwitches()
        {
            var cfg = _host.Config;
            string derived = string.Equals(cfg.LyricLayout, "Vertical", StringComparison.OrdinalIgnoreCase)
                ? "Vertical"
                : ((cfg.ShowPrevLine && cfg.ShowNextLine)
                    ? "Triple"
                    : ((!cfg.ShowPrevLine && !cfg.ShowNextLine) ? "Single" : "Dual"));
            cfg.LyricLayout = derived;
            bool prevSup = _suppressEvents;
            _suppressEvents = true;
            RadioButton rb;
            if (_layoutRadios.TryGetValue(derived, out rb)) rb.IsChecked = true;
            _suppressEvents = prevSup;
            _host.ApplyAndSaveFromSettings(null);
            UpdateLivePreview();
            UpdateSummaryAside();
        }

        private void UpdateLyricSyncPicker()
        {
            if (_lyricListStack == null || _lyricListScroll == null) return;
            if (_host.LyricsVersion != _renderedLyricsVer)
            {
                _renderedLyricsVer = _host.LyricsVersion;
                _lastHighlightedIdx = -2;
                _lyricListStack.Children.Clear();
                _lyricRowBorders.Clear();
                _lyricRowTexts.Clear();

                var lines = _host.GetLyricLinesSnapshot();
                if (lines.Count == 0)
                {
                    var empty = new TextBlock
                    {
                        Text = "当前暂无时间轴歌词 · 播放歌曲后在此点选任意一句即可秒对齐",
                        FontSize = 12,
                        Margin = new Thickness(0, 54, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    empty.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                    _lyricListStack.Children.Add(empty);
                    return;
                }

                for (int i = 0; i < lines.Count; i++)
                {
                    int idx = i;
                    double t = Math.Max(0.0, lines[i].Item1);
                    string txt = lines[i].Item2;

                    var row = new Border
                    {
                        CornerRadius = new CornerRadius(7),
                        Padding = new Thickness(10, 5, 10, 5),
                        Margin = new Thickness(0, 1, 0, 1),
                        Cursor = Cursors.Hand,
                        Background = Brushes.Transparent
                    };

                    var g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var tsTb = new TextBlock
                    {
                        Text = string.Format("{0:D2}:{1:D2}", (int)(t / 60), (int)(t % 60)),
                        FontFamily = new MediaFontFamily("Consolas"),
                        FontSize = 11.5,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    tsTb.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                    g.Children.Add(tsTb);

                    var lyTb = new TextBlock
                    {
                        Text = txt,
                        FontSize = 12.5,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    lyTb.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
                    Grid.SetColumn(lyTb, 1);
                    g.Children.Add(lyTb);

                    row.Child = g;
                    row.MouseEnter += (s, e) =>
                    {
                        if (idx != _host.CurrentLyricIndex)
                            row.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
                    };
                    row.MouseLeave += (s, e) =>
                    {
                        if (idx != _host.CurrentLyricIndex)
                            row.Background = Brushes.Transparent;
                    };
                    row.MouseLeftButtonDown += (s, e) =>
                    {
                        _host.SyncToLyricLine(idx);
                        RefreshLiveStatus();
                    };

                    _lyricRowBorders.Add(row);
                    _lyricRowTexts.Add(lyTb);
                    _lyricListStack.Children.Add(row);
                }
            }

            int cur = _host.CurrentLyricIndex;
            if (cur != _lastHighlightedIdx)
            {
                if (_lastHighlightedIdx >= 0 && _lastHighlightedIdx < _lyricRowBorders.Count)
                {
                    _lyricRowBorders[_lastHighlightedIdx].Background = Brushes.Transparent;
                    _lyricRowTexts[_lastHighlightedIdx].SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
                    _lyricRowTexts[_lastHighlightedIdx].FontWeight = FontWeights.Normal;
                }
                _lastHighlightedIdx = cur;
                if (cur >= 0 && cur < _lyricRowBorders.Count)
                {
                    _lyricRowBorders[cur].SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                    _lyricRowTexts[cur].SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                    _lyricRowTexts[cur].FontWeight = FontWeights.SemiBold;
                    if (_activeTab == "Lyrics" && !_lyricListScroll.IsMouseOver)
                    {
                        double rowH = (_lyricRowBorders[cur].ActualHeight > 10) ? (_lyricRowBorders[cur].ActualHeight + 2.0) : 29.0;
                        double viewH = (_lyricListScroll.ViewportHeight > 20) ? _lyricListScroll.ViewportHeight : 140.0;
                        double targetOff = Math.Max(0.0, cur * rowH - viewH * 0.38);
                        _lyricListScroll.ScrollToVerticalOffset(targetOff);
                    }
                }
            }
        }

        private void UpdateManualSearchButtonState()
        {
            if (_txtManualSearch == null || _btnManualSearch == null) return;
            bool hasText = !string.IsNullOrWhiteSpace(_txtManualSearch.Text);
            if (_btnManualSearch.Content as string != "检索中…")
                _btnManualSearch.IsEnabled = hasText || _host.HasActiveSong();
            if (_lblSearchPlaceholder != null)
                _lblSearchPlaceholder.Visibility = string.IsNullOrEmpty(_txtManualSearch.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        private async void ExecuteManualSearch()
        {
            if (_txtManualSearch == null || _btnManualSearch == null) return;
            if (_isSearching) return;
            string kw = (_txtManualSearch.Text ?? "").Trim();
            if (string.IsNullOrEmpty(kw)) kw = _host.GetActiveSearchSeed();
            if (string.IsNullOrEmpty(kw)) return;

            _isSearching = true;
            int seq = ++_searchSeq;
            _btnManualSearch.IsEnabled = false;
            _btnManualSearch.Content = "检索中…";
            _lblSearchStatus.Text = "正在从酷狗 / QQ 音乐 / 网易云 / LRCLIB 并行检索「" + kw + "」多版本候选…";
            _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");

            try
            {
                var cands = await _host.SearchLyricCandidatesAsync(kw);
                if (seq != _searchSeq) return;
                if (_candStack != null && _candCard != null)
                {
                    _candStack.Children.Clear();
                    if (cands == null || cands.Count == 0)
                    {
                        _candCard.Visibility = Visibility.Collapsed;
                        _lblSearchStatus.Text = "未找到匹配的候选歌词，请尝试简化关键词或仅输入歌名";
                        _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                    }
                    else
                    {
                        foreach (var cand in cands)
                        {
                            var c = cand;
                            var row = new Border
                            {
                                CornerRadius = new CornerRadius(7),
                                Padding = new Thickness(10, 6, 10, 6),
                                Margin = new Thickness(0, 2, 0, 2),
                                Background = Brushes.Transparent
                            };

                            var rowStack = new StackPanel();
                            var g = new Grid();
                            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                            var pill = new Border
                            {
                                CornerRadius = new CornerRadius(5),
                                Padding = new Thickness(6, 2, 6, 2),
                                Margin = new Thickness(0, 0, 8, 0),
                                VerticalAlignment = VerticalAlignment.Center
                            };
                            pill.SetResourceReference(Border.BackgroundProperty, c.Source == "酷狗" ? "AccentSoftBrush" : "Paper2Brush");
                            var pillTb = new TextBlock { Text = c.Source + " · " + c.Badge, FontSize = 10.5, FontWeight = FontWeights.Medium };
                            pillTb.SetResourceReference(TextBlock.ForegroundProperty, c.Source == "酷狗" ? "AccentBrush" : "Ink2Brush");
                            pill.Child = pillTb;
                            g.Children.Add(pill);

                            string label = string.IsNullOrEmpty(c.Artist) ? c.Title : (c.Title + " - " + c.Artist);
                            var nameTb = new TextBlock
                            {
                                Text = label,
                                FontSize = 12.5,
                                FontWeight = FontWeights.Medium,
                                TextTrimming = TextTrimming.CharacterEllipsis,
                                VerticalAlignment = VerticalAlignment.Center,
                                Margin = new Thickness(0, 0, 8, 0)
                            };
                            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
                            Grid.SetColumn(nameTb, 1);
                            g.Children.Add(nameTb);

                            string durStr = c.DurationSec > 0 ? string.Format("{0:D2}:{1:D2}", c.DurationSec / 60, c.DurationSec % 60) : "--:--";
                            var durTb = new TextBlock
                            {
                                Text = durStr,
                                FontFamily = new MediaFontFamily("Consolas"),
                                FontSize = 11.5,
                                VerticalAlignment = VerticalAlignment.Center,
                                Margin = new Thickness(0, 0, 10, 0)
                            };
                            durTb.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                            Grid.SetColumn(durTb, 2);
                            g.Children.Add(durTb);

                            var btnPreview = new Button
                            {
                                Content = "预览",
                                Style = (Style)FindResource("SubtleGhostButtonStyle"),
                                FontSize = 11.5,
                                Padding = new Thickness(8, 3, 8, 3),
                                Margin = new Thickness(0, 0, 6, 0),
                                VerticalAlignment = VerticalAlignment.Center,
                                Cursor = Cursors.Hand
                            };
                            Grid.SetColumn(btnPreview, 3);
                            g.Children.Add(btnPreview);

                            var btnApply = new Button
                            {
                                Content = "选用",
                                Style = (Style)FindResource("AccentButtonStyle"),
                                FontSize = 11.5,
                                FontWeight = FontWeights.SemiBold,
                                Padding = new Thickness(10, 3, 10, 3),
                                VerticalAlignment = VerticalAlignment.Center,
                                Cursor = Cursors.Hand
                            };
                            Grid.SetColumn(btnApply, 4);
                            g.Children.Add(btnApply);

                            var previewBox = new Border
                            {
                                CornerRadius = new CornerRadius(7),
                                BorderThickness = new Thickness(1),
                                Padding = new Thickness(10, 7, 10, 7),
                                Margin = new Thickness(0, 6, 0, 2),
                                Visibility = Visibility.Collapsed
                            };
                            previewBox.SetResourceReference(Border.BackgroundProperty, "CardBrush");
                            previewBox.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

                            var previewStack = new StackPanel();
                            var previewHead = new TextBlock
                            {
                                FontSize = 11,
                                FontWeight = FontWeights.SemiBold,
                                Margin = new Thickness(0, 0, 0, 4)
                            };
                            previewHead.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                            var previewLines = new StackPanel();
                            previewStack.Children.Add(previewHead);
                            previewStack.Children.Add(previewLines);
                            previewBox.Child = previewStack;

                            rowStack.Children.Add(g);
                            rowStack.Children.Add(previewBox);
                            row.Child = rowStack;

                            bool previewLoaded = false;
                            bool isLoadingPreview = false;

                            btnPreview.Click += async (s, e) =>
                            {
                                if (previewBox.Visibility == Visibility.Visible)
                                {
                                    previewBox.Visibility = Visibility.Collapsed;
                                    btnPreview.Content = "预览";
                                    return;
                                }
                                previewBox.Visibility = Visibility.Visible;
                                btnPreview.Content = "收起";
                                if (previewLoaded || isLoadingPreview) return;

                                isLoadingPreview = true;
                                previewHead.Text = "正在获取歌词预览…";
                                previewHead.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                                previewLines.Children.Clear();
                                try
                                {
                                    var prev = await _host.PreviewLyricCandidateAsync(c);
                                    if (prev != null && prev.Ok)
                                    {
                                        previewLoaded = true;
                                        previewHead.Text = prev.SummaryBadge;
                                        previewHead.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                                        for (int li = 0; li < prev.SampleLines.Count; li++)
                                        {
                                            var lineTb = new TextBlock
                                            {
                                                Text = prev.SampleLines[li],
                                                FontFamily = new MediaFontFamily("Consolas, Microsoft YaHei UI"),
                                                FontSize = 11.5,
                                                TextTrimming = TextTrimming.CharacterEllipsis,
                                                Margin = new Thickness(0, 1, 0, 1)
                                            };
                                            lineTb.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
                                            previewLines.Children.Add(lineTb);
                                        }
                                    }
                                    else
                                    {
                                        previewHead.Text = (prev != null && !string.IsNullOrEmpty(prev.ErrorMessage))
                                            ? prev.ErrorMessage
                                            : "预览加载失败";
                                        previewHead.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                                    }
                                }
                                catch
                                {
                                    previewHead.Text = "预览加载失败，请检查网络";
                                    previewHead.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                                }
                                finally
                                {
                                    isLoadingPreview = false;
                                }
                            };

                            btnApply.Click += async (s, e) =>
                            {
                                if (_isApplyingCandidate) return;
                                _isApplyingCandidate = true;
                                _candStack.IsEnabled = false;
                                try
                                {
                                    _lblSearchStatus.Text = "正在下载并绑定：「" + label + "」…";
                                    _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                                    bool ok = await _host.ApplyLyricCandidateAsync(c);
                                    if (ok)
                                    {
                                        _lblSearchStatus.Text = "已切换并永久绑定：「" + label + "」（下次播放自动记住）";
                                        _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
                                        RefreshLiveStatus();
                                    }
                                    else
                                    {
                                        _lblSearchStatus.Text = "该候选暂无有效时间轴歌词，请点选其他版本";
                                        _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                                    }
                                }
                                catch
                                {
                                    _lblSearchStatus.Text = "下载或绑定候选歌词失败，请检查网络后重试";
                                    _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                                }
                                finally
                                {
                                    _isApplyingCandidate = false;
                                    _candStack.IsEnabled = true;
                                }
                            };

                            row.MouseEnter += (s, e) => row.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
                            row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
                            _candStack.Children.Add(row);
                        }
                        _candCard.Visibility = Visibility.Visible;
                        _lblSearchStatus.Text = "找到 " + cands.Count + " 个版本 · 可先点「预览」确认内容，再点「选用」永久绑定当前歌曲";
                        _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
                    }
                }
            }
            catch
            {
                if (seq == _searchSeq)
                {
                    _lblSearchStatus.Text = "检索候选失败，请检查网络连接后重试";
                    _lblSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                }
            }
            finally
            {
                if (seq == _searchSeq)
                {
                    _isSearching = false;
                    _btnManualSearch.Content = "检索候选";
                    UpdateManualSearchButtonState();
                }
            }
        }
    }
}
