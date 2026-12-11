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
    internal static class Win32Helper
    {
        public const int GWL_STYLE = -16;
        public const int GWL_EXSTYLE = -20;
        public const int WS_BORDER = 0x00800000;
        public const int WS_DLGFRAME = 0x00400000;
        public const int WS_THICKFRAME = 0x00040000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const uint LWA_ALPHA = 0x00000002;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_FRAMECHANGED = 0x0020;

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        public const int HK_TOGGLE_VISIBLE = 9001;
        public const int HK_TOGGLE_LOCK = 9002;
        public const int HK_OFFSET_MINUS = 9003;
        public const int HK_OFFSET_PLUS = 9004;
        public const int HK_ALIGN_LINE = 9005;
        public const int HK_CYCLE_MODE = 9006;

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWA_BORDER_COLOR = 34;
        public const uint DWMWCP_DONOTROUND = 1;
        public const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS { public int Left, Right, Top, Bottom; }

        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        public const byte VK_MEDIA_NEXT_TRACK = 0xB0;
        public const byte VK_MEDIA_PREV_TRACK = 0xB1;
        public const byte VK_MEDIA_PLAY_PAUSE = 0xB3;

        public static void SendMediaKey(byte vk)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 2, UIntPtr.Zero);
        }

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        public static void BeginNativeDrag(IntPtr hwnd)
        {
            ReleaseCapture();
            SendMessage(hwnd, 0x00A1, new IntPtr(2), IntPtr.Zero); // WM_NCLBUTTONDOWN + HTCAPTION
        }

        public static void DisableWin11BorderAndShadow(IntPtr hwnd)
        {
            int style = GetWindowLong(hwnd, GWL_STYLE);
            style &= ~(WS_BORDER | WS_DLGFRAME | WS_THICKFRAME);
            SetWindowLong(hwnd, GWL_STYLE, style);

            uint noColor = DWMWA_COLOR_NONE;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref noColor, sizeof(uint));
            uint noRound = DWMWCP_DONOTROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(uint));
        }

        public static void EnableFullGlass(IntPtr hwnd)
        {
            DisableWin11BorderAndShadow(hwnd);
            var m = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref m);

            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
        public static readonly uint WM_SHOW_SETTINGS = RegisterWindowMessage("SnowLyrics_OpenSettings_v3");
        public static readonly uint WM_TOGGLE_VISIBLE = RegisterWindowMessage("SnowLyrics_ToggleVisible_v1");
        public static readonly uint WM_SHOW_LYRICS = RegisterWindowMessage("SnowLyrics_Show_v1");
        public static readonly uint WM_HIDE_LYRICS = RegisterWindowMessage("SnowLyrics_Hide_v1");
        public static readonly uint WM_QUIT_APP = RegisterWindowMessage("SnowLyrics_Quit_v1");
        public static readonly uint WM_APPLY_PRESET = RegisterWindowMessage("SnowLyrics_ApplyPreset_Msg");
        public static readonly uint WM_TOGGLE_LOCK = RegisterWindowMessage("SnowLyrics_ToggleLock_v1");
        public static readonly uint WM_OFFSET_MINUS = RegisterWindowMessage("SnowLyrics_OffsetMinus_v1");
        public static readonly uint WM_OFFSET_PLUS = RegisterWindowMessage("SnowLyrics_OffsetPlus_v1");
        public static readonly uint WM_CYCLE_MODE = RegisterWindowMessage("SnowLyrics_CycleMode_v1");

        [DllImport("user32.dll")]
        public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        public delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct TRACKMOUSEEVENT
        {
            public uint cbSize;
            public uint dwFlags;
            public IntPtr hwndTrack;
            public uint dwHoverTime;
        }

        [DllImport("user32.dll")]
        public static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT lpEventTrack);

        [DllImport("user32.dll")]
        public static extern IntPtr SetCursor(IntPtr hCursor);

        public static void SetClickThrough(IntPtr hwnd, bool enable)
        {
            if (hwnd == IntPtr.Zero) return;
            int style = GetWindowLong(hwnd, GWL_EXSTYLE);
            bool hadLayered = (style & WS_EX_LAYERED) != 0;
            style |= WS_EX_TOOLWINDOW | WS_EX_LAYERED;
            if (enable) style |= WS_EX_TRANSPARENT;
            else style &= ~WS_EX_TRANSPARENT;
            SetWindowLong(hwnd, GWL_EXSTYLE, style);
            if (!hadLayered)
                SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight,
            IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        public const uint SPI_GETDESKWALLPAPER = 0x0073;
        public const uint PW_RENDERFULLCONTENT = 0x00000002;
        public const int SRCCOPY = 0x00CC0020;

        public static bool IsForegroundAppFullscreen(uint ownPid, IntPtr lyricsHwnd, string whitelistCsv = null)
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == 0 || pid == ownPid) return false;
                if (!IsWindowVisible(fg) || IsIconic(fg)) return false;

                if (!string.IsNullOrWhiteSpace(whitelistCsv))
                {
                    try
                    {
                        using (var proc = Process.GetProcessById((int)pid))
                        {
                            string pName = proc.ProcessName ?? "";
                            if (!string.IsNullOrEmpty(pName))
                            {
                                string[] parts = whitelistCsv.Split(new[] { ',', ';', '，', '；' }, StringSplitOptions.RemoveEmptyEntries);
                                for (int i = 0; i < parts.Length; i++)
                                {
                                    string w = parts[i].Trim();
                                    if (w.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                        w = w.Substring(0, w.Length - 4);
                                    if (!string.IsNullOrEmpty(w) && string.Equals(pName, w, StringComparison.OrdinalIgnoreCase))
                                        return false;
                                }
                            }
                        }
                    }
                    catch { }
                }

                var sbCls = new StringBuilder(64);
                GetClassName(fg, sbCls, sbCls.Capacity);
                string cls = sbCls.ToString();
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                    return false;

                RECT winRc;
                if (!GetWindowRect(fg, out winRc)) return false;
                IntPtr hMon = MonitorFromWindow(fg, 2);
                if (hMon == IntPtr.Zero) return false;
                if (lyricsHwnd != IntPtr.Zero)
                {
                    IntPtr lyricsMon = MonitorFromWindow(lyricsHwnd, 2);
                    if (lyricsMon != IntPtr.Zero && hMon != lyricsMon) return false;
                }
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(hMon, ref mi)) return false;

                return winRc.Left <= mi.rcMonitor.Left + 2
                    && winRc.Top <= mi.rcMonitor.Top + 2
                    && winRc.Right >= mi.rcMonitor.Right - 2
                    && winRc.Bottom >= mi.rcMonitor.Bottom - 2;
            }
            catch { return false; }
        }

        public static void ForceShow(IntPtr hwnd, bool topmost = true)
        {
            ShowWindow(hwnd, 8); // SW_SHOWNA (never steals focus on Win+D recovery)
            SetWindowPos(hwnd, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    internal static class DCompInterop
    {
        [DllImport("dcomp.dll", ExactSpelling = true)]
        private static extern int DCompositionCreateDevice2(IntPtr renderingDevice, ref Guid iid, out IntPtr dcompositionDevice);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CommitDelegate(IntPtr thisPtr);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateVisualDelegate(IntPtr thisPtr, out IntPtr visual);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTargetForHwndDelegate(IntPtr thisPtr, IntPtr hwnd, int topmost, out IntPtr target);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetRootDelegate(IntPtr thisPtr, IntPtr visual);

        public static object InitVisualTree(IntPtr hwnd, out IntPtr outDev, out IntPtr outTarget, out IntPtr outVisual)
        {
            outDev = IntPtr.Zero;
            outTarget = IntPtr.Zero;
            outVisual = IntPtr.Zero;
            Guid iid = new Guid("5F4633FE-1E08-4CB8-8C75-CE24333F5602"); // IDCompositionDesktopDevice
            int hr = DCompositionCreateDevice2(IntPtr.Zero, ref iid, out outDev);
            if (hr != 0 || outDev == IntPtr.Zero)
                throw new InvalidOperationException("DCompositionCreateDevice2 failed: 0x" + hr.ToString("X8"));

            IntPtr vtbl = Marshal.ReadIntPtr(outDev);
            var createVis = (CreateVisualDelegate)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtbl, 6 * IntPtr.Size), typeof(CreateVisualDelegate));
            var createTgt = (CreateTargetForHwndDelegate)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtbl, 24 * IntPtr.Size), typeof(CreateTargetForHwndDelegate));

            hr = createTgt(outDev, hwnd, 1, out outTarget);
            if (hr != 0) throw new InvalidOperationException("CreateTargetForHwnd failed: 0x" + hr.ToString("X8"));

            hr = createVis(outDev, out outVisual);
            if (hr != 0) throw new InvalidOperationException("CreateVisual failed: 0x" + hr.ToString("X8"));

            SetRoot(outTarget, outVisual);
            Commit(outDev);
            return Marshal.GetObjectForIUnknown(outVisual);
        }

        public static void SetRoot(IntPtr target, IntPtr visual)
        {
            if (target == IntPtr.Zero) return;
            IntPtr tgtVtbl = Marshal.ReadIntPtr(target);
            var setRoot = (SetRootDelegate)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(tgtVtbl, 3 * IntPtr.Size), typeof(SetRootDelegate));
            int hr = setRoot(target, visual);
            if (hr != 0) throw new InvalidOperationException("SetRoot failed: 0x" + hr.ToString("X8"));
        }

        public static void Commit(IntPtr dev)
        {
            if (dev == IntPtr.Zero) return;
            IntPtr vtbl = Marshal.ReadIntPtr(dev);
            var commit = (CommitDelegate)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtbl, 3 * IntPtr.Size), typeof(CommitDelegate));
            commit(dev);
        }

        public static void SafeRelease(ref IntPtr comPtr)
        {
            if (comPtr != IntPtr.Zero)
            {
                try { Marshal.Release(comPtr); } catch { }
                comPtr = IntPtr.Zero;
            }
        }
    }

    internal sealed class WebSkinOverlayForm : WinForms.Form
    {
        public bool PassThrough;
        public CoreWebView2CompositionController CompCtrl;
        private bool _trackingLeave = false;

        public WebSkinOverlayForm(bool initialPassThrough = false)
        {
            PassThrough = initialPassThrough;
            FormBorderStyle = WinForms.FormBorderStyle.None;
            StartPosition = WinForms.FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AllowDrop = true;
        }

        protected override WinForms.CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Win32Helper.WS_EX_NOREDIRECTIONBITMAP
                            | Win32Helper.WS_EX_TOOLWINDOW
                            | Win32Helper.WS_EX_LAYERED
                            | Win32Helper.WS_EX_NOACTIVATE;
                if (PassThrough)
                    cp.ExStyle |= Win32Helper.WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Win32Helper.SetLayeredWindowAttributes(Handle, 0, 255, Win32Helper.LWA_ALPHA);
            Win32Helper.DisableWin11BorderAndShadow(Handle);
        }

        public Action<Win32Helper.RECT> OnDpiChangedRect;

        public void SendSyntheticMouseLeave()
        {
            _trackingLeave = false;
            if (CompCtrl == null) return;
            try
            {
                CompCtrl.SendMouseInput(
                    CoreWebView2MouseEventKind.Move,
                    CoreWebView2MouseEventVirtualKeys.None,
                    0,
                    new System.Drawing.Point(-1, -1));
                CompCtrl.SendMouseInput(
                    CoreWebView2MouseEventKind.Leave,
                    CoreWebView2MouseEventVirtualKeys.None,
                    0,
                    new System.Drawing.Point(-1, -1));
            }
            catch { }
        }

        protected override void WndProc(ref WinForms.Message m)
        {
            const int WM_SETCURSOR = 0x0020;
            const int WM_NCHITTEST = 0x0084;
            const int WM_MOUSEMOVE = 0x0200;
            const int WM_MBUTTONDBLCLK = 0x0209;
            const int WM_MOUSEWHEEL = 0x020A;
            const int WM_MOUSELEAVE = 0x02A3;
            const int WM_DPICHANGED = 0x02E0;

            if (m.Msg == WM_DPICHANGED && m.LParam != IntPtr.Zero)
            {
                var rc = (Win32Helper.RECT)Marshal.PtrToStructure(m.LParam, typeof(Win32Helper.RECT));
                SetBounds(rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top);
                if (OnDpiChangedRect != null) OnDpiChangedRect(rc);
                m.Result = IntPtr.Zero;
                return;
            }
            // WM_NCHITTEST -> HTTRANSPARENT (-1) guarantees mouse clicks pass straight through when locked/outside stage
            if (PassThrough && m.Msg == WM_NCHITTEST)
            {
                m.Result = new IntPtr(-1);
                return;
            }
            if (m.Msg == WM_SETCURSOR && !PassThrough && CompCtrl != null && (m.LParam.ToInt64() & 0xFFFF) == 1)
            {
                try
                {
                    IntPtr cur = CompCtrl.Cursor;
                    if (cur != IntPtr.Zero)
                    {
                        Win32Helper.SetCursor(cur);
                        m.Result = new IntPtr(1);
                        return;
                    }
                }
                catch { }
            }
            if (!PassThrough && CompCtrl != null)
            {
                if (m.Msg >= WM_MOUSEMOVE && m.Msg <= WM_MBUTTONDBLCLK)
                {
                    if (m.Msg == WM_MOUSEMOVE && !_trackingLeave)
                    {
                        var tme = new Win32Helper.TRACKMOUSEEVENT
                        {
                            cbSize = (uint)Marshal.SizeOf(typeof(Win32Helper.TRACKMOUSEEVENT)),
                            dwFlags = 0x00000002, // TME_LEAVE
                            hwndTrack = Handle,
                            dwHoverTime = 0
                        };
                        if (Win32Helper.TrackMouseEvent(ref tme))
                            _trackingLeave = true;
                    }
                    long lp = m.LParam.ToInt64();
                    int x = (short)(lp & 0xFFFF);
                    int y = (short)((lp >> 16) & 0xFFFF);
                    var vKeys = (CoreWebView2MouseEventVirtualKeys)(m.WParam.ToInt64() & 0x7F);
                    try
                    {
                        CompCtrl.SendMouseInput(
                            (CoreWebView2MouseEventKind)m.Msg,
                            vKeys,
                            0,
                            new System.Drawing.Point(x, y));
                    }
                    catch { }
                }
                else if (m.Msg == WM_MOUSEWHEEL)
                {
                    long lp = m.LParam.ToInt64();
                    int sx = (short)(lp & 0xFFFF);
                    int sy = (short)((lp >> 16) & 0xFFFF);
                    var clientPt = PointToClient(new System.Drawing.Point(sx, sy));
                    long wp = m.WParam.ToInt64();
                    var vKeys = (CoreWebView2MouseEventVirtualKeys)(wp & 0x7F);
                    uint wheelDelta = unchecked((uint)(int)(short)((wp >> 16) & 0xFFFF));
                    try
                    {
                        CompCtrl.SendMouseInput(
                            CoreWebView2MouseEventKind.Wheel,
                            vKeys,
                            wheelDelta,
                            clientPt);
                    }
                    catch { }
                }
                else if (m.Msg == WM_MOUSELEAVE)
                {
                    SendSyntheticMouseLeave();
                }
            }
            base.WndProc(ref m);
        }
    }
}
