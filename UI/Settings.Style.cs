using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

using MediaFontFamily = System.Windows.Media.FontFamily;
using IOPath = System.IO.Path;

namespace SnowLyricsApp
{
    public partial class SettingsWindow
    {
        private FrameworkElement BuildAppearancePage()
        {
            var outer = new Grid();
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 1. Pinned Dark Night Live Preview Card (zero DropShadowEffect for crisp text)
            var previewCard = new Border
            {
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 12, 18, 14),
                Margin = new Thickness(0, 0, 6, 14)
            };
            _previewCardBorder = previewCard;
            previewCard.SetResourceReference(Border.BackgroundProperty, "PreviewBgBrush");
            previewCard.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var pvOuter = new Grid();
            pvOuter.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            pvOuter.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var pvHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            pvHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pvHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pvHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var pvCap = new TextBlock
            {
                Text = "桌面实时预览",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.72
            };
            pvCap.SetResourceReference(TextBlock.ForegroundProperty, "LyricOffBrush");
            pvHeader.Children.Add(pvCap);

            _btnPreviewBackdrop = new Button
            {
                Content = "🌙 暗夜底板",
                Style = (Style)FindResource("SubtleGhostButtonStyle"),
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = 11,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _btnPreviewBackdrop.SetResourceReference(Button.ForegroundProperty, "LyricOnBrush");
            _btnPreviewBackdrop.SetResourceReference(Button.BackgroundProperty, "PreviewPillBgBrush");
            _btnPreviewBackdrop.Click += (s, e) =>
            {
                _previewLightSky = !_previewLightSky;
                _btnPreviewBackdrop.Content = _previewLightSky ? "☀ 晴空底板" : "🌙 暗夜底板";
                UpdateLivePreview();
            };
            Grid.SetColumn(_btnPreviewBackdrop, 1);
            pvHeader.Children.Add(_btnPreviewBackdrop);

            var fontPill = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            fontPill.SetResourceReference(Border.BackgroundProperty, "PreviewPillBgBrush");
            _lblActiveFontBadge = new TextBlock
            {
                Text = "当前：Noto Serif SC",
                FontSize = 11,
                Opacity = 0.88
            };
            _lblActiveFontBadge.SetResourceReference(TextBlock.ForegroundProperty, "LyricOnBrush");
            fontPill.Child = _lblActiveFontBadge;
            Grid.SetColumn(fontPill, 2);
            pvHeader.Children.Add(fontPill);
            pvOuter.Children.Add(pvHeader);

            var pvStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var pvGrid = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            _previewUnsung = new TextBlock
            {
                Text = "雪落无声  月照长空",
                FontSize = 24,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            TextOptions.SetTextFormattingMode(_previewUnsung, TextFormattingMode.Ideal);
            _previewUnsung.SetResourceReference(TextBlock.ForegroundProperty, "LyricOffBrush");

            var pvMask = new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0.5),
                EndPoint = new System.Windows.Point(1, 0.5),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop((System.Windows.Media.Color)FindResource("CardColor"), 0.0),
                    new GradientStop((System.Windows.Media.Color)FindResource("CardColor"), 0.50),
                    new GradientStop(Colors.Transparent, 0.58),
                    new GradientStop(Colors.Transparent, 1.0)
                }
            };
            _previewGlowLayer = new TextBlock
            {
                Text = "雪落无声  月照长空",
                FontSize = 24,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1.5, 0, 0),
                Opacity = 0.45,
                OpacityMask = pvMask
            };
            TextOptions.SetTextFormattingMode(_previewGlowLayer, TextFormattingMode.Ideal);
            _previewGlowLayer.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");

            _previewSung = new TextBlock
            {
                Text = "雪落无声  月照长空",
                FontSize = 24,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                OpacityMask = pvMask
            };
            TextOptions.SetTextFormattingMode(_previewSung, TextFormattingMode.Ideal);
            _previewSung.SetResourceReference(TextBlock.ForegroundProperty, "LyricOnBrush");

            pvGrid.Children.Add(_previewUnsung);
            pvGrid.Children.Add(_previewGlowLayer);
            pvGrid.Children.Add(_previewSung);
            pvStack.Children.Add(pvGrid);

            _previewNext = new TextBlock
            {
                Text = "下一句预告 · 拖动下方滑块即时同步到桌面",
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0),
                Opacity = 0.72
            };
            _previewNext.SetResourceReference(TextBlock.ForegroundProperty, "LyricOffBrush");
            pvStack.Children.Add(_previewNext);

            Grid.SetRow(pvStack, 1);
            pvOuter.Children.Add(pvStack);
            previewCard.Child = pvOuter;
            Grid.SetRow(previewCard, 0);
            outer.Children.Add(previewCard);

            // Scrollable Cards Area below pinned preview
            var panel = new StackPanel();

            // ==================== Card 1: Theme Skin & Color Palette ====================
            var card1Body = new StackPanel();
            var presetBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnSavePre = new Button { Content = "保存为预设", Style = (Style)FindResource("SubtleGhostButtonStyle") };
            btnSavePre.Click += (s, e) => OpenSavePresetDialog();
            var btnGoPre = new Button { Content = "预设工坊 →", Style = (Style)FindResource("SubtleGhostButtonStyle"), Margin = new Thickness(2, 0, 0, 0) };
            btnGoPre.Click += (s, e) => SwitchTab("Presets", true);
            presetBtns.Children.Add(btnSavePre);
            presetBtns.Children.Add(btnGoPre);

            var skins = _host.GetAvailableWebSkins();
            if (skins.Count > 0)
            {
                _skinSegHost = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RebuildSkinPills();
                card1Body.Children.Add(MakeFormRow("皮肤模板", _skinSegHost, 10));
            }

            var segPal = MakePaletteSegmentedControl();
            card1Body.Children.Add(MakeFormRow("主题配色", segPal, 12));

            var advBody = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var hexGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            hexGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hexGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hexStack = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var lblOn = new TextBlock { Text = "首色", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 4, 4) };
            lblOn.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            _dotHexOn = new Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 2, 4, 4), VerticalAlignment = VerticalAlignment.Center, StrokeThickness = 1 };
            _dotHexOn.SetResourceReference(Ellipse.StrokeProperty, "LineStrongBrush");
            _dotHexOn.SetResourceReference(Ellipse.FillProperty, "LyricOnBrush");
            _txtHexOn = new TextBox { Width = 72, Height = 28, FontFamily = new MediaFontFamily("Consolas"), FontSize = 11, ToolTip = "已唱首色 HEX", Margin = new Thickness(0, 2, 10, 4) };

            var lblEnd = new TextBlock { Text = "尾色", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 4, 4) };
            lblEnd.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            _dotHexOnEnd = new Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 2, 4, 4), VerticalAlignment = VerticalAlignment.Center, StrokeThickness = 1 };
            _dotHexOnEnd.SetResourceReference(Ellipse.StrokeProperty, "LineStrongBrush");
            _dotHexOnEnd.SetResourceReference(Ellipse.FillProperty, "AccentBrush");
            _txtHexOnEnd = new TextBox { Width = 72, Height = 28, FontFamily = new MediaFontFamily("Consolas"), FontSize = 11, ToolTip = "双色渐变尾色 HEX", Margin = new Thickness(0, 2, 10, 4) };

            var lblGl = new TextBlock { Text = "光晕", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 4, 4) };
            lblGl.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            _dotHexGlow = new Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 2, 4, 4), VerticalAlignment = VerticalAlignment.Center, StrokeThickness = 1 };
            _dotHexGlow.SetResourceReference(Ellipse.StrokeProperty, "LineStrongBrush");
            _dotHexGlow.SetResourceReference(Ellipse.FillProperty, "AccentBrush");
            _txtHexGlow = new TextBox { Width = 72, Height = 28, FontFamily = new MediaFontFamily("Consolas"), FontSize = 11, ToolTip = "发光色 HEX", Margin = new Thickness(0, 2, 8, 4) };

            _txtHexOn.KeyDown += (s, e) => { if (e.Key == Key.Enter) ApplyCustomHexInput(false); };
            _txtHexOnEnd.KeyDown += (s, e) => { if (e.Key == Key.Enter) ApplyCustomHexInput(true); };
            _txtHexGlow.KeyDown += (s, e) => { if (e.Key == Key.Enter) ApplyCustomHexInput(false); };
            _txtHexOn.LostFocus += (s, e) => ApplyCustomHexInput(false);
            _txtHexOnEnd.LostFocus += (s, e) => ApplyCustomHexInput(true);
            _txtHexGlow.LostFocus += (s, e) => ApplyCustomHexInput(false);

            hexStack.Children.Add(lblOn);
            hexStack.Children.Add(_dotHexOn);
            hexStack.Children.Add(_txtHexOn);
            hexStack.Children.Add(lblEnd);
            hexStack.Children.Add(_dotHexOnEnd);
            hexStack.Children.Add(_txtHexOnEnd);
            hexStack.Children.Add(lblGl);
            hexStack.Children.Add(_dotHexGlow);
            hexStack.Children.Add(_txtHexGlow);
            hexGrid.Children.Add(hexStack);

            _chkGradient = new CheckBox
            {
                Content = "双色渐变",
                Style = (Style)FindResource("BlueSwitchStyle"),
                MinHeight = 30,
                Width = 108,
                VerticalAlignment = VerticalAlignment.Center
            };
            _chkGradient.Checked += (s, e) => { if (!_suppressEvents) { _host.Config.UseCustomColors = true; _host.Config.UseGradientColor = true; _host.ApplyAndSaveFromSettings(null); UpdateLivePreview(); UpdateAdvCustomBadge(); } };
            _chkGradient.Unchecked += (s, e) => { if (!_suppressEvents) { _host.Config.UseGradientColor = false; _host.ApplyAndSaveFromSettings(null); UpdateLivePreview(); UpdateAdvCustomBadge(); } };
            Grid.SetColumn(_chkGradient, 1);
            hexGrid.Children.Add(_chkGradient);
            advBody.Children.Add(hexGrid);

            var skinBtns = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var btnCssLab = new Button { Content = "CSS 实时注入", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 2, 8, 2) };
            btnCssLab.Click += (s, e) => OpenCssLabDialog();
            var btnOpenSkin = new Button { Content = "打开皮肤目录", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 2, 8, 2) };
            btnOpenSkin.Click += (s, e) => _host.OpenCurrentSkinFolder();
            var btnNewSkin = new Button { Content = "+ 新建皮肤副本", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 2, 0, 2) };
            btnNewSkin.Click += (s, e) =>
            {
                _host.CreateCustomSkinCopy();
                SyncFromHost();
            };
            skinBtns.Children.Add(btnCssLab);
            skinBtns.Children.Add(btnOpenSkin);
            skinBtns.Children.Add(btnNewSkin);
            advBody.Children.Add(skinBtns);

            bool hasAdvCustom = _host.Config.Theme == "Custom" || !string.IsNullOrWhiteSpace(_host.Config.CustomCss);
            Border advPill; TextBlock advPillTxt;
            card1Body.Children.Add(MakeCollapsibleSection("高级调色与皮肤工程（HEX / 渐变 / CSS）", "已自定义", advBody, hasAdvCustom, out advPill, out advPillTxt));
            _advCustomBadgePill = advPill;
            _advCustomBadgeText = advPillTxt;
            UpdateAdvCustomBadge();

            panel.Children.Add(MakeSectionCard("主题与配色", "动态皮肤与色板预设", card1Body, presetBtns, true, true, "palette"));

            // ==================== Card 2: Typography & Open-Source Fonts ====================
            var card2Body = new StackPanel();
            var fontBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnAllFonts = new Button { Content = "本机字库…", Style = (Style)FindResource("SubtleGhostButtonStyle") };
            btnAllFonts.Click += (s, e) => OpenFontPickerDialog();
            var btnImpFont = new Button { Content = "+ 导入字体", Style = (Style)FindResource("SubtleGhostButtonStyle"), Margin = new Thickness(2, 0, 0, 0), ToolTip = "导入 .ttf / .otf / .woff2 到 E 盘（不污染 C 盘）" };
            btnImpFont.Click += (s, e) =>
            {
                var dlg = new OpenFileDialog { Filter = "字体文件 (*.ttf;*.otf;*.woff2)|*.ttf;*.otf;*.woff2|所有文件 (*.*)|*.*" };
                if (dlg.ShowDialog() == true)
                    _host.ImportCustomFontFile(dlg.FileName);
            };
            fontBtns.Children.Add(btnAllFonts);
            fontBtns.Children.Add(btnImpFont);

            _fontChipsWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            RebuildFontPills();
            card2Body.Children.Add(MakeFormRow("字体选择", _fontChipsWrap, 10));

            var weightItems = new List<Tuple<string, string>>
            {
                Tuple.Create("细体 300", "300"),
                Tuple.Create("常规 400", "400"),
                Tuple.Create("中等 500", "500"),
                Tuple.Create("粗体 700", "700")
            };
            var segWeight = MakeSegmentedControl(weightItems, "WeightGroup", _weightRadios, w =>
            {
                _host.Config.FontWeight = int.Parse(w);
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
            });
            card2Body.Children.Add(MakeFormRow("字体字重", segWeight, 0));

            panel.Children.Add(MakeSectionCard("字体与质感", "开源中文字体库，点选实时生效", card2Body, fontBtns, true, true, "font"));

            // ==================== Card 3: Size, Spacing, Alignment, Shadow & Glow ====================
            var card3Body = new StackPanel();
            card3Body.Children.Add(MakeSliderRow("主歌词字号", " px", 16, 88, 2, out _sldFontSize, out _runFontSizeVal, v =>
            {
                _runFontSizeVal.Text = Math.Round(v).ToString();
                _host.Config.FontSize = Math.Round(v, 1);
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
            }));
            card3Body.Children.Add(MakeSliderRow("副行字号比例", "%", 35, 70, 2, out _sldSubFontScale, out _runSubFontScaleVal, v =>
            {
                double pct = Math.Round(v);
                _runSubFontScaleVal.Text = ((int)pct).ToString();
                _host.Config.SubFontScale = pct / 100.0;
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
            }));
            card3Body.Children.Add(MakeSliderRow("歌词行间距", "%", 60, 160, 5, out _sldLineGapScale, out _runLineGapScaleVal, v =>
            {
                double pct = Math.Round(v);
                _runLineGapScaleVal.Text = ((int)pct).ToString();
                _host.Config.LineGapScale = pct / 100.0;
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
            }));
            card3Body.Children.Add(MakeSliderRow("字符间距", " px", -2, 20, 0.5, out _sldLetterSpace, out _runLetterSpaceVal, v =>
            {
                _runLetterSpaceVal.Text = string.Format("{0:0.0}", v);
                _host.Config.LetterSpacing = Math.Round(v, 2);
                _host.ApplyAndSaveFromSettings(null);
            }));
            card3Body.Children.Add(MakeSliderRow("外发光强度", "%", 0, 250, 10, out _sldGlow, out _runGlowVal, v =>
            {
                _runGlowVal.Text = Math.Round(v).ToString();
                _host.Config.GlowScale = Math.Round(v) / 100.0;
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
            }));
            card3Body.Children.Add(MakeSliderRow("未唱词浓度", "%", 15, 90, 5, out _sldUnsungOpacity, out _runUnsungOpacityVal, v =>
            {
                _runUnsungOpacityVal.Text = Math.Round(v).ToString();
                _host.Config.UnsungOpacity = Math.Round(v) / 100.0;
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
            }));
            card3Body.Children.Add(MakeSliderRow("整体透明度", "%", 15, 100, 5, out _sldOpacity, out _runOpacityVal, v =>
            {
                _runOpacityVal.Text = Math.Round(v).ToString();
                _host.Config.Opacity = Math.Round(v) / 100.0;
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
            }));

            card3Body.Children.Add(MakeRowDivider());
            var alignItems = new List<Tuple<string, string>>
            {
                Tuple.Create("居左", "Left"),
                Tuple.Create("居中", "Center"),
                Tuple.Create("居右", "Right")
            };
            var segAlign = MakeSegmentedControl(alignItems, "AlignGroup", _alignRadios, al =>
            {
                _host.Config.TextAlign = al;
                _host.ApplyAndSaveFromSettings(null);
                UpdateLivePreview();
            });
            card3Body.Children.Add(MakeFormRow("文字对齐", segAlign, 10));

            var shadowItems = new List<Tuple<string, string>>
            {
                Tuple.Create("柔影", "Soft"),
                Tuple.Create("立体描边", "Outline"),
                Tuple.Create("纯光无影", "None")
            };
            var segShadow = MakeSegmentedControl(shadowItems, "ShadowGroup", _shadowRadios, sh =>
            {
                _host.Config.TextShadowStyle = sh;
                _host.ApplyAndSaveFromSettings(null);
            });
            card3Body.Children.Add(MakeFormRow("文字阴影", segShadow, 2));

            panel.Children.Add(MakeSectionCard("排版、光晕与可读性", "字号字距、发光透明度以及文字对齐与阴影", card3Body, null, true, false, "sliders"));

            var innerScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 6, 0),
                Content = panel
            };
            _mainPageScroll = innerScroll;
            _pageScrolls["Appearance"] = innerScroll;
            Grid.SetRow(innerScroll, 1);
            outer.Children.Add(innerScroll);

            return outer;
        }

        private Border MakePaletteSegmentedControl()
        {
            var container = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            container.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            container.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var row = new WrapPanel();
            var specs = new[]
            {
                Tuple.Create("随皮肤", "Skin", (Brush)FindResource("PalSkinDotBrush")),
                Tuple.Create("冰蓝", "Ice", (Brush)new SolidColorBrush((System.Windows.Media.Color)FindResource("PalIceGlow"))),
                Tuple.Create("暖金", "Warm", (Brush)new SolidColorBrush((System.Windows.Media.Color)FindResource("PalWarmGlow"))),
                Tuple.Create("极光", "Mint", (Brush)new SolidColorBrush((System.Windows.Media.Color)FindResource("PalMintGlow"))),
                Tuple.Create("樱粉", "Sakura", (Brush)new SolidColorBrush((System.Windows.Media.Color)FindResource("PalSakuraGlow"))),
                Tuple.Create("冰晶渐变", "Aurora", (Brush)new LinearGradientBrush(
                    (System.Windows.Media.Color)FindResource("PalAuroraOn"),
                    (System.Windows.Media.Color)FindResource("PalAuroraEnd"), 0)),
                Tuple.Create("流金渐变", "Sunset", (Brush)new LinearGradientBrush(
                    (System.Windows.Media.Color)FindResource("PalSunsetOn"),
                    (System.Windows.Media.Color)FindResource("PalSunsetEnd"), 0))
            };

            _paletteRadios.Clear();
            foreach (var sp in specs)
            {
                string key = sp.Item2;
                var contentRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var dot = new Ellipse
                {
                    Width = 9,
                    Height = 9,
                    Fill = sp.Item3,
                    StrokeThickness = 0.8,
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                dot.SetResourceReference(Ellipse.StrokeProperty, "LineStrongBrush");
                contentRow.Children.Add(dot);
                contentRow.Children.Add(new TextBlock { Text = sp.Item1, VerticalAlignment = VerticalAlignment.Center });

                var rb = new RadioButton
                {
                    Content = contentRow,
                    GroupName = "PalGroup",
                    Style = (Style)FindResource("SegmentedItemStyle")
                };
                rb.Checked += (s, e) => { if (!_suppressEvents) ApplyPalettePreset(key); };
                _paletteRadios[key] = rb;
                row.Children.Add(rb);
            }

            container.Child = row;
            return container;
        }

        private void ApplyPalettePreset(string key)
        {
            if (key == "Skin")
            {
                _host.Config.UseCustomColors = false;
                _host.Config.UseGradientColor = false;
                _host.Config.Theme = "SnowWhite";
            }
            else if (key == "Aurora" || key == "Sunset")
            {
                _host.Config.UseCustomColors = true;
                _host.Config.UseGradientColor = true;
                _host.Config.Theme = key;
                _host.Config.CustomOnColor = ColorToHex((System.Windows.Media.Color)FindResource("Pal" + key + "On"));
                _host.Config.CustomOnEndColor = ColorToHex((System.Windows.Media.Color)FindResource("Pal" + key + "End"));
                _host.Config.CustomOffColor = ColorToHex((System.Windows.Media.Color)FindResource("Pal" + key + "Off"));
                _host.Config.CustomGlowColor = ColorToHex((System.Windows.Media.Color)FindResource("Pal" + key + "Glow"));
            }
            else
            {
                _host.Config.UseCustomColors = true;
                _host.Config.UseGradientColor = false;
                _host.Config.Theme = key;
                _host.Config.CustomOnColor = ColorToHex((System.Windows.Media.Color)FindResource("Pal" + key + "On"));
                _host.Config.CustomOffColor = ColorToHex((System.Windows.Media.Color)FindResource("Pal" + key + "Off"));
                _host.Config.CustomGlowColor = ColorToHex((System.Windows.Media.Color)FindResource("Pal" + key + "Glow"));
            }
            _host.ApplyAndSaveFromSettings(null);
            _suppressEvents = true;
            _lastHexOn = _host.Config.CustomOnColor ?? "";
            _lastHexOnEnd = _host.Config.CustomOnEndColor ?? "";
            _lastHexGlow = _host.Config.CustomGlowColor ?? "";
            if (_txtHexOn != null) _txtHexOn.Text = _lastHexOn;
            if (_txtHexOnEnd != null) _txtHexOnEnd.Text = _lastHexOnEnd;
            if (_txtHexGlow != null) _txtHexGlow.Text = _lastHexGlow;
            if (_chkGradient != null) _chkGradient.IsChecked = _host.Config.UseGradientColor;
            _suppressEvents = false;
            UpdateAdvCustomBadge();
            UpdateLivePreview();
        }

        private void UpdateAdvCustomBadge()
        {
            if (_advCustomBadgePill == null || _host == null || _host.Config == null) return;
            bool hasCustom = _host.Config.Theme == "Custom" || !string.IsNullOrWhiteSpace(_host.Config.CustomCss);
            _advCustomBadgePill.Visibility = hasCustom ? Visibility.Visible : Visibility.Collapsed;
            if (_advCustomBadgeText != null) _advCustomBadgeText.Text = hasCustom ? "已自定义" : "";
        }

        private void RebuildSkinPills()
        {
            if (_skinSegHost == null) return;
            var skins = _host.GetAvailableWebSkins();
            if (skins.Count == 0) return;
            var skinLabels = new Dictionary<string, string>
            {
                { "snow-night", "雪夜冷白" },
                { "warm-christmas", "圣诞暖金" },
                { "apple-glass", "苹果磨砂" },
                { "cinema-sub", "电影字幕" },
                { "neon-cyber", "赛博霓虹" },
                { "ink-poetry", "诗意月白" }
            };
            var skinItems = skins.Select(s => Tuple.Create(skinLabels.ContainsKey(s) ? skinLabels[s] : s, s)).ToList();
            bool prevSup = _suppressEvents;
            _suppressEvents = true;
            try
            {
                _skinRadios.Clear();
                _skinSegHost.Child = MakeSegmentedControl(skinItems, "SkinGroup", _skinRadios, sk => _host.SelectWebSkin(sk), false, true);
                RadioButton rb;
                if (_skinRadios.TryGetValue(_host.Config.WebSkinName ?? "snow-night", out rb)) rb.IsChecked = true;
            }
            finally
            {
                _suppressEvents = prevSup;
            }
        }

        private void RebuildFontPills()
        {
            if (_fontChipsWrap == null) return;
            _fontChipsWrap.Children.Clear();
            var cfg = _host.Config;
            string curFile = cfg.CustomFontFile ?? "";
            string curFam = cfg.FontFamily ?? "Noto Serif SC";

            var imported = _host.GetImportedFonts();
            foreach (var imp in imported)
            {
                string disp = imp.Item1;
                string file = imp.Item2;
                int dash = disp.IndexOf('-');
                string shortLabel = dash > 0 ? disp.Substring(0, dash) : disp;
                bool active = !string.IsNullOrEmpty(curFile) && string.Equals(curFile, file, StringComparison.OrdinalIgnoreCase);

                var btn = new Button
                {
                    Content = "✦ " + shortLabel,
                    ToolTip = "开源字体：" + disp + "（E 盘本地加载）",
                    Padding = new Thickness(11, 5, 11, 5),
                    Margin = new Thickness(0, 2, 6, 4),
                    FontSize = 12
                };
                if (active)
                {
                    btn.SetResourceReference(Button.BackgroundProperty, "AccentSoftBrush");
                    btn.SetResourceReference(Button.BorderBrushProperty, "AccentBrush");
                    btn.SetResourceReference(Button.ForegroundProperty, "AccentBrush");
                    btn.FontWeight = FontWeights.SemiBold;
                }
                btn.Click += (s, e) =>
                {
                    _host.Config.CustomFontFile = file;
                    _host.Config.FontFamily = disp;
                    _host.ApplyAndSaveFromSettings("已启用开源字体：" + shortLabel);
                    SyncFromHost();
                };
                _fontChipsWrap.Children.Add(btn);
            }

            var builtIn = new[]
            {
                Tuple.Create("思源宋体", "Noto Serif SC"),
                Tuple.Create("思源黑体", "Noto Sans SC"),
                Tuple.Create("微软雅黑", "Microsoft YaHei UI"),
                Tuple.Create("楷体", "KaiTi")
            };
            foreach (var bf in builtIn)
            {
                string label = bf.Item1;
                string fam = bf.Item2;
                bool active = string.IsNullOrEmpty(curFile) && string.Equals(curFam, fam, StringComparison.OrdinalIgnoreCase);
                var btn = new Button
                {
                    Content = label,
                    Padding = new Thickness(10, 5, 10, 5),
                    Margin = new Thickness(0, 2, 6, 4),
                    FontSize = 12
                };
                if (active)
                {
                    btn.SetResourceReference(Button.BackgroundProperty, "AccentSoftBrush");
                    btn.SetResourceReference(Button.BorderBrushProperty, "AccentBrush");
                    btn.SetResourceReference(Button.ForegroundProperty, "AccentBrush");
                    btn.FontWeight = FontWeights.SemiBold;
                }
                btn.Click += (s, e) =>
                {
                    _host.Config.CustomFontFile = "";
                    _host.Config.FontFamily = fam;
                    _host.ApplyAndSaveFromSettings(null);
                    SyncFromHost();
                };
                _fontChipsWrap.Children.Add(btn);
            }
        }

        private static bool CheckFontSupportsCjk(MediaFontFamily sf)
        {
            if (sf == null) return false;
            try
            {
                foreach (var tf in sf.GetTypefaces())
                {
                    GlyphTypeface gtf;
                    if (!tf.TryGetGlyphTypeface(out gtf) || gtf == null) continue;
                    return gtf.CharacterToGlyphMap.ContainsKey(0x6C38)
                        && gtf.CharacterToGlyphMap.ContainsKey(0x6B4C);
                }
            }
            catch { }
            return false;
        }

        private static List<Tuple<string, string, bool, int>> _cachedSysFonts;

        private static int GetFeaturedFontPriority(string disp, string src)
        {
            string combined = (disp ?? "") + "|" + (src ?? "");
            string[] featured = new[]
            {
                "霞鹜", "LXGW", "思源", "Noto", "得意黑", "Smiley", "朱雀", "小赖",
                "方正", "汉仪", "KaiTi", "楷体", "FangSong", "仿宋"
            };
            for (int i = 0; i < featured.Length; i++)
            {
                if (combined.IndexOf(featured[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return 100 - i;
            }
            return 0;
        }

        private static List<Tuple<string, string, bool, int>> GetSystemFontCatalog(bool forceRefresh)
        {
            if (!forceRefresh && _cachedSysFonts != null)
                return _cachedSysFonts;

            var zhKey = System.Windows.Markup.XmlLanguage.GetLanguage("zh-cn");
            var list = Fonts.SystemFontFamilies
                .Select(f =>
                {
                    string zh;
                    string disp = (f.FamilyNames.TryGetValue(zhKey, out zh) && !string.IsNullOrEmpty(zh)) ? zh : f.Source;
                    bool hasCjk = CheckFontSupportsCjk(f);
                    int pri = hasCjk ? GetFeaturedFontPriority(disp, f.Source) : -1;
                    return Tuple.Create(disp, f.Source, hasCjk, pri);
                })
                .GroupBy(x => x.Item2, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderByDescending(x => x.Item3)
                .ThenByDescending(x => x.Item4)
                .ThenBy(x => x.Item1)
                .ToList();

            _cachedSysFonts = list;
            return list;
        }

        private void OpenFontPickerDialog()
        {
            var dlg = new Window
            {
                Title = "本机全部字体与已导入字体",
                Width = 580,
                Height = 520,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                FontFamily = new MediaFontFamily("Microsoft YaHei UI"),
                ResizeMode = ResizeMode.CanMinimize
            };
            dlg.Resources.MergedDictionaries.Add(Resources.MergedDictionaries[0]);
            dlg.SetResourceReference(BackgroundProperty, "PaperBrush");
            dlg.SetResourceReference(ForegroundProperty, "InkBrush");
            if (Icon != null) dlg.Icon = Icon;
            dlg.SourceInitialized += (ds, de) => ApplyWin11Chrome(dlg);

            var dock = new DockPanel { Margin = new Thickness(16, 12, 16, 14) };
            var hdr = MakeSectionHeader("选择任意字体（支持实时中文样句预览）", "纯英文字体无中文字形会回退默认中文；已支持自动优先匹配含中文的本机与用户目录字体");
            DockPanel.SetDock(hdr, Dock.Top);
            dock.Children.Add(hdr);

            var filterRow = new Grid { Margin = new Thickness(0, 2, 0, 8) };
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var searchBox = new TextBox { Height = 32, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            Grid.SetColumn(searchBox, 0);
            filterRow.Children.Add(searchBox);

            bool onlyCjk = true;
            var filterBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnCjk = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 0), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
            var tbCjk = new TextBlock { Text = "中文字体", FontSize = 12, FontWeight = FontWeights.SemiBold };
            btnCjk.Child = tbCjk;
            var btnAll = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 0), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
            var tbAll = new TextBlock { Text = "全部本机", FontSize = 12 };
            btnAll.Child = tbAll;
            var btnRefresh = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 5, 8, 5), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
            btnRefresh.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            btnRefresh.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            var tbRefresh = new TextBlock { Text = "刷新", FontSize = 12 };
            tbRefresh.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            btnRefresh.Child = tbRefresh;
            var countTb = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            countTb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            filterBtns.Children.Add(btnCjk);
            filterBtns.Children.Add(btnAll);
            filterBtns.Children.Add(btnRefresh);
            filterBtns.Children.Add(countTb);
            Grid.SetColumn(filterBtns, 1);
            filterRow.Children.Add(filterBtns);

            DockPanel.SetDock(filterRow, Dock.Top);
            dock.Children.Add(filterRow);

            Action syncFilterStyle = () =>
            {
                btnCjk.SetResourceReference(Border.BackgroundProperty, onlyCjk ? "AccentSoftBrush" : "CardBrush");
                btnCjk.SetResourceReference(Border.BorderBrushProperty, onlyCjk ? "AccentBrush" : "LineBrush");
                tbCjk.SetResourceReference(TextBlock.ForegroundProperty, onlyCjk ? "AccentBrush" : "MutedBrush");
                tbCjk.FontWeight = onlyCjk ? FontWeights.SemiBold : FontWeights.Normal;

                btnAll.SetResourceReference(Border.BackgroundProperty, !onlyCjk ? "AccentSoftBrush" : "CardBrush");
                btnAll.SetResourceReference(Border.BorderBrushProperty, !onlyCjk ? "AccentBrush" : "LineBrush");
                tbAll.SetResourceReference(TextBlock.ForegroundProperty, !onlyCjk ? "AccentBrush" : "MutedBrush");
                tbAll.FontWeight = !onlyCjk ? FontWeights.SemiBold : FontWeights.Normal;
            };
            syncFilterStyle();

            var listBorder = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(4) };
            listBorder.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            listBorder.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            var listStack = new StackPanel();
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = listStack };
            listBorder.Child = scroll;
            dock.Children.Add(listBorder);

            var imported = _host.GetImportedFonts();
            var sysFonts = GetSystemFontCatalog(false);

            Action<string> renderList = null;
            renderList = kw =>
            {
                listStack.Children.Clear();
                string q = (kw ?? "").Trim();
                string curFontFile = _host.Config.CustomFontFile ?? "";
                string curFontFam = _host.Config.FontFamily ?? "";
                int totalMatched = 0;

                foreach (var imp in imported)
                {
                    if (!string.IsNullOrEmpty(q) && imp.Item1.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    totalMatched++;
                    string disp = imp.Item1;
                    string file = imp.Item2;
                    bool isSel = !string.IsNullOrEmpty(curFontFile) && string.Equals(curFontFile, file, StringComparison.OrdinalIgnoreCase);
                    var row = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand };
                    row.SetResourceReference(Border.BackgroundProperty, isSel ? "AccentSoftBrush" : "PaperBrush");
                    if (!isSel) row.Background = Brushes.Transparent;
                    var tb = new TextBlock { Text = (isSel ? "✓ [外部字体] " : "[外部字体] ") + disp, FontSize = 13, FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Medium };
                    tb.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                    row.Child = tb;
                    row.MouseEnter += (s, e) => { if (!isSel) row.SetResourceReference(Border.BackgroundProperty, "Paper2Brush"); };
                    row.MouseLeave += (s, e) => { if (!isSel) row.Background = Brushes.Transparent; };
                    row.MouseLeftButtonDown += (s, e) =>
                    {
                        _host.Config.CustomFontFile = file;
                        _host.Config.FontFamily = disp;
                        _host.ApplyAndSaveFromSettings("已启用外部字体：" + disp);
                        SyncFromHost();
                        renderList(searchBox.Text);
                    };
                    listStack.Children.Add(row);
                }

                int shown = 0;
                foreach (var sf in sysFonts)
                {
                    if (onlyCjk && string.IsNullOrEmpty(q) && !sf.Item3) continue;
                    if (onlyCjk && !string.IsNullOrEmpty(q) && !sf.Item3)
                    {
                        if (sf.Item1.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                            && sf.Item2.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    }
                    else if (!string.IsNullOrEmpty(q)
                        && sf.Item1.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                        && sf.Item2.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    totalMatched++;
                    if (++shown > 140) continue;

                    string label = sf.Item1;
                    string src = sf.Item2;
                    bool hasCjk = sf.Item3;
                    bool isFeatured = sf.Item4 > 0;
                    bool isSel = string.IsNullOrEmpty(curFontFile)
                        && (string.Equals(curFontFam, src, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(curFontFam, label, StringComparison.OrdinalIgnoreCase));

                    var row = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand };
                    if (isSel) row.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                    else row.Background = Brushes.Transparent;

                    var rowGrid = new Grid();
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var leftPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var tb = new TextBlock
                    {
                        Text = isSel ? ("✓ " + label) : (isFeatured ? ("✦ " + label) : label),
                        FontSize = 13,
                        FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Normal,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 240,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    tb.SetResourceReference(TextBlock.ForegroundProperty, isSel ? "AccentBrush" : "InkBrush");
                    leftPanel.Children.Add(tb);

                    if (!hasCjk)
                    {
                        var tagTb = new TextBlock
                        {
                            Text = " [仅拉丁]",
                            FontSize = 11,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(4, 0, 0, 0)
                        };
                        tagTb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                        leftPanel.Children.Add(tagTb);
                    }
                    Grid.SetColumn(leftPanel, 0);
                    rowGrid.Children.Add(leftPanel);

                    var sampleTb = new TextBlock
                    {
                        Text = hasCjk ? "风轻扬夏未央 · Melody" : "Melody · 123 (无中文)",
                        FontSize = 13.5,
                        FontFamily = new MediaFontFamily(src),
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(10, 0, 0, 0)
                    };
                    sampleTb.SetResourceReference(TextBlock.ForegroundProperty, hasCjk ? (isSel ? "AccentBrush" : "InkBrush") : "MutedBrush");
                    Grid.SetColumn(sampleTb, 1);
                    rowGrid.Children.Add(sampleTb);

                    row.Child = rowGrid;
                    row.MouseEnter += (s, e) => { if (!isSel) row.SetResourceReference(Border.BackgroundProperty, "Paper2Brush"); };
                    row.MouseLeave += (s, e) => { if (!isSel) row.Background = Brushes.Transparent; };
                    row.MouseLeftButtonDown += (s, e) =>
                    {
                        _host.Config.CustomFontFile = "";
                        _host.Config.FontFamily = src;
                        string note = hasCjk
                            ? ("已切换字体：" + label)
                            : ("已切换纯英文字体：" + label + "（中文将回退系统默认）");
                        _host.ApplyAndSaveFromSettings(note);
                        SyncFromHost();
                        renderList(searchBox.Text);
                    };
                    listStack.Children.Add(row);
                }

                countTb.Text = totalMatched + " 项";
            };

            btnCjk.MouseLeftButtonDown += (s, e) => { onlyCjk = true; syncFilterStyle(); renderList(searchBox.Text); };
            btnAll.MouseLeftButtonDown += (s, e) => { onlyCjk = false; syncFilterStyle(); renderList(searchBox.Text); };
            btnRefresh.MouseLeftButtonDown += (s, e) =>
            {
                sysFonts = GetSystemFontCatalog(true);
                renderList(searchBox.Text);
            };

            var filterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            filterTimer.Tick += (ts, te) =>
            {
                filterTimer.Stop();
                renderList(searchBox.Text);
            };
            searchBox.TextChanged += (s, e) =>
            {
                filterTimer.Stop();
                filterTimer.Start();
            };
            dlg.Closed += (ds, de) => filterTimer.Stop();
            renderList("");
            dlg.Content = dock;
            dlg.ShowDialog();
        }

        private void OpenCssLabDialog()
        {
            var dlg = new Window
            {
                Title = "CSS 实时注入实验室",
                Width = 540,
                Height = 400,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                FontFamily = new MediaFontFamily("Microsoft YaHei UI"),
                ResizeMode = ResizeMode.CanMinimize
            };
            dlg.Resources.MergedDictionaries.Add(Resources.MergedDictionaries[0]);
            dlg.SetResourceReference(BackgroundProperty, "PaperBrush");
            dlg.SetResourceReference(ForegroundProperty, "InkBrush");
            if (Icon != null) dlg.Icon = Icon;
            dlg.SourceInitialized += (ds, de) => ApplyWin11Chrome(dlg);

            var dock = new DockPanel { Margin = new Thickness(18, 14, 18, 16) };

            var header = MakeSectionHeader("自定义 CSS 注入（实时热生效）", "输入任意 CSS 规则覆盖当前皮肤，点击下方片段可一键插入");
            DockPanel.SetDock(header, Dock.Top);
            dock.Children.Add(header);

            var editor = new TextBox
            {
                Text = _host.Config.CustomCss ?? "",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top,
                FontFamily = new MediaFontFamily("Consolas"),
                FontSize = 12,
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 8, 0, 12)
            };

            var snipRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            var snippets = new[]
            {
                Tuple.Create("斜体文艺风", ".current { font-style: italic; }\n"),
                Tuple.Create("呼吸微光", "@keyframes breathe { 0%,100%{opacity:.88} 50%{opacity:1} }\n.current-wrap { animation: breathe 3s ease-in-out infinite; }\n"),
                Tuple.Create("半透明胶囊底", ".stage { background: rgba(12,18,32,0.48) !important; border: 1px solid rgba(255,255,255,0.14) !important; }\n"),
                Tuple.Create("隐藏底部悬停栏", ".toolbar { display: none !important; }\n")
            };
            foreach (var sn in snippets)
            {
                string code = sn.Item2;
                var b = new Button { Content = "+ " + sn.Item1, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 6) };
                b.Click += (s, e) =>
                {
                    editor.Text = (editor.Text ?? "") + code;
                    _host.Config.CustomCss = editor.Text;
                    _host.ApplyAndSaveFromSettings(null);
                    UpdateAdvCustomBadge();
                };
                snipRow.Children.Add(b);
            }
            DockPanel.SetDock(snipRow, Dock.Top);
            dock.Children.Add(snipRow);

            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnClear = new Button { Content = "清空 CSS", Style = (Style)FindResource("DangerButtonStyle"), Margin = new Thickness(0, 0, 8, 0) };
            btnClear.Click += (s, e) =>
            {
                editor.Text = "";
                _host.Config.CustomCss = "";
                _host.ApplyAndSaveFromSettings(null);
                UpdateAdvCustomBadge();
            };
            var btnApply = new Button { Content = "立即生效", Style = (Style)FindResource("AccentButtonStyle") };
            btnApply.Click += (s, e) =>
            {
                _host.Config.CustomCss = editor.Text ?? "";
                _host.ApplyAndSaveFromSettings("已注入自定义 CSS");
                UpdateAdvCustomBadge();
            };
            footer.Children.Add(btnClear);
            footer.Children.Add(btnApply);
            DockPanel.SetDock(footer, Dock.Bottom);
            dock.Children.Add(footer);

            dock.Children.Add(editor);
            dlg.Content = dock;
            dlg.ShowDialog();
        }

        private void ApplyCustomHexInput(bool fromEndBox)
        {
            if (_suppressEvents) return;
            string onH = (_txtHexOn.Text ?? "").Trim();
            string endH = _txtHexOnEnd != null ? (_txtHexOnEnd.Text ?? "").Trim() : "";
            string glH = (_txtHexGlow.Text ?? "").Trim();
            if (onH == _lastHexOn && endH == _lastHexOnEnd && glH == _lastHexGlow) return;

            bool changedOn = (onH != _lastHexOn) && IsValidHex(onH);
            bool changedEnd = (endH != _lastHexOnEnd) && IsValidHex(endH);
            bool changedGl = (glH != _lastHexGlow) && IsValidHex(glH);
            if (!changedOn && !changedEnd && !changedGl) return;

            _host.Config.UseCustomColors = true;
            _host.Config.Theme = "Custom";
            if (changedOn) _host.Config.CustomOnColor = onH;
            if (changedEnd)
            {
                _host.Config.CustomOnEndColor = endH;
                if (fromEndBox)
                {
                    _host.Config.UseGradientColor = true;
                    _suppressEvents = true;
                    if (_chkGradient != null) _chkGradient.IsChecked = true;
                    _suppressEvents = false;
                }
            }
            if (changedGl) _host.Config.CustomGlowColor = glH;

            _suppressEvents = true;
            foreach (var palRb in _paletteRadios.Values) palRb.IsChecked = false;
            _suppressEvents = false;

            _lastHexOn = _host.Config.CustomOnColor ?? "";
            _lastHexOnEnd = _host.Config.CustomOnEndColor ?? "";
            _lastHexGlow = _host.Config.CustomGlowColor ?? "";

            _host.ApplyAndSaveFromSettings(null);
            UpdateAdvCustomBadge();
            UpdateLivePreview();
        }

        private static bool IsValidHex(string s)
        {
            if (string.IsNullOrEmpty(s) || s[0] != '#' || (s.Length != 7 && s.Length != 9)) return false;
            try { ColorConverter.ConvertFromString(s); return true; } catch { return false; }
        }

        private static string ColorToHex(System.Windows.Media.Color c)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        private MediaFontFamily ResolvePreviewFontFamily(AppConfig cfg)
        {
            string key = (cfg.CustomFontFile ?? "") + "|" + (cfg.FontFamily ?? "");
            if (key == _cachedPreviewFontKey && _cachedPreviewFontFam != null) return _cachedPreviewFontFam;
            MediaFontFamily fam = null;
            if (!string.IsNullOrEmpty(cfg.CustomFontFile))
            {
                string ext = (IOPath.GetExtension(cfg.CustomFontFile) ?? "").ToLowerInvariant();
                if (ext == ".ttf" || ext == ".otf")
                {
                    try
                    {
                        string fontPath = IOPath.Combine(_host.FontsDirPath, cfg.CustomFontFile);
                        if (File.Exists(fontPath))
                            fam = Fonts.GetFontFamilies(new Uri(fontPath, UriKind.Absolute)).FirstOrDefault();
                    }
                    catch { fam = null; }
                }
            }
            if (fam == null) fam = new MediaFontFamily(cfg.FontFamily ?? "Noto Serif SC");
            _cachedPreviewFontKey = key;
            _cachedPreviewFontFam = fam;
            return fam;
        }

        private void UpdateLivePreview()
        {
            if (_previewSung == null) return;
            var cfg = _host.Config;
            var fam = ResolvePreviewFontFamily(cfg);
            _previewUnsung.FontFamily = fam;
            if (_previewGlowLayer != null) _previewGlowLayer.FontFamily = fam;
            _previewSung.FontFamily = fam;
            _previewNext.FontFamily = fam;

            double pFs = Math.Max(18, Math.Min(28, cfg.FontSize * 0.68));
            _previewUnsung.FontSize = pFs;
            if (_previewGlowLayer != null) _previewGlowLayer.FontSize = pFs;
            _previewSung.FontSize = pFs;

            var fw = cfg.FontWeight <= 300 ? FontWeights.Light : (cfg.FontWeight >= 700 ? FontWeights.Bold : (cfg.FontWeight == 400 ? FontWeights.Normal : FontWeights.Medium));
            _previewUnsung.FontWeight = fw;
            if (_previewGlowLayer != null) _previewGlowLayer.FontWeight = fw;
            _previewSung.FontWeight = fw;

            if (_previewCardBorder != null)
            {
                _previewCardBorder.SetResourceReference(Border.BackgroundProperty, _previewLightSky ? "PreviewSkyBgBrush" : "PreviewBgBrush");
                _previewCardBorder.SetResourceReference(Border.BorderBrushProperty, _previewLightSky ? "PreviewSkyBorderBrush" : "LineBrush");
            }

            if (cfg.UseCustomColors)
            {
                try
                {
                    if (IsValidHex(cfg.CustomOnColor))
                    {
                        var cOn = (System.Windows.Media.Color)ColorConverter.ConvertFromString(cfg.CustomOnColor);
                        var bOn = new SolidColorBrush(cOn);
                        bOn.Freeze();
                        if (_dotHexOn != null) _dotHexOn.Fill = bOn;
                        if (cfg.UseGradientColor && IsValidHex(cfg.CustomOnEndColor))
                        {
                            var cEnd = (System.Windows.Media.Color)ColorConverter.ConvertFromString(cfg.CustomOnEndColor);
                            var gBr = new LinearGradientBrush(cOn, cEnd, new System.Windows.Point(0, 0.5), new System.Windows.Point(1, 0.5));
                            gBr.Freeze();
                            _previewSung.Foreground = gBr;
                            var bEnd = new SolidColorBrush(cEnd);
                            bEnd.Freeze();
                            if (_dotHexOnEnd != null) _dotHexOnEnd.Fill = bEnd;
                        }
                        else
                        {
                            _previewSung.Foreground = bOn;
                        }
                    }
                    if (IsValidHex(cfg.CustomOffColor))
                    {
                        var bOff = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(cfg.CustomOffColor));
                        bOff.Freeze();
                        _previewUnsung.Foreground = bOff;
                    }
                    if (IsValidHex(cfg.CustomGlowColor))
                    {
                        var cGl = (System.Windows.Media.Color)ColorConverter.ConvertFromString(cfg.CustomGlowColor);
                        var bGl = new SolidColorBrush(cGl);
                        bGl.Freeze();
                        if (_previewGlowLayer != null)
                        {
                            if (_previewLightSky) _previewGlowLayer.SetResourceReference(TextBlock.ForegroundProperty, "PreviewSkyShadowBrush");
                            else _previewGlowLayer.Foreground = bGl;
                        }
                        if (_dotHexGlow != null) _dotHexGlow.Fill = bGl;
                    }
                }
                catch { }
            }
            else
            {
                _previewSung.SetResourceReference(TextBlock.ForegroundProperty, "LyricOnBrush");
                _previewUnsung.SetResourceReference(TextBlock.ForegroundProperty, "LyricOffBrush");
                if (_previewGlowLayer != null) _previewGlowLayer.SetResourceReference(TextBlock.ForegroundProperty, _previewLightSky ? "PreviewSkyShadowBrush" : "AccentBrush");
                if (_dotHexOn != null) _dotHexOn.SetResourceReference(Ellipse.FillProperty, "LyricOnBrush");
                if (_dotHexOnEnd != null) _dotHexOnEnd.SetResourceReference(Ellipse.FillProperty, "AccentBrush");
                if (_dotHexGlow != null) _dotHexGlow.SetResourceReference(Ellipse.FillProperty, "AccentBrush");
            }
            if (_previewNext != null)
            {
                double subScale = Math.Max(0.35, Math.Min(0.70, cfg.SubFontScale > 0.25 ? cfg.SubFontScale : 0.48));
                double gapScale = Math.Max(0.60, Math.Min(1.60, cfg.LineGapScale > 0.30 ? cfg.LineGapScale : 1.0));
                _previewNext.FontSize = Math.Max(10, Math.Min(18, pFs * subScale));
                _previewNext.Margin = new Thickness(0, Math.Round(6.0 * gapScale), 0, 0);
                _previewNext.Visibility = cfg.ShowNextLine ? Visibility.Visible : Visibility.Collapsed;
            }

            double gs = cfg.GlowScale >= 0 ? cfg.GlowScale : 1.0;
            if (_previewGlowLayer != null)
                _previewGlowLayer.Opacity = _previewLightSky ? 0.55 : (gs <= 0.01 ? 0.0 : Math.Min(0.65, 0.36 * gs) * cfg.Opacity);
            _previewSung.Opacity = cfg.Opacity;
            _previewUnsung.Opacity = cfg.Opacity * (cfg.UnsungOpacity > 0.05 ? cfg.UnsungOpacity : 0.54);
        }
    }
}
