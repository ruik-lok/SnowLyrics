using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using MediaFontFamily = System.Windows.Media.FontFamily;

namespace SnowLyricsApp
{
    public partial class SettingsWindow
    {
        private FrameworkElement BuildSystemPage()
        {
            var panel = new StackPanel();

            // ==================== Card 1: Window Interaction & Focus ====================
            var card1Body = new StackPanel();
            _chkLock = MakeFullSwitchRow("锁定歌词位置（点击穿透）", "开启后鼠标可直接穿透歌词操作桌面，按 Ctrl+Alt+K 随时解锁", v =>
            {
                _host.SetLockPublic(v);
                UpdateSummaryAside();
            });
            _chkTopmost = MakeFullSwitchRow("歌词窗口始终置顶", "保持浮在其他普通窗口上方", v =>
            {
                _host.Config.Topmost = v;
                _host.ApplyAndSaveFromSettings(null);
                UpdateSummaryAside();
            });
            _chkAntiWinD = MakeFullSwitchRow("防 Win+D 最小化", "按下显示桌面快捷键时依然保留雪夜歌词", v => { _host.Config.PreventWinDHide = v; _host.ApplyAndSaveFromSettings(null); });
            _chkFullscreenYield = MakeFullSwitchRow("全屏游戏 / 全屏看剧自动避让", "检测到前台独占全屏应用时自动隐藏，退回桌面自动恢复", v => { _host.Config.AutoHideFullscreen = v; _host.ApplyAndSaveFromSettings(null); });
            _chkStartup = MakeFullSwitchRow("开机自动启动", "登录 Windows 时自动启动 SnowLyrics（不占用 C 盘）", v => _host.SetStartupEnabledPublic(v));

            card1Body.Children.Add(_chkLock);
            card1Body.Children.Add(MakeRowDivider());
            card1Body.Children.Add(_chkTopmost);
            card1Body.Children.Add(MakeRowDivider());
            card1Body.Children.Add(_chkAntiWinD);
            card1Body.Children.Add(MakeRowDivider());
            card1Body.Children.Add(_chkFullscreenYield);
            card1Body.Children.Add(MakeRowDivider());
            card1Body.Children.Add(_chkStartup);
            panel.Children.Add(MakeSectionCard("窗口交互与避让", "点击穿透、窗口置顶、全屏自动避让与开机自启", card1Body, null, true, true, "shield"));

            // ==================== Card 1.5: Folia Player Integration ====================
            var foliaBody = new StackPanel();
            foliaBody.Children.Add(MakeFoliaStatusRow(
                "实时同步通道",
                "开启 Folia Stage API 后自动升级 WebSocket 毫秒时钟与高清封面",
                out _pillFoliaChannel,
                out _lblFoliaChannel));
            foliaBody.Children.Add(MakeRowDivider());
            foliaBody.Children.Add(MakeFoliaStatusRow(
                "Folium 桥接模组",
                "打开 Folia 自启雪夜歌词、关闭同步退出，并在进度条旁添加控制按钮",
                out _pillFoliaMod,
                out _lblFoliaMod));

            var foliaActions = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            foliaActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foliaActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            foliaActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var btnRepairFolia = new Button
            {
                Content = "一键安装 / 修复模组",
                Style = (Style)FindResource("SubtleGhostButtonStyle"),
                Padding = new Thickness(10, 7, 10, 7)
            };
            btnRepairFolia.Click += (s, e) =>
            {
                var res = _host.InstallOrRepairFoliaMod();
                RefreshFoliaCard();
                if (!res.Item1)
                    MessageBox.Show(res.Item2, "Folia 模组安装提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            };
            Grid.SetColumn(btnRepairFolia, 0);
            foliaActions.Children.Add(btnRepairFolia);

            var btnOpenFoliaModDir = new Button
            {
                Content = "打开模组目录",
                Style = (Style)FindResource("SubtleGhostButtonStyle"),
                Padding = new Thickness(10, 7, 10, 7)
            };
            btnOpenFoliaModDir.Click += (s, e) =>
            {
                string dir = _host.GetFoliaModStatus().Item3;
                if (!System.IO.Directory.Exists(dir))
                    dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "folia-mod");
                try { Process.Start("explorer.exe", dir); } catch { }
            };
            Grid.SetColumn(btnOpenFoliaModDir, 2);
            foliaActions.Children.Add(btnOpenFoliaModDir);
            foliaBody.Children.Add(foliaActions);

            panel.Children.Add(MakeSectionCard("Folia 播放器联动", "检测实时时钟直连通道与 Folium 桌面联动模组状态", foliaBody, null, true, true, "layers"));

            // ==================== Card 2: Global Shortcuts ====================
            var card2Body = new StackPanel();
            var btnResetHotkeys = new Button { Content = "恢复默认", Style = (Style)FindResource("SubtleGhostButtonStyle") };
            btnResetHotkeys.Click += (s, e) =>
            {
                _recordingHotkeyKey = null;
                _host.ResetDefaultHotkeys();
                RefreshHotkeyRows();
            };

            card2Body.Children.Add(MakeEditableShortcutRow("ToggleVisible", "显示 / 隐藏桌面歌词"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeEditableShortcutRow("ToggleLock", "锁定 / 解锁鼠标点击穿透"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeEditableShortcutRow("OffsetMinus", "歌词时间提前 0.5 秒"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeEditableShortcutRow("OffsetPlus", "歌词时间延后 0.5 秒"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeEditableShortcutRow("AlignLine", "对齐到当前最近的一句歌词"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeShortcutRow("鼠标滚轮", "悬停歌词上滚动直接缩放字号", "解锁态"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeShortcutRow("Alt + 左键拖动", "在桌面上直接 3D 旋转歌词平面", "解锁态"));
            panel.Children.Add(MakeSectionCard("全局快捷键", "点击组合键按钮即可录制新快捷键，实时检测占用状态", card2Body, btnResetHotkeys, true, true, "keyboard"));

            // ==================== Card 3: Cache & Storage ====================
            var card3Body = new StackPanel();
            var kpiGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var tile1 = MakeKpiTile("已缓存歌曲", "0", " 首", "切回历史歌曲 0ms 秒开", out _lblCacheCount);
            Grid.SetColumn(tile1, 0);
            kpiGrid.Children.Add(tile1);

            var tile2 = MakeKpiTile("本地存储占用", "0.0", " KB", _host.CacheDirPath, out _lblCacheSize);
            Grid.SetColumn(tile2, 2);
            kpiGrid.Children.Add(tile2);
            card3Body.Children.Add(kpiGrid);

            _lblCacheEmptyHint = new TextBlock
            {
                Text = "暂无缓存记录 · 播放任意歌曲后将自动保存在 E 盘本地缓存中",
                FontSize = 11.5,
                LineHeight = 18,
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = Visibility.Collapsed
            };
            _lblCacheEmptyHint.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            card3Body.Children.Add(_lblCacheEmptyHint);

            var actionGrid = new Grid();
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _btnClearCache = new Button
            {
                Content = "清空歌词缓存",
                Style = (Style)FindResource("DangerButtonStyle")
            };
            _btnClearCache.Click += (s, e) =>
            {
                _host.ClearCachePublic();
                RefreshCacheInfo();
            };
            Grid.SetColumn(_btnClearCache, 0);
            actionGrid.Children.Add(_btnClearCache);

            var btnOpenDir = new Button
            {
                Content = "打开程序目录",
                Padding = new Thickness(10, 7, 10, 7)
            };
            btnOpenDir.Click += (s, e) =>
            {
                try { Process.Start("explorer.exe", AppDomain.CurrentDomain.BaseDirectory); } catch { }
            };
            Grid.SetColumn(btnOpenDir, 2);
            actionGrid.Children.Add(btnOpenDir);

            var btnResetAll = new Button
            {
                Content = "恢复默认配置",
                Padding = new Thickness(10, 7, 10, 7)
            };
            btnResetAll.Click += (s, e) =>
            {
                _host.ResetAllDefaults();
                SyncFromHost();
            };
            Grid.SetColumn(btnResetAll, 4);
            actionGrid.Children.Add(btnResetAll);
            card3Body.Children.Add(actionGrid);

            panel.Children.Add(MakeSectionCard("缓存与维护", "本地歌词缓存与 E 盘目录管理", card3Body, null, true, false, "database"));

            return panel;
        }

        private void RefreshCacheInfo()
        {
            if (_lblCacheCount == null || _lblCacheSize == null || _btnClearCache == null || _lblCacheEmptyHint == null) return;
            var stats = _host.GetCacheStats();
            int count = stats.Item1;
            double kb = stats.Item2;
            _lblCacheCount.Text = count.ToString();
            _lblCacheSize.Text = string.Format("{0:0.0}", kb);

            bool hasCache = count > 0;
            _btnClearCache.IsEnabled = hasCache;
            _lblCacheEmptyHint.Visibility = hasCache ? Visibility.Collapsed : Visibility.Visible;
        }

        private Grid MakeFoliaStatusRow(string title, string subtitle, out Border badge, out TextBlock badgeText)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var t1 = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.Medium };
            t1.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            var t2 = new TextBlock { Text = subtitle, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
            t2.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            left.Children.Add(t1);
            left.Children.Add(t2);
            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            badge = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            badgeText = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            badge.Child = badgeText;
            Grid.SetColumn(badge, 2);
            g.Children.Add(badge);
            return g;
        }

        private void RefreshFoliaCard()
        {
            if (_host == null) return;
            if (_pillFoliaChannel != null && _lblFoliaChannel != null)
            {
                var ch = _host.GetFoliaChannelStatus();
                _lblFoliaChannel.Text = ch.Item1;
                _pillFoliaChannel.SetResourceReference(Border.BackgroundProperty, ch.Item2 ? "SuccessSoftBrush" : "Paper2Brush");
                _lblFoliaChannel.SetResourceReference(TextBlock.ForegroundProperty, ch.Item2 ? "SuccessBrush" : "Ink2Brush");
            }
            if (_pillFoliaMod != null && _lblFoliaMod != null)
            {
                var ms = _host.GetFoliaModStatus();
                _lblFoliaMod.Text = ms.Item1;
                _pillFoliaMod.SetResourceReference(Border.BackgroundProperty, ms.Item2 ? "SuccessSoftBrush" : "DangerHoverBgBrush");
                _lblFoliaMod.SetResourceReference(TextBlock.ForegroundProperty, ms.Item2 ? "SuccessBrush" : "DangerBrush");
            }
        }

        private Grid MakeEditableShortcutRow(string keyName, string desc)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var descTb = new TextBlock { Text = desc, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            descTb.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            g.Children.Add(descTb);

            var btn = new Button
            {
                Content = _host.GetHotkeyDisplayText(keyName),
                FontFamily = new MediaFontFamily("Consolas"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(10, 4, 10, 4),
                MinWidth = 126,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "点击后按下新组合键完成修改，按 Esc 取消"
            };
            btn.SetResourceReference(Button.BackgroundProperty, "Paper2Brush");
            btn.SetResourceReference(Button.BorderBrushProperty, "LineStrongBrush");
            btn.SetResourceReference(Button.ForegroundProperty, "InkBrush");
            btn.Click += (s, e) =>
            {
                _recordingHotkeyKey = keyName;
                RefreshHotkeyRows();
                btn.Focus();
            };
            btn.LostFocus += (s, e) =>
            {
                if (_recordingHotkeyKey == keyName)
                {
                    _recordingHotkeyKey = null;
                    RefreshHotkeyRows();
                }
            };
            btn.PreviewKeyDown += (s, e) =>
            {
                if (_recordingHotkeyKey != keyName) return;
                e.Handled = true;
                Key k = (e.Key == Key.System) ? e.SystemKey : e.Key;
                if (k == Key.Escape)
                {
                    _recordingHotkeyKey = null;
                    RefreshHotkeyRows();
                    return;
                }
                if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt
                    || k == Key.LeftShift || k == Key.RightShift || k == Key.LWin || k == Key.RWin)
                {
                    return;
                }
                string token = MapWpfKeyToToken(k);
                if (string.IsNullOrEmpty(token)) return;
                var mods = Keyboard.Modifiers;
                var parts = new List<string>();
                if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
                if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
                if ((mods & ModifierKeys.Shift) != 0) parts.Add("Shift");
                if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
                if (parts.Count == 0)
                {
                    btn.Content = "需包含 Ctrl/Alt/Shift";
                    return;
                }
                parts.Add(token);
                string combo = string.Join("+", parts);
                _recordingHotkeyKey = null;
                _host.UpdateGlobalHotkey(keyName, combo);
                RefreshHotkeyRows();
            };
            _hotkeyBtns[keyName] = btn;
            Grid.SetColumn(btn, 1);
            g.Children.Add(btn);

            var statusPill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusTb = new TextBlock { FontSize = 11, FontWeight = FontWeights.Medium };
            statusPill.Child = statusTb;
            _hotkeyStatusPills[keyName] = statusPill;
            _hotkeyStatusTexts[keyName] = statusTb;
            Grid.SetColumn(statusPill, 2);
            g.Children.Add(statusPill);
            return g;
        }

        private static string MapWpfKeyToToken(Key k)
        {
            if (k >= Key.A && k <= Key.Z) return k.ToString();
            if (k >= Key.D0 && k <= Key.D9) return ((int)(k - Key.D0)).ToString();
            if (k >= Key.NumPad0 && k <= Key.NumPad9) return ((int)(k - Key.NumPad0)).ToString();
            if (k >= Key.F1 && k <= Key.F12) return k.ToString();
            if (k == Key.Left) return "Left";
            if (k == Key.Right) return "Right";
            if (k == Key.Up) return "Up";
            if (k == Key.Down) return "Down";
            if (k == Key.Enter || k == Key.Return) return "Enter";
            if (k == Key.Space) return "Space";
            if (k == Key.Home) return "Home";
            if (k == Key.End) return "End";
            if (k == Key.PageUp) return "PageUp";
            if (k == Key.PageDown) return "PageDown";
            return "";
        }

        private void RefreshHotkeyRows()
        {
            foreach (var kv in _hotkeyBtns)
            {
                string keyName = kv.Key;
                Button btn = kv.Value;
                bool isRec = string.Equals(_recordingHotkeyKey, keyName, StringComparison.OrdinalIgnoreCase);
                if (isRec)
                {
                    btn.Content = "请按组合键 (Esc取消)...";
                    btn.SetResourceReference(Button.BackgroundProperty, "AccentSoftBrush");
                    btn.SetResourceReference(Button.BorderBrushProperty, "AccentBrush");
                    btn.SetResourceReference(Button.ForegroundProperty, "AccentBrush");
                }
                else
                {
                    btn.Content = _host.GetHotkeyDisplayText(keyName);
                    btn.SetResourceReference(Button.BackgroundProperty, "Paper2Brush");
                    btn.SetResourceReference(Button.BorderBrushProperty, "LineStrongBrush");
                    btn.SetResourceReference(Button.ForegroundProperty, "InkBrush");
                }
                Border pill;
                TextBlock tb;
                if (_hotkeyStatusPills.TryGetValue(keyName, out pill) && _hotkeyStatusTexts.TryGetValue(keyName, out tb))
                {
                    bool ok = _host.IsHotkeyRegistered(keyName);
                    tb.Text = ok ? "已生效" : "被占用";
                    pill.SetResourceReference(Border.BackgroundProperty, ok ? "SuccessSoftBrush" : "DangerHoverBgBrush");
                    tb.SetResourceReference(TextBlock.ForegroundProperty, ok ? "SuccessBrush" : "DangerBrush");
                }
            }
        }
    }
}
