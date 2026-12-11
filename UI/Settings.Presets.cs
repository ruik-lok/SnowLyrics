using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

using MediaFontFamily = System.Windows.Media.FontFamily;
using ShapePath = System.Windows.Shapes.Path;

namespace SnowLyricsApp
{
    public partial class SettingsWindow
    {
        private FrameworkElement BuildPresetsPage()
        {
            var panel = new StackPanel();

            // ==================== Card 1: Recommended Presets ====================
            var cardRecBody = new StackPanel();
            var recGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 2, 0, 2) };
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "莫奈极光无框",
                "经典极光",
                "Folia 莫奈弹簧 · 青紫极光渐变 · 42px 高发光无底框",
                "PalAuroraOn", "PalAuroraEnd", "aurora", -6));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "晴空窗景电影感",
                "蓝天/动漫",
                "壁纸取色融合 + 无感柔光底托 · 天青微倾电影字幕",
                "PalSkyOn", "PalSkyEnd", "sky", -2));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "清墨浅底",
                "纯白/极简",
                "深海墨青高对比字 · 自动感应亮底 · 浅色背景专属",
                "PalInkOn", "PalInkEnd", "ink", 0));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "森系暖阳",
                "绿植/治愈",
                "Folia 绘光 · 奶油绿光渐变 + 取色融合 · 绿植窗景",
                "PalForestOn", "PalForestEnd", "forest", 0));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "落日余晖",
                "晚霞/暖调",
                "Folia 绘光 · 暖金珊瑚渐变 + 柔光底托 · 夕阳晚霞",
                "PalSunsetOn", "PalSunsetEnd", "sunset", 0));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "镜台灵魂出窍",
                "深海/3D",
                "Folia 镜台 3D 景深 · 灵魂出窍残影 · 立体层次无底框",
                "PalIceOn", "PalAuroraOn", "diorama", -10));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "赛博霓虹夜",
                "暗黑/夜景",
                "Folia 镜台 · 电光青粉高发光 · 城市霓虹夜景",
                "PalCyberOn", "PalCyberEnd", "cyber", 0));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "绘光香槟舞台",
                "暖调室内",
                "Folia 绘光微弧滑入 · 暖金香槟高光 · 浮光微尘",
                "PalWarmOn", "PalSunsetGlow", "warm", 0));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "青绿竖排诗词",
                "古风/竖排",
                "竖排诗词卷轴 · 朱雀仿宋 + 旋转黑胶 + 樱花落瓣",
                "PalMintOn", "PalForestEnd", "vertical", 0));
            recGrid.Children.Add(MakeRecommendedPresetCard(
                "黑胶频谱流光",
                "黑胶/频谱",
                "旋转黑胶角标 + 24 柱流光频谱条 · 专辑封面取色融合",
                "PalAuroraOn", "PalAuroraEnd", "vinyl", -6));
            cardRecBody.Children.Add(recGrid);
            panel.Children.Add(MakeSectionCard("精选推荐预设", "10 套不同壁纸调校的场景方案，含微缩壁纸融合预览", cardRecBody, null, true, true, "presets"));

            // ==================== Card 2: All Local Presets & Backup ====================
            var cardLocalBody = new StackPanel();
            var presetBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnSavePre = new Button { Content = "保存当前为预设", Style = (Style)FindResource("SubtleGhostButtonStyle") };
            btnSavePre.Click += (s, e) => OpenSavePresetDialog();
            var btnImpPre = new Button { Content = "导入", Style = (Style)FindResource("SubtleGhostButtonStyle"), Margin = new Thickness(2, 0, 0, 0) };
            btnImpPre.Click += (s, e) =>
            {
                var dlg = new OpenFileDialog { Filter = "SnowLyrics 主题预设 (*.snowtheme)|*.snowtheme|所有文件 (*.*)|*.*" };
                if (dlg.ShowDialog() == true)
                {
                    _host.ImportPresetFile(dlg.FileName);
                    SyncFromHost();
                }
            };
            var btnExpPre = new Button { Content = "导出", Style = (Style)FindResource("SubtleGhostButtonStyle"), Margin = new Thickness(2, 0, 0, 0) };
            btnExpPre.Click += (s, e) =>
            {
                var dlg = new SaveFileDialog { Filter = "SnowLyrics 主题预设 (*.snowtheme)|*.snowtheme", FileName = "我的雪夜主题.snowtheme" };
                if (dlg.ShowDialog() == true) _host.ExportPresetToFile(dlg.FileName);
            };
            presetBtns.Children.Add(btnSavePre);
            presetBtns.Children.Add(btnImpPre);
            presetBtns.Children.Add(btnExpPre);

            _presetWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            RebuildPresetPills();
            cardLocalBody.Children.Add(MakeFormRow("全部预设", _presetWrap, 4));
            panel.Children.Add(MakeSectionCard("全部本地预设与备份", "保存个人自定义方案，或导入导出 .snowtheme 分享文件", cardLocalBody, presetBtns, true, false, "layers"));

            return panel;
        }

        private LinearGradientBrush MakeResLinearGradient(string key1, string key2, double angleDeg)
        {
            var c1Obj = TryFindResource(key1);
            var c2Obj = TryFindResource(key2);
            if (c1Obj is Color && c2Obj is Color)
                return new LinearGradientBrush((Color)c1Obj, (Color)c2Obj, angleDeg);
            return new LinearGradientBrush(Colors.SlateGray, Colors.DarkSlateGray, angleDeg);
        }

        private Border BuildSceneMiniaturePreview(string sceneKind, string c1Key, string c2Key, double tiltDeg)
        {
            var frame = new Border
            {
                CornerRadius = new CornerRadius(9),
                Height = 68,
                Margin = new Thickness(0, 0, 0, 10),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            frame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var canvasGrid = new Grid { ClipToBounds = true };

            if (sceneKind == "sky")
            {
                canvasGrid.Background = MakeResLinearGradient("ScSkyBg1", "ScSkyBg2", 75);
                var cloud = new ShapePath
                {
                    Data = Geometry.Parse("M-8,68 L-8,46 C8,34 30,36 42,46 C58,34 86,34 102,44 C126,28 158,32 174,44 C194,35 224,38 242,48 L270,48 L270,68 Z"),
                    Stretch = Stretch.Fill,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Height = 32
                };
                cloud.SetResourceReference(ShapePath.FillProperty, "ScSkyCloudBrush");
                canvasGrid.Children.Add(cloud);

                var halo = new Border
                {
                    Width = 200,
                    Height = 48,
                    CornerRadius = new CornerRadius(24),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var cHalo = TryFindResource("ScHaloBg");
                Color haloCol = (cHalo is Color) ? (Color)cHalo : Colors.Transparent;
                var rg = new RadialGradientBrush
                {
                    GradientOrigin = new Point(0.5, 0.5),
                    Center = new Point(0.5, 0.5),
                    RadiusX = 0.5,
                    RadiusY = 0.5,
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(haloCol, 0.0),
                        new GradientStop(Color.FromArgb((byte)(haloCol.A / 2), haloCol.R, haloCol.G, haloCol.B), 0.55),
                        new GradientStop(Color.FromArgb(0, haloCol.R, haloCol.G, haloCol.B), 1.0)
                    }
                };
                rg.Freeze();
                halo.Background = rg;
                canvasGrid.Children.Add(halo);
            }
            else if (sceneKind == "ink")
            {
                canvasGrid.Background = MakeResLinearGradient("ScInkBg1", "ScInkBg2", 65);
                var hills = new ShapePath
                {
                    Data = Geometry.Parse("M0,68 L0,50 Q55,34 118,48 T260,42 L260,68 Z"),
                    Stretch = Stretch.Fill,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Height = 28,
                    Opacity = 0.45
                };
                hills.SetResourceReference(ShapePath.FillProperty, "ScInkMountBrush");
                canvasGrid.Children.Add(hills);
            }
            else if (sceneKind == "forest")
            {
                canvasGrid.Background = MakeResLinearGradient("ScForestBg1", "ScForestBg2", 45);
                var canopy = new ShapePath
                {
                    Data = Geometry.Parse("M0,0 L125,0 C110,20 75,32 45,26 C25,40 10,44 0,40 Z"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Width = 130,
                    Height = 42
                };
                canopy.SetResourceReference(ShapePath.FillProperty, "ScForestLeafBrush");
                canvasGrid.Children.Add(canopy);
            }
            else if (sceneKind == "sunset")
            {
                canvasGrid.Background = MakeResLinearGradient("ScSunsetBg1", "ScSunsetBg2", 80);
                var sunGlow = new Ellipse
                {
                    Width = 54,
                    Height = 54,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 18, -14)
                };
                sunGlow.SetResourceReference(Ellipse.FillProperty, "ScSunsetSunBrush");
                canvasGrid.Children.Add(sunGlow);
            }
            else if (sceneKind == "diorama")
            {
                canvasGrid.Background = MakeResLinearGradient("ScDioramaBg1", "ScDioramaBg2", 55);
                var gridPath = new ShapePath
                {
                    Data = Geometry.Parse("M0,56 L260,56 M16,68 L74,40 M66,68 L104,40 M130,68 L130,40 M194,68 L156,40 M244,68 L186,40"),
                    StrokeThickness = 1,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Height = 30
                };
                gridPath.SetResourceReference(ShapePath.StrokeProperty, "ScDioramaGridBrush");
                canvasGrid.Children.Add(gridPath);
            }
            else if (sceneKind == "cyber")
            {
                canvasGrid.Background = MakeResLinearGradient("ScCyberBg1", "ScCyberBg2", 35);
                var skyline = new ShapePath
                {
                    Data = Geometry.Parse("M0,68 L0,46 L22,46 L22,36 L44,36 L44,50 L72,50 L72,30 L96,30 L96,48 L128,48 L128,38 L156,38 L156,52 L192,52 L192,34 L218,34 L218,48 L260,48 L260,68 Z"),
                    Stretch = Stretch.Fill,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Height = 32,
                    Opacity = 0.35
                };
                skyline.SetResourceReference(ShapePath.FillProperty, "ScCyberNeonBrush");
                canvasGrid.Children.Add(skyline);
            }
            else if (sceneKind == "warm")
            {
                canvasGrid.Background = MakeResLinearGradient("ScWarmBg1", "ScWarmBg2", 65);
                var beam = new ShapePath
                {
                    Data = Geometry.Parse("M110,0 L150,0 L215,68 L45,68 Z"),
                    Stretch = Stretch.Fill
                };
                beam.SetResourceReference(ShapePath.FillProperty, "ScWarmBeamBrush");
                canvasGrid.Children.Add(beam);
            }
            else if (sceneKind == "vertical")
            {
                canvasGrid.Background = MakeResLinearGradient("ScForestBg1", "ScForestBg2", 55);
                var hills = new ShapePath
                {
                    Data = Geometry.Parse("M0,68 L0,48 Q60,30 130,44 T260,36 L260,68 Z"),
                    Stretch = Stretch.Fill,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Height = 30
                };
                hills.SetResourceReference(ShapePath.FillProperty, "ScForestLeafBrush");
                canvasGrid.Children.Add(hills);

                var vertRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var colNext = new TextBlock
                {
                    Text = "天\n青\n色\n等\n烟",
                    FontSize = 8.5,
                    LineHeight = 9.5,
                    Margin = new Thickness(0, 4, 8, 0),
                    Opacity = 0.78
                };
                colNext.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
                var colMain = new TextBlock
                {
                    Text = "月\n色\n入\n窗\n来",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    LineHeight = 11.5,
                    Foreground = MakeResLinearGradient(c1Key, c2Key, 90)
                };
                vertRow.Children.Add(colNext);
                vertRow.Children.Add(colMain);
                canvasGrid.Children.Add(vertRow);
                frame.Child = canvasGrid;
                return frame;
            }
            else if (sceneKind == "vinyl")
            {
                canvasGrid.Background = MakeResLinearGradient("ScAuroraBg1", "ScAuroraBg2", 45);
                var bars = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, 5)
                };
                int[] hs = new[] { 4, 7, 11, 14, 10, 15, 9, 12, 6, 4 };
                for (int bi = 0; bi < hs.Length; bi++)
                {
                    var bar = new Border
                    {
                        Width = 3,
                        Height = hs[bi],
                        CornerRadius = new CornerRadius(1.5),
                        Margin = new Thickness(1.5, 0, 1.5, 0),
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Background = MakeResLinearGradient(c1Key, c2Key, 90)
                    };
                    bars.Children.Add(bar);
                }
                canvasGrid.Children.Add(bars);

                var disc = new Border
                {
                    Width = 18,
                    Height = 18,
                    CornerRadius = new CornerRadius(9),
                    BorderThickness = new Thickness(1.5),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(14, 12, 0, 0)
                };
                disc.SetResourceReference(Border.BackgroundProperty, "CardBrush");
                disc.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                canvasGrid.Children.Add(disc);
            }
            else
            {
                canvasGrid.Background = MakeResLinearGradient("ScAuroraBg1", "ScAuroraBg2", 45);
                var wave = new ShapePath
                {
                    Data = Geometry.Parse("M0,48 Q65,18 130,38 T260,26 L260,68 L0,68 Z"),
                    Stretch = Stretch.Fill,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Height = 40
                };
                wave.SetResourceReference(ShapePath.FillProperty, "ScAuroraWaveBrush");
                canvasGrid.Children.Add(wave);
            }

            var lyricGroup = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (Math.Abs(tiltDeg) > 0.1)
            {
                lyricGroup.RenderTransformOrigin = new Point(0.5, 0.5);
                var tg = new TransformGroup();
                if (Math.Abs(tiltDeg) >= 5)
                    tg.Children.Add(new SkewTransform(tiltDeg * 0.45, 0));
                else
                    tg.Children.Add(new RotateTransform(tiltDeg));
                lyricGroup.RenderTransform = tg;
            }

            var sampleStack = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            if (sceneKind == "sky" || sceneKind == "sunset" || sceneKind == "forest")
            {
                var shadowTxt = new TextBlock
                {
                    Text = "风轻扬夏未央",
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 1.2, 0, 0)
                };
                shadowTxt.SetResourceReference(TextBlock.ForegroundProperty, "ScSkyShadowBrush");
                sampleStack.Children.Add(shadowTxt);
            }

            var mainTxt = new TextBlock
            {
                Text = "风轻扬夏未央",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = MakeResLinearGradient(c1Key, c2Key, 0)
            };
            sampleStack.Children.Add(mainTxt);
            lyricGroup.Children.Add(sampleStack);

            var subTxt = new TextBlock
            {
                Text = "林荫路单车响 · 场景融合示意",
                FontSize = 9.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0),
                Opacity = 0.88
            };
            subTxt.SetResourceReference(TextBlock.ForegroundProperty, sceneKind == "ink" ? "Ink2Brush" : "OnAccentBrush");
            lyricGroup.Children.Add(subTxt);

            canvasGrid.Children.Add(lyricGroup);
            frame.Child = canvasGrid;
            return frame;
        }

        private Border MakeRecommendedPresetCard(string presetName, string badgeText, string desc, string c1Key, string c2Key, string sceneKind, double tiltDeg)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(12, 12, 12, 12),
                Margin = new Thickness(4, 4, 4, 4)
            };
            card.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var st = new StackPanel();
            st.Children.Add(BuildSceneMiniaturePreview(sceneKind, c1Key, c2Key, tiltDeg));

            var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var swatch = new Border
            {
                Width = 24,
                Height = 12,
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var c1Obj = TryFindResource(c1Key);
            var c2Obj = TryFindResource(c2Key);
            if (c1Obj is Color && c2Obj is Color)
                swatch.Background = new LinearGradientBrush((Color)c1Obj, (Color)c2Obj, 0);
            else
                swatch.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            DockPanel.SetDock(swatch, Dock.Left);
            hdr.Children.Add(swatch);

            var badge = new Border
            {
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            var badgeTb = new TextBlock { Text = badgeText, FontSize = 10.5, FontWeight = FontWeights.SemiBold };
            badgeTb.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            badge.Child = badgeTb;
            DockPanel.SetDock(badge, Dock.Right);
            hdr.Children.Add(badge);

            var titleTb = new TextBlock
            {
                Text = presetName,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titleTb.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            hdr.Children.Add(titleTb);
            st.Children.Add(hdr);

            var descTb = new TextBlock
            {
                Text = desc,
                FontSize = 11.5,
                LineHeight = 16.5,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 33,
                Margin = new Thickness(0, 0, 0, 9)
            };
            descTb.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            st.Children.Add(descTb);

            var btn = new Button
            {
                Content = "一键应用",
                Padding = new Thickness(12, 5, 12, 5),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            string targetPreset = presetName;
            btn.Click += (s, e) =>
            {
                _host.ApplyNamedPreset(targetPreset);
                SyncFromHost();
            };
            st.Children.Add(btn);

            card.Child = st;
            _recPresetCards[presetName] = card;
            _recPresetBtns[presetName] = btn;
            return card;
        }

        private void UpdateRecommendedCardStates()
        {
            if (_host == null || _host.Config == null || _recPresetCards.Count == 0) return;
            var cfg = _host.Config;
            string active = (cfg.ActivePresetName ?? "").Trim();
            if (string.IsNullOrEmpty(active) || !_recPresetCards.ContainsKey(active))
            {
                active = "";
            }

            foreach (var kv in _recPresetCards)
            {
                bool isCur = string.Equals(kv.Key, active, StringComparison.OrdinalIgnoreCase);
                kv.Value.SetResourceReference(Border.BorderBrushProperty, isCur ? "AccentBrush" : "LineBrush");
                kv.Value.SetResourceReference(Border.BackgroundProperty, isCur ? "CardBrush" : "Paper2Brush");
                Button b;
                if (_recPresetBtns.TryGetValue(kv.Key, out b))
                {
                    b.Content = isCur ? "使用中" : "一键应用";
                    b.Style = (Style)FindResource(isCur ? "AccentButtonStyle" : "SubtleGhostButtonStyle");
                }
            }
        }

        private void RebuildPresetPills()
        {
            if (_presetWrap == null) return;
            _presetWrap.Children.Clear();
            var names = _host.GetSavedPresetNames();
            if (names.Count == 0)
            {
                var empty = new TextBlock { Text = "暂无保存的预设 · 点击右上角「保存当前为预设」创建", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
                _presetWrap.Children.Add(empty);
                return;
            }
            string[] featuredOrder = new[]
            {
                "莫奈极光无框", "晴空窗景电影感", "清墨浅底", "森系暖阳",
                "落日余晖", "镜台灵魂出窍", "赛博霓虹夜", "绘光香槟舞台"
            };
            var ordered = new System.Collections.Generic.List<string>();
            var featuredSet = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string fn in featuredOrder)
            {
                featuredSet.Add(fn);
                if (names.Contains(fn)) ordered.Add(fn);
            }
            foreach (string n in names)
            {
                if (!featuredSet.Contains(n)) ordered.Add(n);
            }

            string curPreset = (_host.Config != null ? _host.Config.ActivePresetName : "") ?? "";
            foreach (string name in ordered)
            {
                string pName = name;
                bool isActive = string.Equals(pName, curPreset, StringComparison.OrdinalIgnoreCase);
                bool isFeatured = featuredSet.Contains(pName);
                var btn = new Button
                {
                    Content = pName,
                    Padding = new Thickness(10, 4, 10, 4),
                    Margin = new Thickness(0, 2, 6, 2),
                    FontSize = 12,
                    ToolTip = isFeatured
                        ? "精选场景预设 · 点击即刻切换（保留当前 3D 空间姿态）"
                        : "本地/自定义预设 · 点击即刻切换（保留当前 3D 空间姿态）",
                    Style = (Style)FindResource(isActive ? "AccentButtonStyle" : "SubtleGhostButtonStyle")
                };
                btn.Click += (s, e) =>
                {
                    _host.ApplyNamedPreset(pName);
                    SyncFromHost();
                };
                _presetWrap.Children.Add(btn);
            }
        }

        private void OpenSavePresetDialog()
        {
            var dlg = new Window
            {
                Title = "保存为个人主题预设",
                Width = 380,
                Height = 205,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                FontFamily = new MediaFontFamily("Microsoft YaHei UI"),
                ResizeMode = ResizeMode.NoResize
            };
            dlg.Resources.MergedDictionaries.Add(Resources.MergedDictionaries[0]);
            dlg.SetResourceReference(BackgroundProperty, "PaperBrush");
            dlg.SetResourceReference(ForegroundProperty, "InkBrush");
            if (Icon != null) dlg.Icon = Icon;
            dlg.SourceInitialized += (ds, de) => ApplyWin11Chrome(dlg);

            var st = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
            st.Children.Add(MakeSectionHeader("输入预设名称", "保存当前皮肤、配色渐变、字体、字号与动效为 .snowtheme"));
            var tb = new TextBox { Height = 34, Text = "我的雪夜预设", VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 6) };
            st.Children.Add(tb);

            var errTb = new TextBlock { FontSize = 11.5, Margin = new Thickness(2, 0, 0, 8), Visibility = Visibility.Collapsed };
            errTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            st.Children.Add(errTb);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnCancel = new Button { Content = "取消", Margin = new Thickness(0, 0, 8, 0) };
            btnCancel.Click += (s, e) => dlg.Close();
            var btnOk = new Button { Content = "保存预设", Style = (Style)FindResource("AccentButtonStyle") };
            btnOk.Click += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(tb.Text))
                {
                    errTb.Text = "请输入有效的预设名称";
                    errTb.Visibility = Visibility.Visible;
                    return;
                }
                if (_host.SaveCurrentAsPreset(tb.Text))
                {
                    SyncFromHost();
                    dlg.Close();
                }
                else
                {
                    errTb.Text = "保存失败，请检查名称是否包含非法字符或权限受限";
                    errTb.Visibility = Visibility.Visible;
                }
            };
            row.Children.Add(btnCancel);
            row.Children.Add(btnOk);
            st.Children.Add(row);
            dlg.Content = st;
            dlg.ShowDialog();
        }
    }
}
