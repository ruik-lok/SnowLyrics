using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SnowLyricsApp
{
    public partial class SettingsWindow
    {
        private FrameworkElement BuildScenePage()
        {
            var panel = new StackPanel();

            // ==================== Module 1: Wallpaper Smart Adaptation ====================
            var wallBody = new StackPanel();
            var adaptItems = new List<Tuple<string, string>>
            {
                Tuple.Create("明暗自适应", "AutoContrast"),
                Tuple.Create("壁纸取色融合", "FullHarmony"),
                Tuple.Create("专辑封面流光", "AlbumArt")
            };
            var segAdapt = MakeSegmentedControl(adaptItems, "WallpaperAdaptGroup", _adaptRadios, mode =>
            {
                _lastNonOffAdaptMode = mode;
                _host.Config.WallpaperAdaptMode = mode;
                _host.ApplyAndSaveFromSettings(null);
                UpdateSceneVisuals();
                UpdateSummaryAside();
            });
            wallBody.Children.Add(MakeFormRow("适配策略", segAdapt, 10));

            _chkAmbientHalo = MakeFullSwitchRow(
                "无感柔光底托（晴空/浅底增强）",
                "在歌词背后铺一层边缘完全羽化的轻柔光晕，白昼云朵上也能看清小字且看不出边框",
                v =>
                {
                    _host.Config.AmbientHalo = v;
                    _host.ApplyAndSaveFromSettings(null);
                    UpdateSummaryAside();
                });
            wallBody.Children.Add(_chkAmbientHalo);
            wallBody.Children.Add(MakeRowDivider());

            // Visual backdrop sensing bar (sun/moon icon + live color swatch + brightness meter)
            var senseCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 4, 0, 2)
            };
            senseCard.SetResourceReference(Border.BackgroundProperty, "Paper2Brush");
            senseCard.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var senseGrid = new Grid();
            senseGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            senseGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            senseGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            senseGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });

            _backdropIconHost = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _backdropIconHost.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            _backdropIconHost.Child = MakeVectorIcon("moon", 14, "AccentBrush", 1.7);
            senseGrid.Children.Add(_backdropIconHost);

            _backdropColorSwatch = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _backdropColorSwatch.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            _backdropColorSwatch.SetResourceReference(Border.BorderBrushProperty, "LineStrongBrush");
            Grid.SetColumn(_backdropColorSwatch, 1);
            senseGrid.Children.Add(_backdropColorSwatch);

            _lblBackdropStatus = new TextBlock
            {
                Text = _host.BackdropStatusSummary,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            _lblBackdropStatus.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            Grid.SetColumn(_lblBackdropStatus, 2);
            senseGrid.Children.Add(_lblBackdropStatus);

            var lumaTrack = new Border
            {
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                VerticalAlignment = VerticalAlignment.Center,
                ClipToBounds = true
            };
            lumaTrack.SetResourceReference(Border.BackgroundProperty, "Paper3Brush");
            _backdropLumaBarFill = new Border
            {
                Width = 22,
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _backdropLumaBarFill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            lumaTrack.Child = _backdropLumaBarFill;
            Grid.SetColumn(lumaTrack, 3);
            senseGrid.Children.Add(lumaTrack);

            senseCard.Child = senseGrid;
            wallBody.Children.Add(MakeFormRow("背景感知", senseCard, 6));

            wallBody.Children.Add(MakeRowDivider());
            _chkAutoPresetLuma = MakeFullSwitchRow(
                "按壁纸明暗自动切换预设",
                "检测到浅色壁纸（亮度 ≥58%）或深色壁纸（亮度 ≤44%）时自动切换对应预设方案",
                v =>
                {
                    _host.Config.AutoSwitchPresetByLuma = v;
                    _host.ApplyAndSaveFromSettings(v ? "已开启明暗自动切预设" : "已关闭明暗自动切预设");
                    if (v) _host.TriggerBackdropSampleAsync(true);
                });
            wallBody.Children.Add(_chkAutoPresetLuma);

            var presetPairGrid = new Grid { Margin = new Thickness(0, 4, 0, 2) };
            presetPairGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presetPairGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            presetPairGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lightStack = new StackPanel();
            var lblLight = new TextBlock { Text = "浅色壁纸时使用", FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) };
            lblLight.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            _cmbLightPreset = new ComboBox { Height = 30, FontSize = 12, Padding = new Thickness(8, 3, 8, 3) };
            _cmbLightPreset.SetResourceReference(ComboBox.ForegroundProperty, "InkBrush");
            _cmbLightPreset.SetResourceReference(ComboBox.BackgroundProperty, "Paper2Brush");
            _cmbLightPreset.SetResourceReference(ComboBox.BorderBrushProperty, "LineStrongBrush");
            _cmbLightPreset.SelectionChanged += (s, e) =>
            {
                if (_suppressEvents) return;
                string sel = _cmbLightPreset.SelectedItem as string;
                if (!string.IsNullOrEmpty(sel))
                {
                    _host.Config.LightBgPresetName = sel;
                    _host.ApplyAndSaveFromSettings(null);
                    if (_host.Config.AutoSwitchPresetByLuma) _host.TriggerBackdropSampleAsync(true);
                }
            };
            lightStack.Children.Add(lblLight);
            lightStack.Children.Add(_cmbLightPreset);
            Grid.SetColumn(lightStack, 0);
            presetPairGrid.Children.Add(lightStack);

            var darkStack = new StackPanel();
            var lblDark = new TextBlock { Text = "深色壁纸时使用", FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) };
            lblDark.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            _cmbDarkPreset = new ComboBox { Height = 30, FontSize = 12, Padding = new Thickness(8, 3, 8, 3) };
            _cmbDarkPreset.SetResourceReference(ComboBox.ForegroundProperty, "InkBrush");
            _cmbDarkPreset.SetResourceReference(ComboBox.BackgroundProperty, "Paper2Brush");
            _cmbDarkPreset.SetResourceReference(ComboBox.BorderBrushProperty, "LineStrongBrush");
            _cmbDarkPreset.SelectionChanged += (s, e) =>
            {
                if (_suppressEvents) return;
                string sel = _cmbDarkPreset.SelectedItem as string;
                if (!string.IsNullOrEmpty(sel))
                {
                    _host.Config.DarkBgPresetName = sel;
                    _host.ApplyAndSaveFromSettings(null);
                    if (_host.Config.AutoSwitchPresetByLuma) _host.TriggerBackdropSampleAsync(true);
                }
            };
            darkStack.Children.Add(lblDark);
            darkStack.Children.Add(_cmbDarkPreset);
            Grid.SetColumn(darkStack, 2);
            presetPairGrid.Children.Add(darkStack);

            wallBody.Children.Add(MakeFormRow("明暗方案映射", presetPairGrid, 2));

            bool wallEnabledInit = !string.Equals(_host.Config.WallpaperAdaptMode ?? "Off", "Off", StringComparison.OrdinalIgnoreCase);
            if (wallEnabledInit) _lastNonOffAdaptMode = _host.Config.WallpaperAdaptMode;
            panel.Children.Add(MakeToggleModuleCard(
                "壁纸智能适配",
                "自动采样歌词下方壁纸亮度与主色，动态切换天光投影与柔和氛围",
                wallBody,
                "eyedropper",
                wallEnabledInit,
                on =>
                {
                    if (on)
                    {
                        string nextMode = string.IsNullOrEmpty(_lastNonOffAdaptMode) || _lastNonOffAdaptMode == "Off"
                            ? "FullHarmony"
                            : _lastNonOffAdaptMode;
                        _host.Config.WallpaperAdaptMode = nextMode;
                        RadioButton rb;
                        _suppressEvents = true;
                        if (_adaptRadios.TryGetValue(nextMode, out rb)) rb.IsChecked = true;
                        _suppressEvents = false;
                    }
                    else
                    {
                        if (!string.Equals(_host.Config.WallpaperAdaptMode ?? "Off", "Off", StringComparison.OrdinalIgnoreCase))
                            _lastNonOffAdaptMode = _host.Config.WallpaperAdaptMode;
                        _host.Config.WallpaperAdaptMode = "Off";
                    }
                    _host.ApplyAndSaveFromSettings(null);
                    UpdateSceneVisuals();
                    UpdateSummaryAside();
                },
                out _chkWallModule,
                out _setWallModuleExpanded));

            // ==================== Module 2: 3D Perspective Tilt ====================
            var body3d = new StackPanel();
            var btnReset3d = new Button { Content = "一键归零", Style = (Style)FindResource("SubtleGhostButtonStyle") };
            btnReset3d.Click += (s, e) =>
            {
                _host.Config.TiltY = 0;
                _host.Config.TiltX = 0;
                _host.Config.TiltZ = 0;
                _host.ApplyAndSaveFromSettings("已重置 3D 视角");
                _host.Flash3dAlignGuide();
                SyncFromHost();
            };

            // Compact 3D attitude indicator stage
            var stage3dWrap = new Border
            {
                CornerRadius = new CornerRadius(10),
                Height = 56,
                Margin = new Thickness(0, 0, 0, 10),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            stage3dWrap.SetResourceReference(Border.BackgroundProperty, "PreviewBgBrush");
            stage3dWrap.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var stage3dGrid = new Grid();
            var horizonLine = new Border
            {
                Height = 1,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(18, 0, 18, 0),
                Opacity = 0.25
            };
            horizonLine.SetResourceReference(Border.BackgroundProperty, "LyricOffBrush");
            stage3dGrid.Children.Add(horizonLine);

            _preview3dPlane = new Border
            {
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 4, 16, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _preview3dPlane.SetResourceReference(Border.BackgroundProperty, "PreviewPillBgBrush");
            _preview3dPlane.SetResourceReference(Border.BorderBrushProperty, "LyricOffBrush");

            _preview3dSkew = new SkewTransform(0, 0);
            _preview3dRot = new RotateTransform(0);
            _preview3dScale = new ScaleTransform(1, 1);
            var tg3d = new TransformGroup();
            tg3d.Children.Add(_preview3dScale);
            tg3d.Children.Add(_preview3dSkew);
            tg3d.Children.Add(_preview3dRot);
            _preview3dPlane.RenderTransform = tg3d;

            var p3dText = new TextBlock
            {
                Text = "歌名  ·  主歌词  ·  翻译平面",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
            p3dText.SetResourceReference(TextBlock.ForegroundProperty, "LyricOnBrush");
            _preview3dPlane.Child = p3dText;
            stage3dGrid.Children.Add(_preview3dPlane);
            stage3dWrap.Child = stage3dGrid;
            body3d.Children.Add(stage3dWrap);

            body3d.Children.Add(MakeSliderRow("横向 3D 偏角", "°", -35, 35, 1, out _sldTiltY, out _runTiltYVal, v =>
            {
                double deg = Math.Round(v);
                _runTiltYVal.Text = string.Format("{0:+0;-0;0}", (int)deg);
                _host.Config.TiltY = deg;
                _host.ApplyAndSaveFromSettings(null);
                _host.Flash3dAlignGuide();
                UpdateSceneVisuals();
                UpdateSummaryAside();
            }));
            body3d.Children.Add(MakeSliderRow("纵向俯仰角", "°", -25, 25, 1, out _sldTiltX, out _runTiltXVal, v =>
            {
                double deg = Math.Round(v);
                _runTiltXVal.Text = string.Format("{0:+0;-0;0}", (int)deg);
                _host.Config.TiltX = deg;
                _host.ApplyAndSaveFromSettings(null);
                _host.Flash3dAlignGuide();
                UpdateSceneVisuals();
                UpdateSummaryAside();
            }));
            body3d.Children.Add(MakeSliderRow("平面倾斜角", "°", -15, 15, 1, out _sldTiltZ, out _runTiltZVal, v =>
            {
                double deg = Math.Round(v);
                _runTiltZVal.Text = string.Format("{0:+0;-0;0}", (int)deg);
                _host.Config.TiltZ = deg;
                _host.ApplyAndSaveFromSettings(null);
                _host.Flash3dAlignGuide();
                UpdateSceneVisuals();
                UpdateSummaryAside();
            }));

            body3d.Children.Add(MakeRowDivider());
            var shadow3dItems = new List<Tuple<string, string>>
            {
                Tuple.Create("关闭", "Off"),
                Tuple.Create("悬浮投射", "Float"),
                Tuple.Create("立体浮雕", "Extrude"),
                Tuple.Create("斜投长影", "Floor"),
                Tuple.Create("柔光倒影", "Mirror"),
                Tuple.Create("光学色散", "Chroma")
            };
            var shadow3dLabelMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Off", "关闭" },
                { "Float", "悬浮投射" },
                { "Extrude", "立体浮雕" },
                { "Floor", "斜投长影" },
                { "Mirror", "柔光倒影" },
                { "Chroma", "光学色散" }
            };
            var segShadow3d = MakeSegmentedControl(shadow3dItems, "Shadow3dStyleGroup", _shadow3dStyleRadios, style =>
            {
                _host.Config.Shadow3dStyle = style;
                _host.Config.Enable3dCastShadow = !string.Equals(style, "Off", StringComparison.OrdinalIgnoreCase);
                if (_sld3dShadowDepth != null) _sld3dShadowDepth.IsEnabled = _host.Config.Enable3dCastShadow ?? true;
                string lbl;
                if (!shadow3dLabelMap.TryGetValue(style, out lbl)) lbl = style;
                _host.ApplyAndSaveFromSettings("3D 投影：" + lbl);
            }, false, true);
            body3d.Children.Add(MakeFormRow("空间投影风格", segShadow3d, 10));

            body3d.Children.Add(MakeSliderRow("投影深度 / 强度", "%", 20, 220, 10, out _sld3dShadowDepth, out _run3dShadowDepthVal, v =>
            {
                double pct = Math.Round(v);
                _run3dShadowDepthVal.Text = ((int)pct).ToString();
                _host.Config.Shadow3dDepth = pct / 100.0;
                _host.ApplyAndSaveFromSettings(null);
            }));

            bool has3dInit = Math.Abs(_host.Config.TiltY) > 0.1 || Math.Abs(_host.Config.TiltX) > 0.1 || Math.Abs(_host.Config.TiltZ) > 0.1;
            panel.Children.Add(MakeToggleModuleCard(
                "3D 空间透视",
                "整体倾斜歌名、主句与翻译平面，拖动时显示对齐参考线",
                body3d,
                "cube3d",
                has3dInit,
                on =>
                {
                    if (!on)
                    {
                        _host.Config.TiltY = 0;
                        _host.Config.TiltX = 0;
                        _host.Config.TiltZ = 0;
                        _host.ApplyAndSaveFromSettings("已关闭 3D 空间透视");
                        SyncFromHost();
                    }
                    else
                    {
                        if (Math.Abs(_host.Config.TiltY) < 0.1 && Math.Abs(_host.Config.TiltX) < 0.1 && Math.Abs(_host.Config.TiltZ) < 0.1)
                        {
                            _host.Config.TiltY = -12;
                            _host.ApplyAndSaveFromSettings(null);
                            SyncFromHost();
                        }
                        _host.Flash3dAlignGuide();
                    }
                    UpdateSceneVisuals();
                    UpdateSummaryAside();
                },
                out _chk3dModule,
                out _set3dModuleExpanded,
                btnReset3d));

            // ==================== Module 3: Ambient Particles ====================
            var particlesBody = new StackPanel();
            var particleItems = new List<Tuple<string, string>>
            {
                Tuple.Create("雪夜微尘", "Snow"),
                Tuple.Create("晴空浮光", "Sunbeam"),
                Tuple.Create("夏夜萤火", "Firefly"),
                Tuple.Create("落樱花瓣", "Sakura")
            };
            var particleLabelMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Snow", "雪夜微尘" },
                { "Sunbeam", "晴空浮光" },
                { "Firefly", "夏夜萤火" },
                { "Sakura", "落樱花瓣" }
            };
            var segParticles = MakeSegmentedControl(particleItems, "ParticleStyleGroup", _particleStyleRadios, ps =>
            {
                _host.Config.ParticleStyle = ps;
                string pLbl;
                if (!particleLabelMap.TryGetValue(ps, out pLbl)) pLbl = ps;
                _host.ApplyAndSaveFromSettings("氛围粒子：" + pLbl);
            }, false, true);
            particlesBody.Children.Add(MakeFormRow("粒子主题", segParticles, 8));

            var particlesNote = new TextBlock
            {
                Text = "已在歌词透明背景叠加轻盈氛围粒子，色系会随当前皮肤、壁纸主色或专辑封面自动融合。",
                FontSize = 11.5,
                LineHeight = 17,
                TextWrapping = TextWrapping.Wrap
            };
            particlesNote.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            particlesBody.Children.Add(particlesNote);
            panel.Children.Add(MakeToggleModuleCard(
                "飘雪 / 星尘氛围粒子",
                "切换雪夜微尘、晴空浮光、夏夜萤火或落樱花瓣",
                particlesBody,
                "snowflake",
                _host.Config.EnableParticles,
                on =>
                {
                    _host.Config.EnableParticles = on;
                    _host.ApplyAndSaveFromSettings(null);
                    UpdateSummaryAside();
                },
                out _chkParticlesModule,
                out _setParticlesModuleExpanded));

            // ==================== Module 4: Window Width & Quick Positioning ====================
            var posBody = new StackPanel();
            posBody.Children.Add(MakeSliderRow("窗口宽度", " px", 420, 1280, 20, out _sldWidth, out _runWidthVal, v =>
            {
                _runWidthVal.Text = ((int)v).ToString();
                _host.Config.Width = v;
                _host.ApplyAndSaveFromSettings(null);
            }));

            var posGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 6, 0, 0) };
            posGrid.Children.Add(MakeSyncBtn("❖ 雪夜窗景中央", () => _host.MoveToPreset("SnowWindow"), true));
            posGrid.Children.Add(MakeSyncBtn("⬆ 屏幕顶部居中", () => _host.MoveToPreset("Top")));
            posGrid.Children.Add(MakeSyncBtn("⬇ 屏幕底部居中", () => _host.MoveToPreset("Bottom")));
            posBody.Children.Add(MakeFormRow("快速定位", posGrid, 0));

            panel.Children.Add(MakeSectionCard("舞台尺寸与定位", "调整歌词舞台宽度及一键复位常用桌面位置", posBody, null, true, true, "layout"));

            return panel;
        }

        private void UpdateSceneVisuals()
        {
            if (_host == null || _host.Config == null) return;
            var cfg = _host.Config;

            if (_lblBackdropStatus != null)
                _lblBackdropStatus.Text = _host.BackdropStatusSummary;

            if (_backdropIconHost != null)
            {
                bool isLight = _host.BackdropHasSample && _host.BackdropTone == "light";
                _backdropIconHost.Child = MakeVectorIcon(isLight ? "sun" : "moon", 14, "AccentBrush", 1.7);
            }

            if (_backdropColorSwatch != null)
            {
                string[] parts = (_host.BackdropRgb ?? "64,148,226").Split(',');
                byte r = 64, g = 148, b = 226;
                if (parts.Length == 3)
                {
                    byte.TryParse(parts[0].Trim(), out r);
                    byte.TryParse(parts[1].Trim(), out g);
                    byte.TryParse(parts[2].Trim(), out b);
                }
                var br = new SolidColorBrush(Color.FromRgb(r, g, b));
                br.Freeze();
                _backdropColorSwatch.Background = br;
            }

            if (_backdropLumaBarFill != null)
            {
                double luma = _host.BackdropHasSample ? Math.Max(0.06, Math.Min(1.0, _host.BackdropLuma)) : 0.25;
                _backdropLumaBarFill.Width = Math.Round(86.0 * luma);
            }

            if (_preview3dSkew != null && _preview3dRot != null && _preview3dScale != null)
            {
                _preview3dSkew.AngleY = -cfg.TiltY * 0.36;
                _preview3dSkew.AngleX = cfg.TiltX * 0.45;
                _preview3dRot.Angle = cfg.TiltZ;
                _preview3dScale.ScaleX = Math.Max(0.74, 1.0 - Math.Abs(cfg.TiltY) * 0.005);
                _preview3dScale.ScaleY = Math.Max(0.78, 1.0 - Math.Abs(cfg.TiltX) * 0.006);
            }
        }

        private void RefreshLumaPresetCombos()
        {
            if (_host == null || (_cmbLightPreset == null && _cmbDarkPreset == null)) return;
            var names = _host.GetSavedPresetNames();
            if (_cmbLightPreset != null)
            {
                _cmbLightPreset.Items.Clear();
                for (int i = 0; i < names.Count; i++) _cmbLightPreset.Items.Add(names[i]);
                string curLight = _host.Config.LightBgPresetName ?? "浅色壁纸描边";
                if (names.Contains(curLight)) _cmbLightPreset.SelectedItem = curLight;
                else if (names.Count > 0) _cmbLightPreset.SelectedIndex = 0;
            }
            if (_cmbDarkPreset != null)
            {
                _cmbDarkPreset.Items.Clear();
                for (int i = 0; i < names.Count; i++) _cmbDarkPreset.Items.Add(names[i]);
                string curDark = _host.Config.DarkBgPresetName ?? "雪夜冰晶渐变";
                if (names.Contains(curDark)) _cmbDarkPreset.SelectedItem = curDark;
                else if (names.Count > 0) _cmbDarkPreset.SelectedIndex = 0;
            }
        }
    }
}
