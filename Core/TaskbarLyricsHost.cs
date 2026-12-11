using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SnowLyricsApp
{
    internal sealed class TaskbarLyricsForm : Form
    {
        private string _lyricText = "SnowLyrics · 等待播放...";
        private double _sweepProgress = 1.0;
        private bool _isPlaying = false;
        private int _xOffset = 220;
        private bool _dragging = false;
        private int _dragStartScreenX = 0;
        private int _dragStartOffset = 0;

        private readonly Action<string> _onSetDisplayMode;
        private readonly Action _onPlayPause;
        private readonly Action _onNextTrack;
        private readonly Action _onOpenSettings;

        public TaskbarLyricsForm(
            Action<string> onSetDisplayMode,
            Action onPlayPause,
            Action onNextTrack,
            Action onOpenSettings)
        {
            _onSetDisplayMode = onSetDisplayMode;
            _onPlayPause = onPlayPause;
            _onNextTrack = onNextTrack;
            _onOpenSettings = onOpenSettings;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = System.Drawing.Color.FromArgb(1, 2, 3);
            TransparencyKey = System.Drawing.Color.FromArgb(1, 2, 3);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Width = 340;
            Height = 40;
            Cursor = Cursors.SizeWE;

            var ctxMenu = new ContextMenuStrip();
            ctxMenu.Items.Add("🖼 切回宽屏舞台歌词", null, (s, e) => { if (_onSetDisplayMode != null) _onSetDisplayMode("Stage"); });
            ctxMenu.Items.Add("💊 切换到灵动胶囊", null, (s, e) => { if (_onSetDisplayMode != null) _onSetDisplayMode("Capsule"); });
            ctxMenu.Items.Add(new ToolStripSeparator());
            ctxMenu.Items.Add("⏯ 播放 / 暂停", null, (s, e) => { if (_onPlayPause != null) _onPlayPause(); });
            ctxMenu.Items.Add("⏭ 下一首", null, (s, e) => { if (_onNextTrack != null) _onNextTrack(); });
            ctxMenu.Items.Add(new ToolStripSeparator());
            ctxMenu.Items.Add("⚙ 打开设置中心", null, (s, e) => { if (_onOpenSettings != null) _onOpenSettings(); });
            ContextMenuStrip = ctxMenu;

            MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    _dragging = true;
                    _dragStartScreenX = Control.MousePosition.X;
                    _dragStartOffset = _xOffset;
                }
            };
            MouseMove += (s, e) =>
            {
                if (_dragging)
                {
                    int dx = Control.MousePosition.X - _dragStartScreenX;
                    _xOffset = Math.Max(48, _dragStartOffset + dx);
                    SyncToTaskbar();
                }
            };
            MouseUp += (s, e) => { _dragging = false; };
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Win32Helper.WS_EX_TOOLWINDOW | Win32Helper.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public void SyncToTaskbar()
        {
            try
            {
                IntPtr tray = Win32Helper.FindWindow("Shell_TrayWnd", null);
                if (tray == IntPtr.Zero) return;
                Win32Helper.RECT rc;
                if (!Win32Helper.GetWindowRect(tray, out rc)) return;
                int tbW = rc.Right - rc.Left;
                int tbH = rc.Bottom - rc.Top;
                if (tbW < 240 || tbH < 24) return;

                int w = Math.Min(360, Math.Max(200, tbW / 4));
                int h = Math.Max(28, tbH - 4);
                int maxLeft = Math.Max(rc.Left + 24, rc.Right - w - 160);
                int targetLeft = Math.Max(rc.Left + 24, Math.Min(maxLeft, rc.Left + _xOffset));
                int targetTop = rc.Top + (tbH - h) / 2;

                if (Left != targetLeft || Top != targetTop || Width != w || Height != h)
                    SetBounds(targetLeft, targetTop, w, h);

                Win32Helper.SetWindowPos(Handle, Win32Helper.HWND_TOPMOST, 0, 0, 0, 0,
                    Win32Helper.SWP_NOMOVE | Win32Helper.SWP_NOSIZE | Win32Helper.SWP_NOACTIVATE);
            }
            catch { }
        }

        public void UpdateState(string text, double sweepProgress, bool isPlaying, bool show)
        {
            string nextTxt = string.IsNullOrWhiteSpace(text) ? "SnowLyrics · 等待播放..." : text.Trim();
            double nextSweep = Math.Max(0.0, Math.Min(1.0, sweepProgress));
            bool needPaint = !string.Equals(_lyricText, nextTxt, StringComparison.Ordinal)
                             || Math.Abs(_sweepProgress - nextSweep) > 0.012
                             || _isPlaying != isPlaying;
            _lyricText = nextTxt;
            _sweepProgress = nextSweep;
            _isPlaying = isPlaying;

            if (show)
            {
                if (!Visible)
                {
                    SyncToTaskbar();
                    Show();
                    Win32Helper.ForceShow(Handle, true);
                }
                else
                {
                    SyncToTaskbar();
                }
                if (needPaint) Invalidate();
            }
            else if (Visible)
            {
                Hide();
            }
        }

        private static bool IsLightTaskbar()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("SystemUsesLightTheme");
                        if (v != null && Convert.ToInt32(v) == 1) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            bool lightTb = IsLightTaskbar();
            var pillBg = lightTb ? System.Drawing.Color.FromArgb(228, 245, 248, 255) : System.Drawing.Color.FromArgb(224, 24, 30, 44);
            var pillBorder = lightTb ? System.Drawing.Color.FromArgb(140, 175, 200, 232) : System.Drawing.Color.FromArgb(110, 120, 168, 236);
            var offColor = lightTb ? System.Drawing.Color.FromArgb(165, 58, 74, 102) : System.Drawing.Color.FromArgb(170, 186, 208, 238);
            var onColor = lightTb ? System.Drawing.Color.FromArgb(255, 0, 110, 224) : System.Drawing.Color.FromArgb(255, 134, 212, 255);
            var dotColor = _isPlaying
                ? (lightTb ? System.Drawing.Color.FromArgb(255, 16, 164, 92) : System.Drawing.Color.FromArgb(255, 96, 230, 168))
                : System.Drawing.Color.FromArgb(180, 160, 176, 198);

            var pillRect = new RectangleF(1f, 3f, Width - 3f, Height - 7f);
            float rad = Math.Min(12f, pillRect.Height * 0.44f);
            using (var gp = new GraphicsPath())
            {
                float d = rad * 2f;
                gp.AddArc(pillRect.X, pillRect.Y, d, d, 180, 90);
                gp.AddArc(pillRect.Right - d, pillRect.Y, d, d, 270, 90);
                gp.AddArc(pillRect.Right - d, pillRect.Bottom - d, d, d, 0, 90);
                gp.AddArc(pillRect.X, pillRect.Bottom - d, d, d, 90, 90);
                gp.CloseFigure();

                using (var br = new SolidBrush(pillBg)) g.FillPath(br, gp);
                using (var pen = new Pen(pillBorder, 1f)) g.DrawPath(pen, gp);
            }

            using (var dotBr = new SolidBrush(dotColor))
                g.FillEllipse(dotBr, 11f, (Height - 7f) / 2f, 7f, 7f);

            var textRect = new RectangleF(24f, 4f, Width - 34f, Height - 8f);
            using (var font = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var sf = new StringFormat(StringFormatFlags.NoWrap)
                {
                    Alignment = StringAlignment.Near,
                    LineAlignment = StringAlignment.Center,
                    Trimming = StringTrimming.EllipsisCharacter
                };
                using (var offBr = new SolidBrush(offColor))
                    g.DrawString(_lyricText, font, offBr, textRect, sf);

                SizeF measured = g.MeasureString(_lyricText, font, (int)textRect.Width, sf);
                float clipW = (float)(Math.Min(textRect.Width, measured.Width + 2f) * _sweepProgress);
                if (clipW > 1f)
                {
                    var oldClip = g.Clip;
                    g.SetClip(new RectangleF(textRect.X, textRect.Y, clipW, textRect.Height));
                    using (var onBr = new SolidBrush(onColor))
                        g.DrawString(_lyricText, font, onBr, textRect, sf);
                    g.Clip = oldClip;
                }
            }
        }
    }
}
