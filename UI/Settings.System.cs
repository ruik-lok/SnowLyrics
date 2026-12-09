using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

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

            // ==================== Card 2: Global Shortcuts ====================
            var card2Body = new StackPanel();
            card2Body.Children.Add(MakeShortcutRow("Ctrl + Alt + L", "显示 / 隐藏桌面歌词", "全局生效"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeShortcutRow("Ctrl + Alt + K", "锁定 / 解锁鼠标点击穿透", "全局生效"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeShortcutRow("Ctrl + Alt + ←", "歌词时间提前 0.5 秒", "全局生效"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeShortcutRow("Ctrl + Alt + →", "歌词时间延后 0.5 秒", "全局生效"));
            card2Body.Children.Add(MakeRowDivider());
            card2Body.Children.Add(MakeShortcutRow("鼠标滚轮", "悬停歌词上滚动直接缩放字号", "解锁态"));
            panel.Children.Add(MakeSectionCard("全局快捷键", "穿透锁定状态下依然生效", card2Body, null, true, false, "keyboard"));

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
    }
}
