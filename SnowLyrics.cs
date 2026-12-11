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
    internal sealed class FoliaStageSnapshot
    {
        public string EventName;
        public string PlayerState;
        public double PositionMs;
        public double DurationMs;
        public long SampledAtMs;
        public string Title;
        public string Artist;
        public string CoverUrl;
    }

    internal sealed class FoliaStageClient : IDisposable
    {
        private readonly Action<FoliaStageSnapshot> _onSnapshot;
        private readonly string _connectionFilePath;
        private CancellationTokenSource _cts;
        private ClientWebSocket _ws;
        private readonly object _wsLock = new object();
        private volatile bool _connected = false;
        private volatile FoliaStageSnapshot _lastSnap;
        private volatile string _baseUrl = "";
        private volatile string _token = "";

        public bool IsConnected { get { return _connected; } }
        public bool IsPlaying { get { return _lastSnap != null && _lastSnap.PlayerState == "PLAYING"; } }
        public bool HasActivePlayback
        {
            get
            {
                var s = _lastSnap;
                return _connected && s != null
                    && (s.PlayerState == "PLAYING" || s.PlayerState == "PAUSED")
                    && !string.IsNullOrEmpty(s.Title);
            }
        }

        public FoliaStageClient(Action<FoliaStageSnapshot> onSnapshot)
        {
            _onSnapshot = onSnapshot;
            _connectionFilePath = IOPath.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Folia", "stage", "connection.json");
        }

        public void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            Task.Run(() => RunLoopAsync(ct));
        }

        private bool TryReadConnectionInfo(out string baseUrl, out string token)
        {
            baseUrl = "";
            token = "";
            try
            {
                if (!File.Exists(_connectionFilePath)) return false;
                string raw = File.ReadAllText(_connectionFilePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw)) return false;
                var jss = new JavaScriptSerializer();
                var map = jss.DeserializeObject(raw) as Dictionary<string, object>;
                if (map == null) return false;

                string tk = map.ContainsKey("token") ? Convert.ToString(map["token"]) : "";
                if (string.IsNullOrWhiteSpace(tk)) return false;

                string url = map.ContainsKey("baseUrl") ? Convert.ToString(map["baseUrl"]) : "";
                if (string.IsNullOrWhiteSpace(url) && map.ContainsKey("port") && map["port"] != null)
                {
                    int port = Convert.ToInt32(map["port"], CultureInfo.InvariantCulture);
                    if (port > 0) url = "http://127.0.0.1:" + port;
                }
                if (string.IsNullOrWhiteSpace(url)) return false;

                baseUrl = url.TrimEnd('/');
                token = tk.Trim();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string ExtractArtistFromTrack(Dictionary<string, object> cur)
        {
            if (cur == null) return "";
            if (cur.ContainsKey("artist") && cur["artist"] != null)
            {
                string a = Convert.ToString(cur["artist"]).Trim();
                if (!string.IsNullOrEmpty(a)) return a;
            }
            if (cur.ContainsKey("artists") && cur["artists"] is object[])
            {
                var names = new List<string>();
                foreach (var item in (object[])cur["artists"])
                {
                    if (item == null) continue;
                    var dict = item as Dictionary<string, object>;
                    if (dict != null && dict.ContainsKey("name"))
                    {
                        string nm = Convert.ToString(dict["name"]).Trim();
                        if (!string.IsNullOrEmpty(nm)) names.Add(nm);
                    }
                    else
                    {
                        string s = Convert.ToString(item).Trim();
                        if (!string.IsNullOrEmpty(s)) names.Add(s);
                    }
                }
                if (names.Count > 0) return string.Join(" / ", names);
            }
            return "";
        }

        private static FoliaStageSnapshot ParseWsMessage(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var jss = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 };
                var root = jss.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return null;
                string ev = root.ContainsKey("event") ? Convert.ToString(root["event"]) : "";
                if (ev != "STATUS" && ev != "TRACK_CHANGED" && ev != "PLAYBACK_UPDATED") return null;

                var snap = new FoliaStageSnapshot();
                snap.EventName = ev;
                snap.PlayerState = root.ContainsKey("playerState") ? Convert.ToString(root["playerState"]) : "IDLE";
                snap.PositionMs = root.ContainsKey("positionMs") && root["positionMs"] != null
                    ? Convert.ToDouble(root["positionMs"], CultureInfo.InvariantCulture) : 0.0;
                snap.DurationMs = root.ContainsKey("durationMs") && root["durationMs"] != null
                    ? Convert.ToDouble(root["durationMs"], CultureInfo.InvariantCulture) : 0.0;
                snap.SampledAtMs = root.ContainsKey("sampledAtMs") && root["sampledAtMs"] != null
                    ? Convert.ToInt64(root["sampledAtMs"], CultureInfo.InvariantCulture) : 0L;

                var cur = root.ContainsKey("current") ? (root["current"] as Dictionary<string, object>) : null;
                if (cur != null)
                {
                    string title = cur.ContainsKey("title") ? Convert.ToString(cur["title"]) : "";
                    if (string.IsNullOrWhiteSpace(title) && cur.ContainsKey("name"))
                        title = Convert.ToString(cur["name"]);
                    snap.Title = (title ?? "").Trim();
                    snap.Artist = ExtractArtistFromTrack(cur);
                    snap.CoverUrl = cur.ContainsKey("coverUrl") && cur["coverUrl"] != null
                        ? Convert.ToString(cur["coverUrl"]).Trim() : "";
                }
                return snap;
            }
            catch
            {
                return null;
            }
        }

        private async Task RunLoopAsync(CancellationToken ct)
        {
            var buffer = new byte[16384];
            while (!ct.IsCancellationRequested)
            {
                string baseUrl, token;
                if (!TryReadConnectionInfo(out baseUrl, out token))
                {
                    _connected = false;
                    _baseUrl = "";
                    _token = "";
                    _lastSnap = null;
                    try { await Task.Delay(4000, ct); } catch { break; }
                    continue;
                }

                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    ws.Options.SetRequestHeader("Authorization", "Bearer " + token);
                    lock (_wsLock) { _ws = ws; }

                    string wsUrl = baseUrl;
                    if (wsUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        wsUrl = "wss://" + wsUrl.Substring(8);
                    else if (wsUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        wsUrl = "ws://" + wsUrl.Substring(7);
                    wsUrl += "/stage/player/ws";

                    await ws.ConnectAsync(new Uri(wsUrl), ct);
                    _baseUrl = baseUrl;
                    _token = token;
                    _connected = true;

                    using (var ms = new MemoryStream())
                    {
                        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                        {
                            ms.SetLength(0);
                            WebSocketReceiveResult res;
                            bool tooBig = false;
                            do
                            {
                                res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                                if (res.MessageType == WebSocketMessageType.Close) break;
                                if (ms.Length + res.Count > 512 * 1024)
                                {
                                    tooBig = true;
                                }
                                else if (res.Count > 0)
                                {
                                    ms.Write(buffer, 0, res.Count);
                                }
                            } while (!res.EndOfMessage);

                            if (res.MessageType == WebSocketMessageType.Close) break;
                            if (tooBig || res.MessageType != WebSocketMessageType.Text) continue;

                            string text = Encoding.UTF8.GetString(ms.ToArray());
                            var parsed = ParseWsMessage(text);
                            if (parsed != null)
                            {
                                // PLAYBACK_UPDATED keeps track metadata from the last STATUS / TRACK_CHANGED
                                if (string.IsNullOrEmpty(parsed.Title) && _lastSnap != null)
                                {
                                    parsed.Title = _lastSnap.Title;
                                    parsed.Artist = _lastSnap.Artist;
                                    parsed.CoverUrl = _lastSnap.CoverUrl;
                                }
                                _lastSnap = parsed;
                                if (_onSnapshot != null) _onSnapshot(parsed);
                            }
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    _connected = false;
                    lock (_wsLock)
                    {
                        if (ReferenceEquals(_ws, ws)) _ws = null;
                    }
                    if (ws != null)
                    {
                        try { ws.Dispose(); } catch { }
                    }
                }

                try { await Task.Delay(3500, ct); } catch { break; }
            }
        }

        public Task<bool> SendControlAsync(string action)
        {
            string baseUrl = _baseUrl;
            string token = _token;
            if (!_connected || string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(token))
                return Task.FromResult(false);

            return Task.Run(() =>
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(baseUrl + "/stage/player/control");
                    req.Method = "POST";
                    req.Timeout = 1200;
                    req.ReadWriteTimeout = 1200;
                    req.ContentType = "application/json";
                    req.Headers["Authorization"] = "Bearer " + token;
                    var jss = new JavaScriptSerializer();
                    byte[] body = Encoding.UTF8.GetBytes(jss.Serialize(new Dictionary<string, object>
                    {
                        { "action", action }
                    }));
                    req.ContentLength = body.Length;
                    using (var s = req.GetRequestStream())
                    {
                        s.Write(body, 0, body.Length);
                    }
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        int code = (int)resp.StatusCode;
                        return code >= 200 && code < 300;
                    }
                }
                catch
                {
                    return false;
                }
            });
        }

        public Task<byte[]> FetchCoverBytesAsync(string coverUrl)
        {
            if (string.IsNullOrWhiteSpace(coverUrl)) return Task.FromResult<byte[]>(null);
            string baseUrl = _baseUrl;
            string token = _token;

            return Task.Run(() =>
            {
                try
                {
                    string target = coverUrl.Trim();
                    bool isLocalStage = false;
                    if (target.StartsWith("/"))
                    {
                        if (string.IsNullOrEmpty(baseUrl)) return (byte[])null;
                        target = baseUrl + target;
                        isLocalStage = true;
                    }
                    else if (!string.IsNullOrEmpty(baseUrl) && target.StartsWith(baseUrl, StringComparison.OrdinalIgnoreCase))
                    {
                        isLocalStage = true;
                    }

                    var req = (HttpWebRequest)WebRequest.Create(target);
                    req.Timeout = 2500;
                    req.ReadWriteTimeout = 2500;
                    req.UserAgent = "Mozilla/5.0 SnowLyrics";
                    if (isLocalStage && !string.IsNullOrEmpty(token))
                        req.Headers["Authorization"] = "Bearer " + token;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var stream = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        if (stream == null) return (byte[])null;
                        var buf = new byte[16384];
                        int n;
                        int total = 0;
                        while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > 4 * 1024 * 1024) return (byte[])null;
                            ms.Write(buf, 0, n);
                        }
                        return ms.Length > 0 ? ms.ToArray() : (byte[])null;
                    }
                }
                catch
                {
                    return (byte[])null;
                }
            });
        }

        public void Dispose()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
                try { _cts.Dispose(); } catch { }
                _cts = null;
            }
            ClientWebSocket ws;
            lock (_wsLock)
            {
                ws = _ws;
                _ws = null;
            }
            if (ws != null)
            {
                try { ws.Dispose(); } catch { }
            }
        }
    }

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

        public static bool IsForegroundAppFullscreen(uint ownPid, IntPtr lyricsHwnd)
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == 0 || pid == ownPid) return false;
                if (!IsWindowVisible(fg) || IsIconic(fg)) return false;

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

    internal struct BackdropSampleResult
    {
        public bool Valid;
        public string Tone;      // "dark" | "light"
        public double Luma;      // 0..1
        public string DomRgb;    // "r,g,b"
        public string ShadowRgb; // "r,g,b"
        public string Source;    // "WorkerW" | "WallpaperFile"
    }

    internal static class WallpaperBackdropSampler
    {
        private static readonly object _sync = new object();
        private static string _cachedWallPath = "";
        private static DateTime _cachedWallWriteUtc = DateTime.MinValue;
        private static Bitmap _cachedWallThumb = null;
        private static Bitmap _cachedWorkerBmp = null;
        private static Bitmap _cachedRegionBmp = null;
        private static Bitmap _cachedMiniBmp = null;
        private static System.Drawing.Rectangle _lastStaticBounds = System.Drawing.Rectangle.Empty;
        private static string _lastStaticWallPath = "";
        private static DateTime _lastStaticWallWriteUtc = DateTime.MinValue;
        private static string _lastStaticPrevTone = "";
        private static BackdropSampleResult _lastStaticResult;
        private static bool _hasLastStaticResult = false;

        private static IntPtr FindWallpaperWindow()
        {
            IntPtr progman = Win32Helper.FindWindow("Progman", null);
            IntPtr worker = IntPtr.Zero;
            IntPtr defViewOwner = IntPtr.Zero;

            Win32Helper.EnumWindows((hwnd, lParam) =>
            {
                IntPtr shell = Win32Helper.FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shell != IntPtr.Zero)
                {
                    defViewOwner = hwnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (defViewOwner != IntPtr.Zero)
            {
                worker = Win32Helper.FindWindowEx(IntPtr.Zero, defViewOwner, "WorkerW", null);
                if (worker != IntPtr.Zero && Win32Helper.IsWindowVisible(worker))
                    return worker;
                worker = Win32Helper.FindWindowEx(defViewOwner, IntPtr.Zero, "WorkerW", null);
                if (worker != IntPtr.Zero && Win32Helper.IsWindowVisible(worker))
                    return worker;
            }
            if (progman != IntPtr.Zero)
            {
                IntPtr childWorker = Win32Helper.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
                if (childWorker != IntPtr.Zero && Win32Helper.IsWindowVisible(childWorker))
                    return childWorker;
                return progman;
            }
            return IntPtr.Zero;
        }

        private static Bitmap TryGetStaticWallpaperThumb()
        {
            try
            {
                var sb = new StringBuilder(520);
                if (!Win32Helper.SystemParametersInfo(Win32Helper.SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
                    return null;
                string path = (sb.ToString() ?? "").Trim();
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                DateTime mtime = File.GetLastWriteTimeUtc(path);
                if (_cachedWallThumb != null && string.Equals(_cachedWallPath, path, StringComparison.OrdinalIgnoreCase) && _cachedWallWriteUtc == mtime)
                    return _cachedWallThumb;

                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var img = System.Drawing.Image.FromStream(fs))
                {
                    var thumb = new Bitmap(240, 135, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(thumb))
                    {
                        g.InterpolationMode = InterpolationMode.Bilinear;
                        g.DrawImage(img, 0, 0, 240, 135);
                    }
                    if (_cachedWallThumb != null) { try { _cachedWallThumb.Dispose(); } catch { } }
                    _cachedWallThumb = thumb;
                    _cachedWallPath = path;
                    _cachedWallWriteUtc = mtime;
                    return _cachedWallThumb;
                }
            }
            catch { return null; }
        }

        public static BackdropSampleResult Sample(System.Drawing.Rectangle targetBounds, string prevTone)
        {
            var res = new BackdropSampleResult
            {
                Valid = false,
                Tone = string.IsNullOrEmpty(prevTone) ? "dark" : prevTone,
                Luma = 0.25,
                DomRgb = "64,148,226",
                ShadowRgb = "14,34,64",
                Source = ""
            };

            if (targetBounds.Width < 20 || targetBounds.Height < 12) return res;

            lock (_sync)
            {
                Bitmap sampleBmp = null;
                bool disposeSample = false;
                try
                {
                    IntPtr wallHwnd = FindWallpaperWindow();
                    if (wallHwnd != IntPtr.Zero)
                    {
                        Win32Helper.RECT wrc;
                        if (Win32Helper.GetWindowRect(wallHwnd, out wrc))
                        {
                            int ww = wrc.Right - wrc.Left;
                            int wh = wrc.Bottom - wrc.Top;
                            if (ww >= 64 && wh >= 64)
                            {
                                int rx = Math.Max(0, Math.Min(ww - 8, targetBounds.Left - wrc.Left));
                                int ry = Math.Max(0, Math.Min(wh - 8, targetBounds.Top - wrc.Top));
                                int rw = Math.Max(8, Math.Min(ww - rx, targetBounds.Width));
                                int rh = Math.Max(8, Math.Min(wh - ry, targetBounds.Height));
                                if (_cachedMiniBmp == null)
                                    _cachedMiniBmp = new Bitmap(24, 12, System.Drawing.Imaging.PixelFormat.Format24bppRgb);

                                // 1. Fast local BitBlt path: sample only target rectangle instead of full WorkerW screen
                                try
                                {
                                    if (_cachedRegionBmp == null || _cachedRegionBmp.Width != rw || _cachedRegionBmp.Height != rh)
                                    {
                                        if (_cachedRegionBmp != null) { try { _cachedRegionBmp.Dispose(); } catch { } }
                                        _cachedRegionBmp = new Bitmap(rw, rh, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                                    }
                                    bool localOk = false;
                                    using (var gr = Graphics.FromImage(_cachedRegionBmp))
                                    {
                                        IntPtr hdc = gr.GetHdc();
                                        try
                                        {
                                            IntPtr wdc = Win32Helper.GetDC(wallHwnd);
                                            if (wdc != IntPtr.Zero)
                                            {
                                                try { localOk = Win32Helper.BitBlt(hdc, 0, 0, rw, rh, wdc, rx, ry, Win32Helper.SRCCOPY); }
                                                finally { Win32Helper.ReleaseDC(wallHwnd, wdc); }
                                            }
                                        }
                                        finally { gr.ReleaseHdc(hdc); }
                                    }
                                    if (localOk)
                                    {
                                        using (var gm = Graphics.FromImage(_cachedMiniBmp))
                                        {
                                            gm.InterpolationMode = InterpolationMode.Bilinear;
                                            gm.DrawImage(_cachedRegionBmp, 0, 0, 24, 12);
                                        }
                                        if (HasNonZeroPixels(_cachedMiniBmp))
                                        {
                                            sampleBmp = _cachedMiniBmp;
                                            disposeSample = false;
                                            res.Source = "WorkerW-Local";
                                        }
                                    }
                                }
                                catch { }

                                // 2. Fallback to full PrintWindow when local BitBlt returns blank (e.g. DWM/layered video wallpaper)
                                if (sampleBmp == null)
                                {
                                    if (_cachedWorkerBmp == null || _cachedWorkerBmp.Width != ww || _cachedWorkerBmp.Height != wh)
                                    {
                                        if (_cachedWorkerBmp != null) { try { _cachedWorkerBmp.Dispose(); } catch { } }
                                        _cachedWorkerBmp = new Bitmap(ww, wh, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                                    }
                                    var full = _cachedWorkerBmp;
                                    bool captured = false;
                                    using (var g = Graphics.FromImage(full))
                                    {
                                        IntPtr hdc = g.GetHdc();
                                        try
                                        {
                                            captured = Win32Helper.PrintWindow(wallHwnd, hdc, Win32Helper.PW_RENDERFULLCONTENT);
                                        }
                                        finally { g.ReleaseHdc(hdc); }
                                    }
                                    if (captured)
                                    {
                                        using (var gm = Graphics.FromImage(_cachedMiniBmp))
                                        {
                                            gm.InterpolationMode = InterpolationMode.Bilinear;
                                            gm.DrawImage(full, new System.Drawing.Rectangle(0, 0, 24, 12), new System.Drawing.Rectangle(rx, ry, rw, rh), GraphicsUnit.Pixel);
                                        }
                                        if (HasNonZeroPixels(_cachedMiniBmp))
                                        {
                                            sampleBmp = _cachedMiniBmp;
                                            disposeSample = false;
                                            res.Source = "WorkerW";
                                        }
                                    }
                                }
                            }
                        }
                    }

                    if (sampleBmp == null)
                    {
                        Bitmap wallThumb = TryGetStaticWallpaperThumb();
                        if (wallThumb != null)
                        {
                            string curPrev = string.IsNullOrEmpty(prevTone) ? "" : prevTone;
                            if (_hasLastStaticResult
                                && _lastStaticBounds == targetBounds
                                && string.Equals(_lastStaticWallPath, _cachedWallPath, StringComparison.OrdinalIgnoreCase)
                                && _lastStaticWallWriteUtc == _cachedWallWriteUtc
                                && string.Equals(_lastStaticPrevTone, curPrev, StringComparison.Ordinal))
                            {
                                return _lastStaticResult;
                            }
                            var scr = WinForms.Screen.FromRectangle(targetBounds);
                            System.Drawing.Rectangle sb = scr.Bounds;
                            double nx = Math.Max(0.0, Math.Min(0.95, (double)(targetBounds.Left - sb.Left) / Math.Max(1, sb.Width)));
                            double ny = Math.Max(0.0, Math.Min(0.95, (double)(targetBounds.Top - sb.Top) / Math.Max(1, sb.Height)));
                            double nw = Math.Max(0.04, Math.Min(1.0 - nx, (double)targetBounds.Width / Math.Max(1, sb.Width)));
                            double nh = Math.Max(0.04, Math.Min(1.0 - ny, (double)targetBounds.Height / Math.Max(1, sb.Height)));
                            int sx = (int)Math.Round(nx * wallThumb.Width);
                            int sy = (int)Math.Round(ny * wallThumb.Height);
                            int sw = Math.Max(2, (int)Math.Round(nw * wallThumb.Width));
                            int sh = Math.Max(2, (int)Math.Round(nh * wallThumb.Height));
                            var mini = new Bitmap(24, 12, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                            using (var gm = Graphics.FromImage(mini))
                            {
                                gm.InterpolationMode = InterpolationMode.Bilinear;
                                gm.DrawImage(wallThumb, new System.Drawing.Rectangle(0, 0, 24, 12), new System.Drawing.Rectangle(sx, sy, sw, sh), GraphicsUnit.Pixel);
                            }
                            sampleBmp = mini;
                            disposeSample = true;
                            res.Source = "WallpaperFile";
                        }
                    }

                    if (sampleBmp != null)
                    {
                        AnalyzeBitmap(sampleBmp, prevTone, ref res);
                        if (string.Equals(res.Source, "WallpaperFile", StringComparison.Ordinal) && res.Valid)
                        {
                            _lastStaticBounds = targetBounds;
                            _lastStaticWallPath = _cachedWallPath;
                            _lastStaticWallWriteUtc = _cachedWallWriteUtc;
                            _lastStaticPrevTone = string.IsNullOrEmpty(prevTone) ? "" : prevTone;
                            _lastStaticResult = res;
                            _hasLastStaticResult = true;
                        }
                    }
                }
                catch { }
                finally
                {
                    if (disposeSample && sampleBmp != null)
                    {
                        try { sampleBmp.Dispose(); } catch { }
                    }
                }
            }
            return res;
        }

        private static bool HasNonZeroPixels(Bitmap bmp)
        {
            int nonBlack = 0;
            for (int y = 0; y < bmp.Height; y += 2)
            {
                for (int x = 0; x < bmp.Width; x += 3)
                {
                    System.Drawing.Color c = bmp.GetPixel(x, y);
                    if (c.R + c.G + c.B > 12) nonBlack++;
                }
            }
            return nonBlack >= 3;
        }

        private static void AnalyzeBitmap(Bitmap bmp, string prevTone, ref BackdropSampleResult res)
        {
            double lumaSum = 0;
            int count = 0;
            double domRSum = 0, domGSum = 0, domBSum = 0, domWeight = 0;
            double avgR = 0, avgG = 0, avgB = 0;

            for (int y = 0; y < bmp.Height; y++)
            {
                for (int x = 0; x < bmp.Width; x++)
                {
                    System.Drawing.Color c = bmp.GetPixel(x, y);
                    double r = c.R, g = c.G, b = c.B;
                    double l = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                    lumaSum += l;
                    avgR += r; avgG += g; avgB += b;
                    count++;

                    double maxc = Math.Max(r, Math.Max(g, b));
                    double minc = Math.Min(r, Math.Min(g, b));
                    double sat = maxc > 1 ? (maxc - minc) / maxc : 0;
                    if (sat > 0.14 && l > 0.08 && l < 0.94)
                    {
                        double w = 0.25 + sat * 1.4;
                        domRSum += r * w;
                        domGSum += g * w;
                        domBSum += b * w;
                        domWeight += w;
                    }
                }
            }
            if (count == 0) return;

            double avgLuma = lumaSum / count;
            res.Luma = Math.Round(avgLuma, 3);
            if (avgLuma >= 0.58) res.Tone = "light";
            else if (avgLuma <= 0.46) res.Tone = "dark";
            else res.Tone = string.IsNullOrEmpty(prevTone) ? (avgLuma >= 0.52 ? "light" : "dark") : prevTone;

            double dr, dg, db;
            if (domWeight > 0.5)
            {
                dr = domRSum / domWeight;
                dg = domGSum / domWeight;
                db = domBSum / domWeight;
            }
            else
            {
                dr = avgR / count;
                dg = avgG / count;
                db = avgB / count;
                if (Math.Max(dr, Math.Max(dg, db)) - Math.Min(dr, Math.Min(dg, db)) < 16)
                {
                    dr = 64; dg = 148; db = 226;
                }
            }

            int rInt = Math.Max(0, Math.Min(255, (int)Math.Round(dr)));
            int gInt = Math.Max(0, Math.Min(255, (int)Math.Round(dg)));
            int bInt = Math.Max(0, Math.Min(255, (int)Math.Round(db)));
            res.DomRgb = rInt + "," + gInt + "," + bInt;

            // Deep chromatic optical shadow preserving hue for bright backdrops
            double sr = dr * 0.24;
            double sg = dg * 0.28;
            double sb2 = db * 0.36;
            double smax = Math.Max(sr, Math.Max(sg, sb2));
            if (smax > 78)
            {
                double k = 78.0 / smax;
                sr *= k; sg *= k; sb2 *= k;
            }
            else if (smax < 28)
            {
                sr = Math.Max(14, sr + 10);
                sg = Math.Max(28, sg + 20);
                sb2 = Math.Max(52, sb2 + 36);
            }
            res.ShadowRgb = Math.Max(8, (int)Math.Round(sr)) + "," + Math.Max(12, (int)Math.Round(sg)) + "," + Math.Max(18, (int)Math.Round(sb2));
            res.Valid = true;
        }
    }

    internal static class AudioPeakHelper
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            int GetState(out int pdwState);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            int GetPeakValue(out float pfPeak);
        }

        private static readonly object _sync = new object();
        private static IAudioMeterInformation _meter;
        private static string _activeDeviceId = "";
        private static DateTime _nextRetryUtc = DateTime.MinValue;
        private static DateTime _lastDeviceCheckUtc = DateTime.MinValue;

        private static void ReleaseCom(object comObj)
        {
            if (comObj != null && Marshal.IsComObject(comObj))
            {
                try { Marshal.ReleaseComObject(comObj); } catch { }
            }
        }

        public static void Shutdown()
        {
            lock (_sync)
            {
                ReleaseCom(_meter);
                _meter = null;
                _activeDeviceId = "";
            }
        }

        public static float GetMasterPeak()
        {
            lock (_sync)
            {
                DateTime now = DateTime.UtcNow;
                if (_meter == null && now < _nextRetryUtc) return -1f;

                try
                {
                    // Check every 2.5s whether the user switched default audio output (headphones / Bluetooth)
                    if (_meter != null && (now - _lastDeviceCheckUtc).TotalSeconds >= 2.5)
                    {
                        _lastDeviceCheckUtc = now;
                        IMMDeviceEnumerator chkEnum = null;
                        IMMDevice chkDev = null;
                        try
                        {
                            chkEnum = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                            if (chkEnum.GetDefaultAudioEndpoint(0, 0, out chkDev) == 0 && chkDev != null)
                            {
                                string curId;
                                if (chkDev.GetId(out curId) == 0 && !string.Equals(curId ?? "", _activeDeviceId, StringComparison.Ordinal))
                                {
                                    ReleaseCom(_meter);
                                    _meter = null;
                                    _activeDeviceId = "";
                                }
                            }
                            else
                            {
                                ReleaseCom(_meter);
                                _meter = null;
                                _activeDeviceId = "";
                            }
                        }
                        catch
                        {
                            ReleaseCom(_meter);
                            _meter = null;
                            _activeDeviceId = "";
                        }
                        finally
                        {
                            ReleaseCom(chkDev);
                            ReleaseCom(chkEnum);
                        }
                    }

                    if (_meter == null)
                    {
                        IMMDeviceEnumerator enumerator = null;
                        IMMDevice dev = null;
                        try
                        {
                            enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                            if (enumerator.GetDefaultAudioEndpoint(0, 0, out dev) != 0 || dev == null)
                            {
                                _nextRetryUtc = now.AddSeconds(5.0);
                                return -1f;
                            }
                            string devId = "";
                            try { dev.GetId(out devId); } catch { }
                            Guid iid = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");
                            object obj;
                            if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null)
                            {
                                _nextRetryUtc = now.AddSeconds(5.0);
                                return -1f;
                            }
                            _meter = (IAudioMeterInformation)obj;
                            _activeDeviceId = devId ?? "";
                            _lastDeviceCheckUtc = now;
                        }
                        finally
                        {
                            ReleaseCom(dev);
                            ReleaseCom(enumerator);
                        }
                    }

                    float peak;
                    if (_meter.GetPeakValue(out peak) == 0) return peak;
                    ReleaseCom(_meter);
                    _meter = null;
                    _activeDeviceId = "";
                    _nextRetryUtc = now.AddSeconds(2.0);
                    return -1f;
                }
                catch
                {
                    ReleaseCom(_meter);
                    _meter = null;
                    _activeDeviceId = "";
                    _nextRetryUtc = now.AddSeconds(5.0);
                    return -1f;
                }
            }
        }
    }

    [DataContract]
    public class AppConfig
    {
        [DataMember] public double Left = -99999;
        [DataMember] public double Top = 82;
        [DataMember] public double Width = 720;
        [DataMember] public double FontSize = 36;
        [DataMember] public string FontFamily = "Noto Serif SC";
        [DataMember] public int FontWeight = 500;          // 300 | 400 | 500 | 700
        [DataMember] public double LetterSpacing = 1.0;    // 0 - 8 px
        [DataMember] public string AnimStyle = "FoliaSpring"; // FoliaSpring | CinemaFocus | CascadeWave | RiseFade | MaskedRise | BlurFocus | SlideSilk | Still
        [DataMember] public string MotionSpeed = "Normal"; // Slow | Normal | Snappy
        [DataMember] public string LyricLayout = "Dual";   // Single | Dual | Triple | Vertical
        [DataMember] public bool ShowCoverArt = false;
        [DataMember] public string CoverStyle = "Vinyl";   // Rounded | Vinyl
        [DataMember] public bool EnableSpectrumBar = false;
        [DataMember] public string TextAlign = "Center";   // Left | Center | Right
        [DataMember] public string TextShadowStyle = "Soft"; // Soft | Outline | None
        [DataMember] public bool FilterCredits = true;
        [DataMember] public bool EnableParticles = true;
        [DataMember] public bool UseCustomColors = false;
        [DataMember] public bool UseGradientColor = false;
        [DataMember] public string CustomOnColor = "#F0F7FF";
        [DataMember] public string CustomOnEndColor = "#B993FF";
        [DataMember] public string CustomOffColor = "#8CB2D4";
        [DataMember] public string CustomGlowColor = "#6EA8FF";
        [DataMember] public double UnsungOpacity = 0.54;
        [DataMember] public string CustomFontFile = "";
        [DataMember] public string CustomCss = "";
        [DataMember] public string Theme = "SnowWhite";
        [DataMember] public bool UseWebSkin = true;
        [DataMember] public string WebSkinName = "snow-night";
        [DataMember] public string PreferredSource = "Folia"; // Folia | Kugou | QQMusic | NetEase | LrcLib
        [DataMember] public string GlowLevel = "Normal"; // legacy compat
        [DataMember] public double GlowScale = 1.0;      // 0.0 - 1.5 continuous slider
        [DataMember] public bool Locked = false;
        [DataMember] public bool Topmost = true;
        [DataMember] public bool PreventWinDHide = true;
        [DataMember] public bool ShowMeta = true;
        [DataMember] public bool ShowPrevLine = false;
        [DataMember] public bool ShowNextLine = true;
        [DataMember] public bool ShowTranslation = true;
        [DataMember] public bool KaraokeSweep = true;
        [DataMember] public bool EnableWordLift = false;
        [DataMember] public bool ShowRomaji = true;
        [DataMember] public bool AutoHideOnPause = true;
        [DataMember] public bool AutoHideFullscreen = true;
        [DataMember] public bool EnableAudioReactive = false;
        [DataMember] public bool EnablePlayerUiSync = true;
        [DataMember] public double Opacity = 0.95;
        [DataMember] public double TiltY = 0.0;
        [DataMember] public double TiltX = 0.0;
        [DataMember] public double TiltZ = 0.0;
        [DataMember] public bool? Enable3dCastShadow = true;
        [DataMember] public string Shadow3dStyle = "Float"; // Off | Float | Extrude | Floor | Mirror | Chroma
        [DataMember] public double Shadow3dDepth = 1.0;
        [DataMember] public string WallpaperAdaptMode = "Off"; // Off | AutoContrast | FullHarmony | AlbumArt
        [DataMember] public bool AmbientHalo = false;
        [DataMember] public string ParticleStyle = "Snow"; // Snow | Sunbeam | Firefly | Sakura
        [DataMember] public double SubFontScale = 0.48;    // 0.35 - 0.70
        [DataMember] public double LineGapScale = 1.0;     // 0.60 - 1.60
        [DataMember] public string HotkeyToggleVisible = "Ctrl+Alt+L";
        [DataMember] public string HotkeyToggleLock = "Ctrl+Alt+K";
        [DataMember] public string HotkeyOffsetMinus = "Ctrl+Alt+Left";
        [DataMember] public string HotkeyOffsetPlus = "Ctrl+Alt+Right";
        [DataMember] public string HotkeyAlignLine = "Ctrl+Alt+Enter";
        [DataMember] public string ActivePresetName = "";
    }

    internal sealed class KugouUiaProbe : IDisposable
    {
        private readonly string _probeLogPath;
        private readonly Action<double, double, string> _onProgressRead;
        private readonly JavaScriptSerializer _jss = new JavaScriptSerializer();
        private volatile bool _disposed = false;
        public volatile bool Enabled = true;
        public volatile bool WriteDebugJson = false;
        public volatile bool IdleOrSmtcActive = false;
        public volatile string PreferredProcName = "";
        private Thread _thread;
        private DateTime _lastNudgeUtc = DateTime.MinValue;
        private DateTime _lastLogWriteUtc = DateTime.MinValue;

        private static readonly Regex RxCombinedTime = new Regex(@"(?<!\d)(\d{1,2}):(\d{2})\s*/\s*(\d{1,2}):(\d{2})(?!\d)", RegexOptions.Compiled);
        private static readonly Regex RxStandaloneTime = new Regex(@"^\s*(\d{1,2}):(\d{2})\s*$", RegexOptions.Compiled);
        private static readonly UIA.Condition TargetControlCondition = new UIA.OrCondition(
            new UIA.PropertyCondition(UIA.AutomationElement.ControlTypeProperty, UIA.ControlType.Text),
            new UIA.PropertyCondition(UIA.AutomationElement.ControlTypeProperty, UIA.ControlType.Slider),
            new UIA.PropertyCondition(UIA.AutomationElement.ControlTypeProperty, UIA.ControlType.ProgressBar));

        public KugouUiaProbe(string probeLogPath, Action<double, double, string> onProgressRead)
        {
            _probeLogPath = probeLogPath;
            _onProgressRead = onProgressRead;
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(WorkerLoop) { IsBackground = true, Name = "KugouUiaProbeSTA" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        public void Dispose()
        {
            _disposed = true;
        }

        private void WorkerLoop()
        {
            while (!_disposed)
            {
                try
                {
                    if (Enabled && !IdleOrSmtcActive) ProbeOnce();
                }
                catch { }
                for (int i = 0; i < 10 && !_disposed; i++)
                    Thread.Sleep(50);
            }
        }

        private void ProbeOnce()
        {
            var candidates = new List<string>(4);
            string pref = PreferredProcName;
            if (!string.IsNullOrEmpty(pref)) candidates.Add(pref);
            foreach (string def in new[] { "KuGou", "CloudMusic", "QQMusic" })
            {
                if (!candidates.Contains(def)) candidates.Add(def);
            }

            IntPtr mainHwnd = IntPtr.Zero;
            int bestArea = 0;
            string mainClass = "";
            string mainTitle = "";
            string targetProcName = "";
            bool anyProcessFound = false;
            string firstFoundProcName = "";

            foreach (string pname in candidates)
            {
                var pids = new HashSet<uint>();
                Process[] ps = null;
                try
                {
                    ps = Process.GetProcessesByName(pname);
                    if (ps != null && ps.Length > 0)
                    {
                        anyProcessFound = true;
                        if (string.IsNullOrEmpty(firstFoundProcName)) firstFoundProcName = pname;
                        foreach (var p in ps)
                        {
                            try { pids.Add((uint)p.Id); } catch { }
                        }
                    }
                }
                catch { }
                finally
                {
                    if (ps != null)
                    {
                        foreach (var p in ps) { try { p.Dispose(); } catch { } }
                    }
                }

                if (pids.Count == 0) continue;

                Win32Helper.EnumWindows((h, lp) =>
                {
                    uint wpid;
                    Win32Helper.GetWindowThreadProcessId(h, out wpid);
                    if (!pids.Contains(wpid)) return true;
                    if (!Win32Helper.IsWindowVisible(h) || Win32Helper.IsIconic(h)) return true;
                    Win32Helper.RECT rc;
                    if (!Win32Helper.GetWindowRect(h, out rc)) return true;
                    int w = rc.Right - rc.Left;
                    int ht = rc.Bottom - rc.Top;
                    if (w < 320 || ht < 180) return true;
                    int area = w * ht;
                    if (area > bestArea)
                    {
                        bestArea = area;
                        mainHwnd = h;
                        var sbC = new StringBuilder(128);
                        var sbT = new StringBuilder(256);
                        Win32Helper.GetClassName(h, sbC, sbC.Capacity);
                        Win32Helper.GetWindowText(h, sbT, sbT.Capacity);
                        mainClass = sbC.ToString();
                        mainTitle = sbT.ToString();
                    }
                    return true;
                }, IntPtr.Zero);

                if (mainHwnd != IntPtr.Zero)
                {
                    targetProcName = pname;
                    break;
                }
            }

            if (!anyProcessFound)
            {
                MaybeWriteLog(false, false, IntPtr.Zero, "", "", new List<string>(), 0, new List<string>(), new List<string>(), -1, -1, "no_player_process");
                return;
            }

            if (mainHwnd == IntPtr.Zero)
            {
                MaybeWriteLog(true, false, IntPtr.Zero, "", "", new List<string>(), 0, new List<string>(), new List<string>(), -1, -1, "window_minimized_or_hidden:" + firstFoundProcName);
                return;
            }

            var childClasses = new List<string>();
            var childClassSet = new HashSet<string>();
            var nudgeTargets = new List<IntPtr> { mainHwnd };
            Win32Helper.EnumChildWindows(mainHwnd, (ch, lp) =>
            {
                var sb = new StringBuilder(128);
                Win32Helper.GetClassName(ch, sb, sb.Capacity);
                string cls = sb.ToString();
                if (!string.IsNullOrEmpty(cls) && childClassSet.Add(cls))
                    childClasses.Add(cls);
                if (cls.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0
                    || cls.IndexOf("Cef", StringComparison.OrdinalIgnoreCase) >= 0
                    || cls.IndexOf("UI", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    nudgeTargets.Add(ch);
                }
                return true;
            }, IntPtr.Zero);

            // Periodically send WM_GETOBJECT (OBJID_CLIENT=-4) to activate Chromium/CEF accessibility tree
            if ((DateTime.UtcNow - _lastNudgeUtc).TotalSeconds >= 5.0)
            {
                _lastNudgeUtc = DateTime.UtcNow;
                foreach (var nh in nudgeTargets)
                {
                    try
                    {
                        IntPtr dummy;
                        Win32Helper.SendMessageTimeout(nh, 0x003D, IntPtr.Zero, new IntPtr(-4), 0x0002, 80, out dummy);
                    }
                    catch { }
                }
            }

            var sampleTexts = new List<string>();
            var sliderSamples = new List<string>();
            var standaloneTimes = new List<double>();
            double parsedPos = -1.0;
            double parsedDur = -1.0;
            int elemCount = 0;

            try
            {
                var root = UIA.AutomationElement.FromHandle(mainHwnd);
                if (root != null)
                {
                    var cacheReq = new UIA.CacheRequest();
                    cacheReq.Add(UIA.AutomationElement.NameProperty);
                    cacheReq.Add(UIA.AutomationElement.ControlTypeProperty);
                    UIA.AutomationElementCollection all;
                    using (cacheReq.Activate())
                    {
                        all = root.FindAll(UIA.TreeScope.Descendants, TargetControlCondition);
                    }
                    if (all != null)
                    {
                        int cap = Math.Min(all.Count, 450);
                        elemCount = all.Count;
                        for (int i = 0; i < cap; i++)
                        {
                            UIA.AutomationElement el;
                            try { el = all[i]; } catch { continue; }
                            if (el == null) continue;

                            string name = "";
                            UIA.ControlType ct = null;
                            try
                            {
                                name = (el.Cached.Name ?? "").Trim();
                                ct = el.Cached.ControlType;
                            }
                            catch
                            {
                                try
                                {
                                    name = (el.Current.Name ?? "").Trim();
                                    ct = el.Current.ControlType;
                                }
                                catch { continue; }
                            }

                            if (!string.IsNullOrEmpty(name))
                            {
                                if (sampleTexts.Count < 25 && name.Length <= 80)
                                    sampleTexts.Add(name);

                                if (parsedPos < 0)
                                {
                                    var cm = RxCombinedTime.Match(name);
                                    if (cm.Success)
                                    {
                                        double pSec = int.Parse(cm.Groups[1].Value) * 60 + int.Parse(cm.Groups[2].Value);
                                        double dSec = int.Parse(cm.Groups[3].Value) * 60 + int.Parse(cm.Groups[4].Value);
                                        if (dSec >= 15 && dSec <= 1800 && pSec <= dSec + 2)
                                        {
                                            parsedPos = pSec;
                                            parsedDur = dSec;
                                        }
                                    }
                                    else
                                    {
                                        var sm = RxStandaloneTime.Match(name);
                                        if (sm.Success)
                                        {
                                            double tSec = int.Parse(sm.Groups[1].Value) * 60 + int.Parse(sm.Groups[2].Value);
                                            if (tSec <= 1800) standaloneTimes.Add(tSec);
                                        }
                                    }
                                }
                            }

                            if (ct == UIA.ControlType.Slider || ct == UIA.ControlType.ProgressBar)
                            {
                                try
                                {
                                    object patObj;
                                    if (el.TryGetCurrentPattern(UIA.RangeValuePattern.Pattern, out patObj))
                                    {
                                        var rv = (UIA.RangeValuePattern)patObj;
                                        double v = rv.Current.Value;
                                        double mx = rv.Current.Maximum;
                                        if (sliderSamples.Count < 5)
                                            sliderSamples.Add(string.Format("{0}|{1:0.##}/{2:0.##}", name, v, mx));
                                        if (parsedPos < 0 && mx > 15 && mx <= 1800 && v >= 0 && v <= mx + 2)
                                        {
                                            parsedPos = v;
                                            parsedDur = mx;
                                        }
                                        else if (parsedPos < 0 && mx > 10000 && mx <= 1800000 && v >= 0 && v <= mx + 2000)
                                        {
                                            parsedPos = v / 1000.0;
                                            parsedDur = mx / 1000.0;
                                        }
                                    }
                                }
                                catch { }
                            }
                        }

                        if (parsedPos < 0 && standaloneTimes.Count >= 2)
                        {
                            for (int i = 0; i + 1 < standaloneTimes.Count; i++)
                            {
                                double t1 = standaloneTimes[i];
                                double t2 = standaloneTimes[i + 1];
                                if (t2 >= 15 && t2 <= 1800 && t1 <= t2 + 2)
                                {
                                    parsedPos = t1;
                                    parsedDur = t2;
                                    break;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            string status = parsedPos >= 0 ? "ok:" + targetProcName : "no_time_node:" + targetProcName;
            MaybeWriteLog(true, true, mainHwnd, mainClass, mainTitle, childClasses, elemCount, sampleTexts, sliderSamples, parsedPos, parsedDur, status);

            if (parsedPos >= 0 && _onProgressRead != null)
                _onProgressRead(parsedPos, parsedDur, targetProcName);
        }

        private void MaybeWriteLog(bool found, bool visible, IntPtr hwnd, string cls, string title, List<string> childClasses, int elemCount, List<string> sampleTexts, List<string> sliderSamples, double pos, double dur, string status)
        {
            if (!WriteDebugJson) return;
            if ((DateTime.UtcNow - _lastLogWriteUtc).TotalSeconds < 2.5) return;
            _lastLogWriteUtc = DateTime.UtcNow;
            try
            {
                var doc = new Dictionary<string, object>
                {
                    { "timestamp", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
                    { "kugouFound", found },
                    { "windowVisible", visible },
                    { "mainHwnd", hwnd != IntPtr.Zero ? ("0x" + hwnd.ToInt64().ToString("X")) : "0x0" },
                    { "windowClass", cls },
                    { "windowTitle", title },
                    { "childClasses", childClasses },
                    { "elementCount", elemCount },
                    { "sampleTexts", sampleTexts },
                    { "sliderSamples", sliderSamples },
                    { "parsedPosSec", pos },
                    { "parsedDurSec", dur },
                    { "status", status }
                };
                File.WriteAllText(_probeLogPath, _jss.Serialize(doc), Encoding.UTF8);
            }
            catch { }
        }
    }

    [DataContract]
    public class CachedLyrics
    {
        [DataMember] public string Source = "";
        [DataMember] public string Format = "lrc"; // krc | lrc
        [DataMember] public string Content = "";
        [DataMember] public string TranslationLrc = "";
        [DataMember] public string RomajiLrc = "";
        [DataMember] public double Duration = 0;
        [DataMember] public double UserOffsetSec = 0;
    }

    [DataContract]
    public class ThemePresetData
    {
        [DataMember] public string WebSkinName = "snow-night";
        [DataMember] public string Theme = "SnowWhite";
        [DataMember] public bool UseCustomColors = false;
        [DataMember] public bool UseGradientColor = false;
        [DataMember] public string CustomOnColor = "#F0F7FF";
        [DataMember] public string CustomOnEndColor = "#B993FF";
        [DataMember] public string CustomOffColor = "#8CB2D4";
        [DataMember] public string CustomGlowColor = "#6EA8FF";
        [DataMember] public double UnsungOpacity = 0.54;
        [DataMember] public string FontFamily = "Noto Serif SC";
        [DataMember] public string CustomFontFile = "";
        [DataMember] public int FontWeight = 500;
        [DataMember] public double FontSize = 36;
        [DataMember] public double LetterSpacing = 1.0;
        [DataMember] public double GlowScale = 1.0;
        [DataMember] public double Opacity = 0.95;
        [DataMember] public string LyricLayout = "Dual";
        [DataMember] public bool? ShowCoverArt;
        [DataMember] public string CoverStyle = "";
        [DataMember] public bool? EnableSpectrumBar;
        [DataMember] public bool? ShowMeta;
        [DataMember] public bool ShowPrevLine = false;
        [DataMember] public bool ShowNextLine = true;
        [DataMember] public bool? ShowTranslation;
        [DataMember] public bool? ShowRomaji;
        [DataMember] public bool? KaraokeSweep;
        [DataMember] public bool EnableWordLift = false;
        [DataMember] public bool EnableParticles = true;
        [DataMember] public bool? EnableAudioReactive;
        [DataMember] public string AnimStyle = "FoliaSpring";
        [DataMember] public string MotionSpeed = "Normal";
        [DataMember] public string TextAlign = "Center";
        [DataMember] public string TextShadowStyle = "Soft";
        [DataMember] public string CustomCss = "";
        [DataMember] public double TiltY = 0.0;
        [DataMember] public double TiltX = 0.0;
        [DataMember] public double TiltZ = 0.0;
        [DataMember] public string WallpaperAdaptMode = "Off";
        [DataMember] public bool AmbientHalo = false;
        [DataMember] public string Shadow3dStyle = "";
        [DataMember] public double? Shadow3dDepth;
        [DataMember] public string ParticleStyle = "";
        [DataMember] public double? SubFontScale;
        [DataMember] public double? LineGapScale;
    }

    public class ThemePalette
    {
        public string Name;
        public string SungColor;
        public string UnsungColor;
        public string GlowColor;
        public double GlowBlur;
        public double GlowOpacity;
        public string PrevColor;
        public string NextColor;
        public string TransColor;
        public string MetaColor;
        public string DotColor;
    }

    public class LyricWord
    {
        public double OffsetSec;
        public double DurationSec;
        public string Text;
        public double WeightStart;
        public double WeightEnd;
    }

    public class LyricLine
    {
        public double Time;
        public double Duration; // >0 if from KRC
        public string Text;
        public string Translation;
        public string Romaji;
        public List<LyricWord> Words;
        public double TotalWeight;
    }

    public class LyricCandidateInfo
    {
        public string Source = "";
        public string Title = "";
        public string Artist = "";
        public int DurationSec = 0;
        public string Badge = "";
        public string KugouId = "";
        public string KugouAccessKey = "";
        public string NetEaseSongId = "";
        public string QqSongMid = "";
        public string LrcLibSynced = "";
        public string LrcLibPlain = "";
        public CachedLyrics Prefetched = null;
    }

    public class LyricCandidatePreview
    {
        public bool Ok = false;
        public string SummaryBadge = "";
        public List<string> SampleLines = new List<string>();
        public string ErrorMessage = "";
    }

    public class AppUpdateInfo
    {
        public bool Success = false;
        public string Error = "";
        public string CurrentVersion = SnowLyricsWindow.AppVersion;
        public string LatestVersion = "";
        public bool HasUpdate = false;
        public string ReleaseDate = "";
        public string SizeText = "";
        public string Sha256 = "";
        public string DownloadUrl = "";
        public string ReleaseUrl = "";
        public string Changelog = "";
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

    public class SnowLyricsWindow : Window
    {
        public const string AppVersion = "8.2";
        public const string UpdateManifestUrl = "https://xz.saisqi.xyz/version.json";
        public const string DownloadSiteUrl = "https://xz.saisqi.xyz/";

        private readonly string _baseDir;
        private readonly string _configPath;
        private readonly string _cacheDir;
        private readonly string _themesDir;
        private AppConfig _cfg;

        // WebView2 DIY Skin Host (Windowless CoreWebView2CompositionController + DirectComposition)
        private Grid _outerHost;
        private WebSkinOverlayForm _overlayForm;
        private CoreWebView2CompositionController _compCtrl;
        private IntPtr _dcompDev = IntPtr.Zero;
        private IntPtr _dcompTarget = IntPtr.Zero;
        private IntPtr _dcompVisual = IntPtr.Zero;
        private DateTime _lastExStyleCheckUtc = DateTime.MinValue;
        private CoreWebView2 _webCore;
        private readonly StringBuilder _fastPushSb = new StringBuilder(192);
        private bool _webFullSyncNeeded = true;
        private int _lastFullLineIdx = -999;
        private int _lastFullLyricsVer = -1;
        private bool _lastFullPlaying = false;
        private bool _lastFullLocked = false;
        private bool _lastFullFaded = false;
        private bool _lastFullInterlude = false;
        private bool _lastFullPreSong = false;
        private string _lastFullLineText = null;
        private double _dpiScale = 1.0;
        private double _targetDipHeight = 128.0;
        private bool _lyricsVisible = true;
        private bool _webReady = false;
        private bool _webSkinIniting;
        private FileSystemWatcher _skinWatcher;
        private DispatcherTimer _skinReloadTimer;
        private static readonly Dictionary<string, MediaBrush> _frozenBrushCache = new Dictionary<string, MediaBrush>();
        private DateTime _lastWebPush = DateTime.MinValue;
        private readonly JavaScriptSerializer _webJss = new JavaScriptSerializer();
        private double _stageLeft = 0, _stageTop = 0, _stageRight = 720, _stageBottom = 120;
        private bool _hasStageBounds = false;
        private bool? _effectiveClickThrough = null;
        private bool? _appliedOverlayTopmost = null;
        private bool _webHovering = false;
        private static readonly object _ioSyncLock = new object();
        private string _curMetaText = "";
        private string _curPrevText = "";
        private string _curLineText = "等待播放音乐...";
        private string _curTransText = "";
        private string _curNextText = "拖动可调位置 · 滚轮调字号 · Ctrl+Alt+K 锁定/解锁";
        private bool _curInInterlude = false;
        private double _curInterludeRemain = 0.0;
        private bool _curPreSong = false;
        private bool _waitingForAudioOnset = false;
        private DateTime _audioOnsetWaitStart = DateTime.MinValue;
        private int _lyricsVersion = 0;
        private string _currentRomaji = "";
        private int _lastPushedWordsLineIdx = -2;
        private int _lastPushedWordsVer = -1;
        private string _currentCoverDataUri = "";
        private string _lastPushedCoverUri = null;
        private KugouUiaProbe _uiaProbe;
        private DateTime _lastUiaSyncUtc = DateTime.MinValue;
        private double _lastUiaRawPos = -1.0;
        private readonly uint _ownPid = (uint)Process.GetCurrentProcess().Id;
        private bool _userHidden = false;
        private bool _fullscreenYielded = false;
        private DateTime _lastFullscreenCheckUtc = DateTime.MinValue;
        private double _smoothedAudioLevel = 0.0;

        private static readonly byte[] KrcXorKey = new byte[]
        {
            64, 71, 97, 119, 94, 50, 116, 71, 81, 54, 49, 45, 206, 210, 110, 105
        };

        private readonly Dictionary<string, ThemePalette> _themes = new Dictionary<string, ThemePalette>
        {
            { "SnowWhite", new ThemePalette
            {
                Name = "雪夜冷白 (推荐)",
                SungColor = "#EAF3FF",
                UnsungColor = "#8CB2D4",
                GlowColor = "#6EA8FF",
                GlowBlur = 22,
                GlowOpacity = 0.86,
                PrevColor = "#68C4D8F5",
                NextColor = "#AAD8E8FF",
                TransColor = "#C4DCEAFF",
                MetaColor = "#A0CFE4FF",
                DotColor = "#B8D8FF"
            }},
            { "AuroraBlue", new ThemePalette
            {
                Name = "极光微蓝",
                SungColor = "#EEFFFF",
                UnsungColor = "#82AEDEE8",
                GlowColor = "#6EE7D8",
                GlowBlur = 24,
                GlowOpacity = 0.88,
                PrevColor = "#66A8D8E0",
                NextColor = "#A8C6F0F5",
                TransColor = "#C4D2F7F5",
                MetaColor = "#9EC0F4F2",
                DotColor = "#88F2E6"
            }},
            { "AmberGold", new ThemePalette
            {
                Name = "圣诞琥珀金",
                SungColor = "#FFF2CF",
                UnsungColor = "#88E8CA9C",
                GlowColor = "#FFAD3B",
                GlowBlur = 26,
                GlowOpacity = 0.95,
                PrevColor = "#6AE2C290",
                NextColor = "#B0F2D5A5",
                TransColor = "#CCF8DBA8",
                MetaColor = "#AAFFCF80",
                DotColor = "#FFC86E"
            }},
            { "WarmNight", new ThemePalette
            {
                Name = "暖光冬夜",
                SungColor = "#FFFDF6",
                UnsungColor = "#8CEAE2D4",
                GlowColor = "#FFC966",
                GlowBlur = 24,
                GlowOpacity = 0.92,
                PrevColor = "#6CE2D9CA",
                NextColor = "#AEEAE2D4",
                TransColor = "#CCFFEBD2",
                MetaColor = "#AAFFD89B",
                DotColor = "#FFD796"
            }}
        };

        // UI Elements
        private Border _rootBorder;
        private TextBlock _metaText;
        private TextBlock _prevLyric;
        private Grid _currentContainer;
        private TranslateTransform _currentSlide;
        private TextBlock _unsungLyric;
        private TextBlock _sungLyric;
        private DropShadowEffect _sungGlow;
        private MediaLinearGradientBrush _sweepMask;
        private GradientStop _stopStart;
        private GradientStop _stopMid;
        private GradientStop _stopEnd;
        private TextBlock _transLyric;
        private StackPanel _interludePanel;
        private Ellipse[] _interludeDots;
        private TextBlock _nextLyric;
        private StackPanel _hoverBar;
        private TextBlock _timeReadout;
        private Border _toastBorder;
        private TextBlock _toastText;

        // Tray
        private WinForms.NotifyIcon _trayIcon;
        private WinForms.ToolStripMenuItem _menuSong;
        private WinForms.ToolStripMenuItem _menuLock;
        private WinForms.ToolStripMenuItem _menuStartup;
        private HwndSource _hwndSource;

        // Playback & Sync state
        private FoliaStageClient _foliaStage;
        private DateTime _lastStageEventUtc = DateTime.MinValue;
        private string _stageCoverSongId = "";
        private GlobalSystemMediaTransportControlsSessionManager _smtcMgr;
        private GlobalSystemMediaTransportControlsSession _hookedSession;
        private bool _isPollingSmtc = false;
        private string _currentSongId = "";
        private string _currentTitle = "";
        private string _currentArtist = "";
        private List<LyricLine> _lyrics = new List<LyricLine>();
        private int _currentIndex = -1;
        private double _timeOffset = 0.0;
        private string _songOffsetsPath;
        private readonly Dictionary<string, double> _songOffsets = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private double _basePosSec = 0.0;
        private double _playbackRate = 1.0;
        private double GetPlaybackSeconds() { return _basePosSec + _stopwatch.Elapsed.TotalSeconds * _playbackRate; }
        private double _lastSmtcPos = -1.0;
        private DateTime _lastSmtcChangeUtc = DateTime.MinValue;
        private DateTimeOffset _lastSmtcUpdatedTime = DateTimeOffset.MinValue;
        private double _pendingSeekPos = -1;
        private bool _dbgSmtc;
        private string _dbgPath;
        private bool _useSmtcTime = false;
        private bool _isPlaying = false;
        private DateTime _pausedSince = DateTime.MinValue;
        private bool _isAutoFaded = false;
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private readonly Stopwatch _coldStartSw = Stopwatch.StartNew();
        private long _hostVisibleMs = -1;
        private long _coldStartMs = -1;
        private System.Threading.Tasks.Task<CoreWebView2Environment> _preEnvTask;
        private bool _lowMemMode = false;
        private CancellationTokenSource _fetchCts;
        private bool _isHovering = false;
        private DateTime _toastHideAt = DateTime.MinValue;
        private int _toastSeq = 0;
        private CachedLyrics _currentRawLyrics = null;
        private bool _lastAppliedFilterCredits = true;

        private string _currentSourceBadge = "待机中";
        private SettingsWindow _settingsWin;
        private bool _isClosingApp = false;

        public AppConfig Config { get { return _cfg; } }
        public Dictionary<string, ThemePalette> Themes { get { return _themes; } }
        public bool IsClosingApp { get { return _isClosingApp; } }
        public string CacheDirPath { get { return _cacheDir; } }
        public string FontsDirPath { get { return FontsDir; } }

        private DispatcherTimer _renderTimer;
        private DispatcherTimer _smtcTimer;
        private DispatcherTimer _saveDebounceTimer;
        private DispatcherTimer _wallpaperTimer;
        private DispatcherTimer _guide3dHideTimer;

        private const string WakeEventName = "Local\\SnowLyrics_WakeUp_Event";
        private EventWaitHandle _wakeEvent;
        private volatile bool _wakeStop = false;
        private bool _idleTrimDone = false;

        private string _backdropTone = "dark";
        private double _backdropLuma = 0.25;
        private string _backdropRgb = "64,148,226";
        private string _backdropShadowRgb = "14,34,64";
        private bool _backdropHasSample = false;
        private int _backdropSamplingFlag = 0;
        private DateTime _guide3dUntilUtc = DateTime.MinValue;
        private string _albumOnHex = "";
        private string _albumEndHex = "";
        private string _albumGlowHex = "";
        private string _albumParticleRgb = "";
        private bool _albumHasColors = false;
        private string _albumSongId = "";

        public string BackdropTone { get { return _backdropTone ?? "dark"; } }
        public double BackdropLuma { get { return _backdropLuma; } }
        public string BackdropRgb { get { return _backdropRgb ?? "64,148,226"; } }
        public bool BackdropHasSample { get { return _backdropHasSample; } }

        public string BackdropStatusSummary
        {
            get
            {
                string mode = _cfg.WallpaperAdaptMode ?? "Off";
                if (string.Equals(mode, "Off", StringComparison.OrdinalIgnoreCase))
                    return "未开启（手动固定风格）";
                if (string.Equals(mode, "AlbumArt", StringComparison.OrdinalIgnoreCase))
                    return _albumHasColors ? "专辑封面流光 · 已提取当前曲目双主色" : "专辑封面流光 · 等待歌曲封面...";
                if (!_backdropHasSample)
                    return "正在采样歌词下方壁纸区域...";
                int pct = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, _backdropLuma)) * 100.0);
                string toneLabel = _backdropTone == "light" ? "晴朗浅底" : "深色暗底";
                string modeLabel = string.Equals(mode, "FullHarmony", StringComparison.OrdinalIgnoreCase) ? "取色融合" : "明暗自适应";
                return string.Format("{0} · 亮度 {1}% · {2}", toneLabel, pct, modeLabel);
            }
        }

        private readonly bool _openSettingsOnStart;
        private readonly bool _captureSettingsOnStart;

        public SnowLyricsWindow(bool openSettingsOnStart = false, bool captureSettingsOnStart = false)
        {
            _openSettingsOnStart = openSettingsOnStart;
            _captureSettingsOnStart = captureSettingsOnStart;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 12;
            _baseDir = IOPath.GetDirectoryName(typeof(SnowLyricsWindow).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            _configPath = IOPath.Combine(_baseDir, "config.json");
            _songOffsetsPath = IOPath.Combine(_baseDir, "song-offsets.json");
            _cacheDir = IOPath.Combine(_baseDir, "cache");
            _themesDir = IOPath.Combine(_baseDir, "themes");
            LoadConfig();
            LoadSongOffsets();
            _lastAppliedFilterCredits = _cfg.FilterCredits;

            Title = "SnowLyrics";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = !_cfg.UseWebSkin;
            Background = MediaBrushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            if (_cfg.UseWebSkin)
            {
                SizeToContent = SizeToContent.Manual;
                Height = 250;
            }
            else
            {
                SizeToContent = SizeToContent.Height;
            }
            Width = _cfg.Width;
            Topmost = _cfg.Topmost;
            try
            {
                string pngPath = IOPath.Combine(_baseDir, "SnowLyrics.png");
                if (File.Exists(pngPath))
                {
                    var bi = new System.Windows.Media.Imaging.BitmapImage();
                    bi.BeginInit();
                    bi.UriSource = new Uri(pngPath, UriKind.Absolute);
                    bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bi.EndInit();
                    bi.Freeze();
                    Icon = bi;
                }
                else
                {
                    string icoPath = IOPath.Combine(_baseDir, "SnowLyrics-wings.ico");
                    if (!File.Exists(icoPath)) icoPath = IOPath.Combine(_baseDir, "SnowLyrics.ico");
                    if (File.Exists(icoPath))
                    {
                        var dec = new System.Windows.Media.Imaging.IconBitmapDecoder(
                            new Uri(icoPath, UriKind.Absolute),
                            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                        Icon = dec.Frames[0];
                    }
                }
            }
            catch { }

            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            BuildUi();
            if (_cfg.UseWebSkin && Directory.Exists(_themesDir))
            {
                _preEnvTask = CreateWebViewEnvAsync();
            }
            BuildTray();

            SourceInitialized += OnSourceInitialized;
            if (_openSettingsOnStart || _captureSettingsOnStart)
            {
                Loaded += (s, e) =>
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                    {
                        OpenSettingsWindow();
                        if (_captureSettingsOnStart && _settingsWin != null)
                        {
                            var capTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                            capTimer.Tick += (ts, te) =>
                            {
                                capTimer.Stop();
                                _settingsWin.ExportTabScreenshots(IOPath.Combine(_baseDir, "screenshots"));
                            };
                            capTimer.Start();
                        }
                    }));
                };
            }
            Loaded += OnLoaded;
            Closed += OnClosed;

            MouseLeftButtonDown += (s, e) =>
            {
                if (!_cfg.Locked && e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                    _cfg.Left = Math.Round(Left);
                    _cfg.Top = Math.Round(Top);
                    SaveConfig();
                }
            };

            MouseEnter += (s, e) =>
            {
                _isHovering = true;
                if (!_cfg.Locked)
                {
                    _rootBorder.Background = BrushFromHex("#2A120E0A");
                    _rootBorder.BorderBrush = BrushFromHex("#3CFFE6C0");
                    _hoverBar.Opacity = 1;
                    _hoverBar.IsHitTestVisible = true;
                }
            };

            MouseLeave += (s, e) =>
            {
                _isHovering = false;
                if (!_cfg.Locked)
                {
                    _rootBorder.Background = _ambientMist;
                    _rootBorder.BorderBrush = MediaBrushes.Transparent;
                    _hoverBar.Opacity = 0;
                    _hoverBar.IsHitTestVisible = false;
                }
            };

            AllowDrop = true;
            DragOver += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                    e.Effects = DragDropEffects.Copy;
                else
                    e.Effects = DragDropEffects.None;
                e.Handled = true;
            };
            Drop += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null && files.Length > 0)
                        HandleDroppedFile(files[0]);
                }
            };

            MouseWheel += (s, e) =>
            {
                if (!_cfg.Locked)
                {
                    _cfg.FontSize = e.Delta > 0
                        ? Math.Min(54, _cfg.FontSize + 2)
                        : Math.Max(18, _cfg.FontSize - 2);
                    ApplyVisualSettings();
                    SaveConfig();
                    ShowToast("字号 " + (int)_cfg.FontSize + " px");
                }
            };

            _renderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) }; // ~60fps silky sweep
            _renderTimer.Tick += (s, e) => UpdateLyricRender();

            _smtcTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            _smtcTimer.Tick += async (s, e) => await PollSmtcAsync();

            _wallpaperTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2400) };
            _wallpaperTimer.Tick += (s, e) => TriggerBackdropSampleAsync();
        }

        private RadialGradientBrush _ambientMist;

        private void BuildUi()
        {
            _ambientMist = new RadialGradientBrush
            {
                GradientOrigin = new MediaPoint(0.5, 0.5),
                Center = new MediaPoint(0.5, 0.5),
                RadiusX = 0.52,
                RadiusY = 0.56,
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(ColorFromHex("#42070910"), 0.0),
                    new GradientStop(ColorFromHex("#22070910"), 0.58),
                    new GradientStop(ColorFromHex("#00070910"), 1.0)
                }
            };

            _rootBorder = new Border
            {
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(32, 16, 32, 16),
                Background = _ambientMist,
                BorderThickness = new Thickness(1),
                BorderBrush = MediaBrushes.Transparent
            };

            var stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            // 1. Subtle Song Info
            _metaText = new TextBlock
            {
                Text = "",
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 780,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 0.85
                }
            };
            stack.Children.Add(_metaText);

            // 2. Previous Sung Line (soft faded echo)
            _prevLyric = new TextBlock
            {
                Text = "",
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 760,
                Margin = new Thickness(0, 0, 0, 8),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 0.82
                }
            };
            stack.Children.Add(_prevLyric);

            // 3. Interlude Breathing Dots (visible during long intros / instrumental breaks)
            _interludePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 8),
                Visibility = Visibility.Collapsed
            };
            _interludeDots = new Ellipse[3];
            for (int i = 0; i < 3; i++)
            {
                var dot = new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Margin = new Thickness(6, 0, 6, 0),
                    Fill = BrushFromHex("#FFD796"),
                    Opacity = 0.4,
                    Effect = new DropShadowEffect
                    {
                        Color = ColorFromHex("#FFC870"),
                        BlurRadius = 10,
                        ShadowDepth = 0,
                        Opacity = 0.85
                    }
                };
                _interludeDots[i] = dot;
                _interludePanel.Children.Add(dot);
            }
            stack.Children.Add(_interludePanel);

            // 4. Current Lyric Line: Layered Unsung (calm mist) + Sung (warm glow sweep)
            _currentSlide = new TranslateTransform(0, 0);
            _currentContainer = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransform = _currentSlide
            };

            _unsungLyric = new TextBlock
            {
                Text = "等待播放音乐...",
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 780,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 0.86
                }
            };

            _sungGlow = new DropShadowEffect
            {
                Color = ColorFromHex("#FFC870"),
                BlurRadius = 20,
                ShadowDepth = 0,
                Opacity = 0.85
            };

            _stopStart = new GradientStop(Colors.White, 0.0);
            _stopMid = new GradientStop(Colors.White, 1.0);
            _stopEnd = new GradientStop(Colors.Transparent, 1.0);
            _sweepMask = new MediaLinearGradientBrush
            {
                StartPoint = new MediaPoint(0, 0.5),
                EndPoint = new MediaPoint(1, 0.5),
                GradientStops = new GradientStopCollection { _stopStart, _stopMid, _stopEnd }
            };

            _sungLyric = new TextBlock
            {
                Text = "等待播放音乐...",
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 780,
                Effect = _sungGlow,
                OpacityMask = _sweepMask
            };

            _currentContainer.Children.Add(_unsungLyric);
            _currentContainer.Children.Add(_sungLyric);
            stack.Children.Add(_currentContainer);

            // 5. Bilingual Translation Line (auto-collapses if no translation)
            _transLyric = new TextBlock
            {
                Text = "",
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 750,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.82
                }
            };
            stack.Children.Add(_transLyric);

            // 6. Next Unsung Line (soft snow mist preview)
            _nextLyric = new TextBlock
            {
                Text = "拖动可调位置 · 滚轮调字号 · Ctrl+Alt+K 锁定/解锁",
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 760,
                Margin = new Thickness(0, 10, 0, 0),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 0.85
                }
            };
            stack.Children.Add(_nextLyric);

            // 7. Whisper-soft hover toolbar
            _hoverBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 0),
                Opacity = 0,
                IsHitTestVisible = false
            };

            _timeReadout = new TextBlock
            {
                Text = "00:00",
                Foreground = BrushFromHex("#CCFFEBD0"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 11
            };
            _hoverBar.Children.Add(_timeReadout);
            _hoverBar.Children.Add(MakeToolBtn("« 10s", () => AdjustOffset(-10.0)));
            _hoverBar.Children.Add(MakeToolBtn("-0.5s", () => AdjustOffset(-0.5)));
            _hoverBar.Children.Add(MakeToolBtn("0:00", ResetTimerToZero));
            _hoverBar.Children.Add(MakeToolBtn("+0.5s", () => AdjustOffset(0.5)));
            _hoverBar.Children.Add(MakeToolBtn("10s »", () => AdjustOffset(10.0)));
            _hoverBar.Children.Add(MakeToolBtn("⚙ 设置", OpenSettingsWindow));
            _hoverBar.Children.Add(MakeToolBtn("🔒 锁定", () => ApplyLockState(true, true), true));
            stack.Children.Add(_hoverBar);

            // 8. Transient HUD Toast
            _toastText = new TextBlock
            {
                Text = "",
                Foreground = BrushFromHex("#FFF5E4"),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _toastBorder = new Border
            {
                Child = _toastText,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 3, 12, 3),
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = BrushFromHex("#9916120E"),
                BorderBrush = BrushFromHex("#44FFD28A"),
                BorderThickness = new Thickness(1),
                Opacity = 0,
                IsHitTestVisible = false
            };
            stack.Children.Add(_toastBorder);

            _rootBorder.Child = stack;
            _outerHost = new Grid();
            _outerHost.Children.Add(_rootBorder);
            Content = _outerHost;
        }

        private void UpdateDpiScale()
        {
            try
            {
                if (_overlayForm != null && !_overlayForm.IsDisposed && _overlayForm.IsHandleCreated)
                {
                    uint dpi = Win32Helper.GetDpiForWindow(_overlayForm.Handle);
                    if (dpi >= 96) { _dpiScale = dpi / 96.0; return; }
                }
            }
            catch { }
            if (_hwndSource != null && _hwndSource.CompositionTarget != null)
                _dpiScale = Math.Max(1.0, _hwndSource.CompositionTarget.TransformToDevice.M11);
        }

        private void SyncOverlayGeometry()
        {
            if (_overlayForm == null || _overlayForm.IsDisposed) return;
            UpdateDpiScale();
            int pxL = (int)Math.Round(_cfg.Left * _dpiScale);
            int pxT = (int)Math.Round(_cfg.Top * _dpiScale);
            int pxW = Math.Max(300, (int)Math.Round(_cfg.Width * _dpiScale));
            int pxH = Math.Max(52, (int)Math.Ceiling(_targetDipHeight * _dpiScale));
            try
            {
                var curRect = new System.Drawing.Rectangle(pxL, pxT, pxW, pxH);
                var scr = WinForms.Screen.FromRectangle(curRect);
                var wa = scr.WorkingArea;
                if (curRect.Right < wa.Left + 80 || curRect.Left > wa.Right - 80 ||
                    curRect.Bottom < wa.Top + 32 || curRect.Top > wa.Bottom - 32)
                {
                    pxL = Math.Max(wa.Left, Math.Min(wa.Right - pxW, pxL));
                    pxT = Math.Max(wa.Top, Math.Min(wa.Bottom - pxH, pxT));
                    _cfg.Left = Math.Round(pxL / _dpiScale);
                    _cfg.Top = Math.Round(pxT / _dpiScale);
                }
            }
            catch { }
            if (_overlayForm.Left != pxL || _overlayForm.Top != pxT || _overlayForm.Width != pxW || Math.Abs(_overlayForm.Height - pxH) >= 2)
                _overlayForm.SetBounds(pxL, pxT, pxW, pxH);
            if (_appliedOverlayTopmost != _cfg.Topmost)
            {
                Win32Helper.SetWindowPos(_overlayForm.Handle,
                    _cfg.Topmost ? Win32Helper.HWND_TOPMOST : Win32Helper.HWND_NOTOPMOST,
                    0, 0, 0, 0,
                    Win32Helper.SWP_NOMOVE | Win32Helper.SWP_NOSIZE | Win32Helper.SWP_NOACTIVATE);
                _appliedOverlayTopmost = _cfg.Topmost;
            }
            if (_compCtrl != null)
            {
                if (Math.Abs(_compCtrl.RasterizationScale - _dpiScale) > 0.001)
                    _compCtrl.RasterizationScale = _dpiScale;
                _compCtrl.Bounds = new System.Drawing.Rectangle(0, 0, _overlayForm.ClientSize.Width, _overlayForm.ClientSize.Height);
                DCompInterop.Commit(_dcompDev);
            }
        }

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

                if (action == "drag" && !_cfg.Locked)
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
                            if (_overlayForm == null || _overlayForm.IsDisposed || _cfg.Locked) return;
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
                else if (action == "wheel" && !_cfg.Locked)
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

                bool needFull = force
                    || _webFullSyncNeeded
                    || activeIdx != _lastFullLineIdx
                    || _lyricsVersion != _lastFullLyricsVer
                    || _isPlaying != _lastFullPlaying
                    || _cfg.Locked != _lastFullLocked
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
                    _fastPushSb.Append("}");
                    _webCore.PostWebMessageAsJson(_fastPushSb.ToString());
                    return;
                }

                _webFullSyncNeeded = false;
                _lastFullLineIdx = activeIdx;
                _lastFullLyricsVer = _lyricsVersion;
                _lastFullPlaying = _isPlaying;
                _lastFullLocked = _cfg.Locked;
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
                    { "showCoverArt", _cfg.ShowCoverArt },
                    { "coverStyle", string.Equals(_cfg.CoverStyle, "Rounded", StringComparison.OrdinalIgnoreCase) ? "rounded" : "vinyl" },
                    { "inInterlude", _curInInterlude },
                    { "interludeRemain", Math.Round(_curInterludeRemain, 2) },
                    { "preSong", _curPreSong },
                    { "offsetSec", Math.Round(_timeOffset, 2) },
                    { "timeText", GetCurrentTimeDisplay() },
                    { "isPlaying", _isPlaying },
                    { "locked", _cfg.Locked },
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

        private string FontsDir { get { return IOPath.Combine(_themesDir, "fonts"); } }
        private string PresetsDir { get { return IOPath.Combine(_baseDir, "presets"); } }

        public void HandleDroppedFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
            string ext = (IOPath.GetExtension(filePath) ?? "").ToLowerInvariant();
            if (ext == ".ttf" || ext == ".otf" || ext == ".woff2")
                ImportCustomFontFile(filePath);
            else if (ext == ".snowtheme")
                ImportPresetFile(filePath);
            else
                LoadLocalLrcFile(filePath);
        }

        public List<Tuple<string, string>> GetImportedFonts()
        {
            var list = new List<Tuple<string, string>>();
            try
            {
                if (Directory.Exists(FontsDir))
                {
                    foreach (var f in Directory.GetFiles(FontsDir))
                    {
                        string ext = (IOPath.GetExtension(f) ?? "").ToLowerInvariant();
                        if (ext == ".ttf" || ext == ".otf" || ext == ".woff2")
                            list.Add(Tuple.Create(IOPath.GetFileNameWithoutExtension(f), IOPath.GetFileName(f)));
                    }
                }
            }
            catch { }
            return list;
        }

        public bool ImportCustomFontFile(string srcPath)
        {
            try
            {
                if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return false;
                string ext = (IOPath.GetExtension(srcPath) ?? "").ToLowerInvariant();
                if (ext != ".ttf" && ext != ".otf" && ext != ".woff2") return false;
                Directory.CreateDirectory(FontsDir);
                string fn = IOPath.GetFileName(srcPath);
                string dst = IOPath.Combine(FontsDir, fn);
                if (!string.Equals(IOPath.GetFullPath(srcPath), IOPath.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
                    File.Copy(srcPath, dst, true);
                _cfg.CustomFontFile = fn;
                _cfg.FontFamily = IOPath.GetFileNameWithoutExtension(fn);
                ApplyAndSaveFromSettings("已导入并启用字体：" + _cfg.FontFamily);
                if (_settingsWin != null && _settingsWin.IsVisible) _settingsWin.SyncFromHost();
                return true;
            }
            catch { return false; }
        }

        private static readonly Regex RxCssImport = new Regex(@"@import\b[^;{}]*(?:;|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxCssUrl = new Regex(@"url\s*\(\s*(['""]?)\s*([^)'""\s]+)\s*\1\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxBracketSuffix = new Regex(@"\s*[\(\[（【].*?[\)\]）】]", RegexOptions.Compiled);
        private static readonly Regex RxArtistPrimary = new Regex(@"\s*[/,&、].*$", RegexOptions.Compiled);
        private static readonly Regex RxArtistSplit = new Regex(@"[/,&、，·\s]+", RegexOptions.Compiled);
        private static readonly Regex RxNormStrip = new Regex(@"[\s\p{P}\p{S}_\-]+", RegexOptions.Compiled);
        private static readonly Regex RxOffsetTag = new Regex(@"\[offset:([+-]?\d+)\]", RegexOptions.Compiled);
        private static readonly Regex RxKrcLine = new Regex(@"^\[(\d+),(\d+)\](.*)$", RegexOptions.Compiled);
        private static readonly Regex RxKrcWord = new Regex(@"<(\d+),(\d+),\d+>([^<]*)", RegexOptions.Compiled);
        private static readonly Regex RxKrcHasLine = new Regex(@"\[\d+,\d+\]", RegexOptions.Compiled);
        private static readonly Regex RxKrcLang = new Regex(@"\[language:([A-Za-z0-9+/=]+)\]", RegexOptions.Compiled);
        private static readonly Regex RxStripAngleTags = new Regex(@"<[^>]*>", RegexOptions.Compiled);
        private static readonly Regex RxLrcTimeTag = new Regex(@"\[(\d{1,2}):(\d{2})(?:[\.:](\d{1,3}))?\]", RegexOptions.Compiled);
        private static readonly Regex RxLrcHasTime = new Regex(@"\[\d{1,2}:\d{2}", RegexOptions.Compiled);
        private static readonly Regex RxDirtySymbols = new Regex(@"[♪♫♬♩🎵🎶★☆✦✧❖◆◇●○•]+", RegexOptions.Compiled);
        private static readonly Regex RxMultiSpace = new Regex(@"\s{2,}", RegexOptions.Compiled);
        private static readonly Regex RxCreditLine = new Regex(@"^(作词|作曲|编曲|制作人|混音|母带|录音|出品|发行|监制|吉他|贝斯|鼓|弦乐|和声|词|曲|Lyrics|Composed|Arranged|Producer|Mixed)\s*[:：]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxJsonEscape = new Regex(@"\\(u[0-9a-fA-F]{4}|.)", RegexOptions.Compiled);
        private static readonly Regex RxLrcLibSynced = new Regex("\"syncedLyrics\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"", RegexOptions.Compiled);

        private static string SanitizeCustomCss(string css)
        {
            if (string.IsNullOrWhiteSpace(css)) return "";
            string cleaned = RxCssImport.Replace(css, "");
            cleaned = RxCssUrl.Replace(cleaned, m =>
            {
                string rawUrl = (m.Groups[2].Value ?? "").Trim();
                bool safeLocal = rawUrl.StartsWith("https://snowlyrics.local/", StringComparison.OrdinalIgnoreCase)
                    || rawUrl.StartsWith("https://snowuserfonts.local/", StringComparison.OrdinalIgnoreCase)
                    || rawUrl.StartsWith("fonts/", StringComparison.OrdinalIgnoreCase)
                    || rawUrl.StartsWith("./", StringComparison.OrdinalIgnoreCase)
                    || rawUrl.StartsWith("../", StringComparison.OrdinalIgnoreCase);
                if (safeLocal && rawUrl.IndexOf("javascript:", StringComparison.OrdinalIgnoreCase) < 0)
                    return m.Value;
                return "url(\"about:blank\")";
            });
            return cleaned;
        }

        private static ThemePresetData PresetFromConfig(AppConfig c)
        {
            return new ThemePresetData
            {
                WebSkinName = string.IsNullOrEmpty(c.WebSkinName) ? "snow-night" : c.WebSkinName,
                Theme = c.Theme ?? "SnowWhite",
                UseCustomColors = c.UseCustomColors,
                UseGradientColor = c.UseGradientColor,
                CustomOnColor = c.CustomOnColor ?? "#F0F7FF",
                CustomOnEndColor = c.CustomOnEndColor ?? "#B993FF",
                CustomOffColor = c.CustomOffColor ?? "#8CB2D4",
                CustomGlowColor = c.CustomGlowColor ?? "#6EA8FF",
                UnsungOpacity = c.UnsungOpacity > 0.05 ? c.UnsungOpacity : 0.54,
                FontFamily = string.IsNullOrEmpty(c.FontFamily) ? "Noto Serif SC" : c.FontFamily,
                CustomFontFile = c.CustomFontFile ?? "",
                FontWeight = c.FontWeight > 0 ? c.FontWeight : 500,
                FontSize = c.FontSize >= 16 ? c.FontSize : 36,
                LetterSpacing = c.LetterSpacing,
                GlowScale = c.GlowScale >= 0 ? c.GlowScale : 1.0,
                Opacity = c.Opacity > 0.1 ? c.Opacity : 0.95,
                LyricLayout = string.IsNullOrEmpty(c.LyricLayout) ? "Dual" : c.LyricLayout,
                ShowCoverArt = c.ShowCoverArt,
                CoverStyle = string.IsNullOrEmpty(c.CoverStyle) ? "Vinyl" : c.CoverStyle,
                EnableSpectrumBar = c.EnableSpectrumBar,
                ShowMeta = c.ShowMeta,
                ShowPrevLine = c.ShowPrevLine,
                ShowNextLine = c.ShowNextLine,
                ShowTranslation = c.ShowTranslation,
                ShowRomaji = c.ShowRomaji,
                KaraokeSweep = c.KaraokeSweep,
                EnableWordLift = c.EnableWordLift,
                EnableParticles = c.EnableParticles,
                EnableAudioReactive = c.EnableAudioReactive,
                AnimStyle = string.IsNullOrEmpty(c.AnimStyle) ? "FoliaSpring" : c.AnimStyle,
                MotionSpeed = string.IsNullOrEmpty(c.MotionSpeed) ? "Normal" : c.MotionSpeed,
                TextAlign = string.IsNullOrEmpty(c.TextAlign) ? "Center" : c.TextAlign,
                TextShadowStyle = string.IsNullOrEmpty(c.TextShadowStyle) ? "Soft" : c.TextShadowStyle,
                CustomCss = SanitizeCustomCss(c.CustomCss),
                TiltY = c.TiltY,
                TiltX = c.TiltX,
                TiltZ = c.TiltZ,
                WallpaperAdaptMode = string.IsNullOrEmpty(c.WallpaperAdaptMode) ? "Off" : c.WallpaperAdaptMode,
                AmbientHalo = c.AmbientHalo,
                Shadow3dStyle = NormalizeShadow3dStyle(c.Shadow3dStyle),
                Shadow3dDepth = Math.Round(Math.Max(0.2, Math.Min(2.2, c.Shadow3dDepth > 0.05 ? c.Shadow3dDepth : 1.0)), 2),
                ParticleStyle = NormalizeParticleStyle(c.ParticleStyle),
                SubFontScale = Math.Round(Math.Max(0.35, Math.Min(0.70, c.SubFontScale > 0.25 ? c.SubFontScale : 0.48)), 2),
                LineGapScale = Math.Round(Math.Max(0.60, Math.Min(1.60, c.LineGapScale > 0.30 ? c.LineGapScale : 1.0)), 2)
            };
        }

        private void WritePresetToFile(ThemePresetData preset, string path)
        {
            WriteJsonAtomic(path, preset);
        }

        private static T ReadJsonNoBom<T>(string path) where T : class
        {
            byte[] raw = File.ReadAllBytes(path);
            int start = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            if (start >= raw.Length) return null;
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream(raw, start, raw.Length - start))
                return (T)ser.ReadObject(ms);
        }

        private void EnsureStarterPresets()
        {
            try
            {
                Directory.CreateDirectory(PresetsDir);
                var starterShadowDefaults = new Dictionary<string, Tuple<string, double>>(StringComparer.OrdinalIgnoreCase)
                {
                    { "莫奈极光无框", Tuple.Create("Mirror", 1.15) },
                    { "绘光香槟舞台", Tuple.Create("Extrude", 1.05) },
                    { "镜台灵魂出窍", Tuple.Create("Float", 1.15) },
                    { "雪夜冰晶渐变", Tuple.Create("Float", 1.00) },
                    { "浅色壁纸描边", Tuple.Create("Off", 1.00) },
                    { "落日流金暖夜", Tuple.Create("Floor", 1.10) },
                    { "晴空窗景电影感", Tuple.Create("Float", 1.05) },
                    { "清墨浅底", Tuple.Create("Off", 1.00) },
                    { "森系暖阳", Tuple.Create("Float", 0.95) },
                    { "落日余晖", Tuple.Create("Floor", 1.05) },
                    { "赛博霓虹夜", Tuple.Create("Chroma", 1.20) },
                    { "青绿竖排诗词", Tuple.Create("Float", 1.00) },
                    { "黑胶频谱流光", Tuple.Create("Float", 1.05) }
                };
                string[] existing = Directory.GetFiles(PresetsDir, "*.snowtheme");
                foreach (string f in existing)
                {
                    try
                    {
                        string raw = ReadTextSmartEncoding(f);
                        string pName = IOPath.GetFileNameWithoutExtension(f) ?? "";
                        Tuple<string, double> defShadow;
                        bool isStarter = starterShadowDefaults.TryGetValue(pName, out defShadow);
                        bool needMigrateGlow = raw.IndexOf("\"GlowLevel\"", StringComparison.Ordinal) >= 0;
                        bool needMigrateShadow = isStarter && raw.IndexOf("\"Shadow3dStyle\"", StringComparison.Ordinal) < 0;
                        if (needMigrateGlow || needMigrateShadow)
                        {
                            var parsed = ReadJsonNoBom<ThemePresetData>(f);
                            if (parsed != null)
                            {
                                if (!parsed.ShowMeta.HasValue) parsed.ShowMeta = true;
                                if (!parsed.ShowTranslation.HasValue) parsed.ShowTranslation = true;
                                if (!parsed.ShowRomaji.HasValue) parsed.ShowRomaji = true;
                                if (!parsed.KaraokeSweep.HasValue) parsed.KaraokeSweep = true;
                                if (!parsed.EnableAudioReactive.HasValue) parsed.EnableAudioReactive = false;
                                if (isStarter && string.IsNullOrEmpty(parsed.Shadow3dStyle))
                                {
                                    parsed.Shadow3dStyle = defShadow.Item1;
                                    if (!parsed.Shadow3dDepth.HasValue || parsed.Shadow3dDepth.Value < 0.15)
                                        parsed.Shadow3dDepth = defShadow.Item2;
                                }
                                parsed.CustomCss = SanitizeCustomCss(parsed.CustomCss);
                                WritePresetToFile(parsed, f);
                            }
                        }
                    }
                    catch { }
                }

                string pMonetPath = IOPath.Combine(PresetsDir, "莫奈极光无框.snowtheme");
                if (!File.Exists(pMonetPath))
                {
                    var pMonet = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Aurora",
                        CustomOnColor = "#7AEBFF",
                        CustomOnEndColor = "#B993FF",
                        CustomOffColor = "#8CB2D4",
                        CustomGlowColor = "#7E9BFF",
                        UnsungOpacity = 0.90,
                        FontFamily = "Noto Serif SC",
                        FontSize = 42.2,
                        FontWeight = 700,
                        LetterSpacing = 2.86,
                        GlowScale = 1.18,
                        Opacity = 1.0,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaMonet",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = true,
                        Shadow3dStyle = "Mirror",
                        Shadow3dDepth = 1.15
                    };
                    WritePresetToFile(pMonet, pMonetPath);
                }

                string pLumierePath = IOPath.Combine(PresetsDir, "绘光香槟舞台.snowtheme");
                if (!File.Exists(pLumierePath))
                {
                    var pLumiere = new ThemePresetData
                    {
                        WebSkinName = "warm-christmas",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Sunset",
                        CustomOnColor = "#FFE28A",
                        CustomOnEndColor = "#FF8BA7",
                        CustomOffColor = "#E2C4A8",
                        CustomGlowColor = "#FFB86C",
                        UnsungOpacity = 0.72,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 700,
                        LetterSpacing = 2.2,
                        GlowScale = 1.15,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaLumiere",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Extrude",
                        Shadow3dDepth = 1.05
                    };
                    WritePresetToFile(pLumiere, pLumierePath);
                }

                string pDioramaPath = IOPath.Combine(PresetsDir, "镜台灵魂出窍.snowtheme");
                if (!File.Exists(pDioramaPath))
                {
                    var pDiorama = new ThemePresetData
                    {
                        WebSkinName = "snow-night",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Ice",
                        CustomOnColor = "#F0F7FF",
                        CustomOnEndColor = "#7AEBFF",
                        CustomOffColor = "#8CB2D4",
                        CustomGlowColor = "#6EA8FF",
                        UnsungOpacity = 0.75,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 700,
                        LetterSpacing = 2.0,
                        GlowScale = 1.20,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaDiorama",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.15
                    };
                    WritePresetToFile(pDiorama, pDioramaPath);
                }

                string p1Path = IOPath.Combine(PresetsDir, "雪夜冰晶渐变.snowtheme");
                if (!File.Exists(p1Path))
                {
                    var p1 = new ThemePresetData
                    {
                        WebSkinName = "snow-night",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Aurora",
                        CustomOnColor = "#7AEBFF",
                        CustomOnEndColor = "#B993FF",
                        CustomOffColor = "#8CB2D4",
                        CustomGlowColor = "#72B6FF",
                        UnsungOpacity = 0.50,
                        AnimStyle = "MaskedRise",
                        MotionSpeed = "Normal",
                        GlowScale = 1.10,
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.00
                    };
                    WritePresetToFile(p1, p1Path);
                }

                string p2Path = IOPath.Combine(PresetsDir, "浅色壁纸描边.snowtheme");
                if (!File.Exists(p2Path))
                {
                    var p2 = new ThemePresetData
                    {
                        WebSkinName = "cinema-sub",
                        UseCustomColors = true,
                        UseGradientColor = false,
                        Theme = "Moon",
                        CustomOnColor = "#FFFFFF",
                        CustomOffColor = "#DCE6F2",
                        CustomGlowColor = "#4A90E2",
                        UnsungOpacity = 0.76,
                        TextShadowStyle = "Outline",
                        FontWeight = 700,
                        AnimStyle = "RiseFade",
                        MotionSpeed = "Snappy",
                        GlowScale = 0.70,
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = true,
                        Shadow3dStyle = "Off",
                        Shadow3dDepth = 1.00
                    };
                    WritePresetToFile(p2, p2Path);
                }

                string p3Path = IOPath.Combine(PresetsDir, "落日流金暖夜.snowtheme");
                if (!File.Exists(p3Path))
                {
                    var p3 = new ThemePresetData
                    {
                        WebSkinName = "warm-christmas",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Sunset",
                        CustomOnColor = "#FFE28A",
                        CustomOnEndColor = "#FF8BA7",
                        CustomOffColor = "#E2C4A8",
                        CustomGlowColor = "#FFB86C",
                        UnsungOpacity = 0.52,
                        AnimStyle = "RiseFade",
                        MotionSpeed = "Slow",
                        GlowScale = 1.08,
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Floor",
                        Shadow3dDepth = 1.10
                    };
                    WritePresetToFile(p3, p3Path);
                }

                string pSkyPath = IOPath.Combine(PresetsDir, "晴空窗景电影感.snowtheme");
                if (!File.Exists(pSkyPath))
                {
                    var pSky = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Moon",
                        CustomOnColor = "#FFFFFF",
                        CustomOnEndColor = "#DFF4FF",
                        CustomOffColor = "#EAF7FF",
                        CustomGlowColor = "#5EC2FF",
                        UnsungOpacity = 0.88,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 700,
                        LetterSpacing = 2.4,
                        GlowScale = 0.88,
                        Opacity = 1.0,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaMonet",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        TiltY = 0.0,
                        TiltX = 0.0,
                        TiltZ = -2.0,
                        WallpaperAdaptMode = "FullHarmony",
                        AmbientHalo = true,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.05
                    };
                    WritePresetToFile(pSky, pSkyPath);
                }

                string pInkPath = IOPath.Combine(PresetsDir, "清墨浅底.snowtheme");
                if (!File.Exists(pInkPath))
                {
                    var pInk = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Moon",
                        CustomOnColor = "#173A5E",
                        CustomOnEndColor = "#2A638C",
                        CustomOffColor = "#4A7496",
                        CustomGlowColor = "#FFFFFF",
                        UnsungOpacity = 0.72,
                        FontFamily = "Noto Serif SC",
                        FontSize = 39.0,
                        FontWeight = 700,
                        LetterSpacing = 2.0,
                        GlowScale = 0.85,
                        Opacity = 1.0,
                        TextShadowStyle = "None",
                        TextAlign = "Center",
                        AnimStyle = "FoliaMonet",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = false,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AutoContrast",
                        AmbientHalo = false,
                        Shadow3dStyle = "Off",
                        Shadow3dDepth = 1.00
                    };
                    WritePresetToFile(pInk, pInkPath);
                }

                string pForestPath = IOPath.Combine(PresetsDir, "森系暖阳.snowtheme");
                if (!File.Exists(pForestPath))
                {
                    var pForest = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "SnowWhite",
                        CustomOnColor = "#FFFDF4",
                        CustomOnEndColor = "#C9F2A8",
                        CustomOffColor = "#B8D9B0",
                        CustomGlowColor = "#9BE078",
                        UnsungOpacity = 0.84,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 600,
                        LetterSpacing = 2.2,
                        GlowScale = 0.85,
                        Opacity = 1.0,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaLumiere",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "FullHarmony",
                        AmbientHalo = true,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 0.95
                    };
                    WritePresetToFile(pForest, pForestPath);
                }

                string pSunsetPath = IOPath.Combine(PresetsDir, "落日余晖.snowtheme");
                if (!File.Exists(pSunsetPath))
                {
                    var pSunset = new ThemePresetData
                    {
                        WebSkinName = "warm-christmas",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Sunset",
                        CustomOnColor = "#FFE08A",
                        CustomOnEndColor = "#FF849B",
                        CustomOffColor = "#E5C3B0",
                        CustomGlowColor = "#FFA26B",
                        UnsungOpacity = 0.80,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 700,
                        LetterSpacing = 2.2,
                        GlowScale = 1.05,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaLumiere",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "FullHarmony",
                        AmbientHalo = true,
                        Shadow3dStyle = "Floor",
                        Shadow3dDepth = 1.05
                    };
                    WritePresetToFile(pSunset, pSunsetPath);
                }

                string pCyberPath = IOPath.Combine(PresetsDir, "赛博霓虹夜.snowtheme");
                if (!File.Exists(pCyberPath))
                {
                    var pCyber = new ThemePresetData
                    {
                        WebSkinName = "snow-night",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Aurora",
                        CustomOnColor = "#56F0FF",
                        CustomOnEndColor = "#FF6CE5",
                        CustomOffColor = "#7C92C4",
                        CustomGlowColor = "#B35CFF",
                        UnsungOpacity = 0.72,
                        FontFamily = "Noto Serif SC",
                        FontSize = 42.0,
                        FontWeight = 700,
                        LetterSpacing = 2.4,
                        GlowScale = 1.25,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaDiorama",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "Off",
                        AmbientHalo = false,
                        Shadow3dStyle = "Chroma",
                        Shadow3dDepth = 1.20
                    };
                    WritePresetToFile(pCyber, pCyberPath);
                }

                string pVertPath = IOPath.Combine(PresetsDir, "青绿竖排诗词.snowtheme");
                if (!File.Exists(pVertPath))
                {
                    var pVert = new ThemePresetData
                    {
                        WebSkinName = "snow-night",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "SnowWhite",
                        CustomOnColor = "#F2FFF8",
                        CustomOnEndColor = "#8AE8D2",
                        CustomOffColor = "#8EC8B8",
                        CustomGlowColor = "#5CD6B8",
                        UnsungOpacity = 0.70,
                        FontFamily = "朱雀仿宋",
                        FontSize = 38.0,
                        FontWeight = 500,
                        LetterSpacing = 3.2,
                        GlowScale = 1.0,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaLumiere",
                        MotionSpeed = "Normal",
                        LyricLayout = "Vertical",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        ShowCoverArt = true,
                        CoverStyle = "Vinyl",
                        EnableSpectrumBar = false,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        ParticleStyle = "Sakura",
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "FullHarmony",
                        AmbientHalo = false,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.00,
                        TiltY = -6.0,
                        TiltX = 2.0,
                        TiltZ = 0.0
                    };
                    WritePresetToFile(pVert, pVertPath);
                }

                string pVinylPath = IOPath.Combine(PresetsDir, "黑胶频谱流光.snowtheme");
                if (!File.Exists(pVinylPath))
                {
                    var pVinyl = new ThemePresetData
                    {
                        WebSkinName = "apple-glass",
                        UseCustomColors = true,
                        UseGradientColor = true,
                        Theme = "Aurora",
                        CustomOnColor = "#7AEBFF",
                        CustomOnEndColor = "#B993FF",
                        CustomOffColor = "#8CB2D4",
                        CustomGlowColor = "#7E9BFF",
                        UnsungOpacity = 0.74,
                        FontFamily = "Noto Serif SC",
                        FontSize = 40.0,
                        FontWeight = 500,
                        LetterSpacing = 1.8,
                        GlowScale = 1.15,
                        Opacity = 0.98,
                        TextShadowStyle = "Soft",
                        TextAlign = "Center",
                        AnimStyle = "FoliaMonet",
                        MotionSpeed = "Normal",
                        LyricLayout = "Dual",
                        ShowMeta = true,
                        ShowPrevLine = false,
                        ShowNextLine = true,
                        ShowTranslation = true,
                        ShowRomaji = true,
                        ShowCoverArt = true,
                        CoverStyle = "Vinyl",
                        EnableSpectrumBar = true,
                        KaraokeSweep = true,
                        EnableWordLift = false,
                        EnableParticles = true,
                        ParticleStyle = "Snow",
                        EnableAudioReactive = false,
                        WallpaperAdaptMode = "AlbumArt",
                        AmbientHalo = false,
                        Shadow3dStyle = "Float",
                        Shadow3dDepth = 1.05,
                        TiltY = -8.0,
                        TiltX = 2.0,
                        TiltZ = -2.0
                    };
                    WritePresetToFile(pVinyl, pVinylPath);
                }
            }
            catch { }
        }

        public List<string> GetSavedPresetNames()
        {
            var list = new List<string>();
            try
            {
                EnsureStarterPresets();
                if (Directory.Exists(PresetsDir))
                {
                    foreach (var f in Directory.GetFiles(PresetsDir, "*.snowtheme").OrderBy(x => x))
                        list.Add(IOPath.GetFileNameWithoutExtension(f));
                }
            }
            catch { }
            return list;
        }

        public bool SaveCurrentAsPreset(string name)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(name)) return false;
                string clean = name.Trim();
                foreach (char c in IOPath.GetInvalidFileNameChars())
                    clean = clean.Replace(c.ToString(), "");
                if (string.IsNullOrEmpty(clean)) return false;
                Directory.CreateDirectory(PresetsDir);
                WritePresetToFile(PresetFromConfig(_cfg), IOPath.Combine(PresetsDir, clean + ".snowtheme"));
                _cfg.ActivePresetName = clean;
                SaveConfig();
                ShowToast("已保存预设：" + clean);
                return true;
            }
            catch { return false; }
        }

        public bool ExportPresetToFile(string dstPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dstPath)) return false;
                WritePresetToFile(PresetFromConfig(_cfg), dstPath);
                ShowToast("已导出预设：" + IOPath.GetFileName(dstPath));
                return true;
            }
            catch { return false; }
        }

        public bool ApplyPresetFromFile(string filePath)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return false;
                var p = ReadJsonNoBom<ThemePresetData>(filePath);
                if (p == null) return false;

                // Apply visual & motion DIY properties while preserving window position/lock/sync settings
                _cfg.WebSkinName = string.IsNullOrEmpty(p.WebSkinName) ? "snow-night" : p.WebSkinName;
                _cfg.UseCustomColors = p.UseCustomColors;
                _cfg.UseGradientColor = p.UseGradientColor;
                _cfg.Theme = p.Theme ?? "SnowWhite";
                _cfg.CustomOnColor = p.CustomOnColor ?? "#F0F7FF";
                _cfg.CustomOnEndColor = p.CustomOnEndColor ?? "#B993FF";
                _cfg.CustomOffColor = p.CustomOffColor ?? "#8CB2D4";
                _cfg.CustomGlowColor = p.CustomGlowColor ?? "#6EA8FF";
                _cfg.UnsungOpacity = p.UnsungOpacity > 0.05 ? p.UnsungOpacity : 0.54;
                _cfg.FontFamily = string.IsNullOrEmpty(p.FontFamily) ? "Noto Serif SC" : p.FontFamily;
                _cfg.CustomFontFile = p.CustomFontFile ?? "";
                _cfg.FontWeight = p.FontWeight > 0 ? p.FontWeight : 500;
                _cfg.FontSize = p.FontSize >= 16 ? p.FontSize : 36;
                _cfg.LetterSpacing = p.LetterSpacing;
                _cfg.GlowScale = p.GlowScale >= 0 ? p.GlowScale : 1.0;
                _cfg.Opacity = p.Opacity > 0.1 ? p.Opacity : 0.95;
                _cfg.LyricLayout = string.IsNullOrEmpty(p.LyricLayout) ? "Dual" : p.LyricLayout;
                if (p.ShowCoverArt.HasValue) _cfg.ShowCoverArt = p.ShowCoverArt.Value;
                if (!string.IsNullOrWhiteSpace(p.CoverStyle))
                    _cfg.CoverStyle = string.Equals(p.CoverStyle, "Rounded", StringComparison.OrdinalIgnoreCase) ? "Rounded" : "Vinyl";
                if (p.EnableSpectrumBar.HasValue) _cfg.EnableSpectrumBar = p.EnableSpectrumBar.Value;
                _cfg.ShowMeta = p.ShowMeta.HasValue ? p.ShowMeta.Value : true;
                _cfg.ShowPrevLine = p.ShowPrevLine;
                _cfg.ShowNextLine = p.ShowNextLine;
                _cfg.ShowTranslation = p.ShowTranslation.HasValue ? p.ShowTranslation.Value : true;
                _cfg.ShowRomaji = p.ShowRomaji.HasValue ? p.ShowRomaji.Value : true;
                _cfg.KaraokeSweep = p.KaraokeSweep.HasValue ? p.KaraokeSweep.Value : true;
                _cfg.AnimStyle = string.IsNullOrEmpty(p.AnimStyle) ? "RiseFade" : p.AnimStyle;
                _cfg.MotionSpeed = string.IsNullOrEmpty(p.MotionSpeed) ? "Normal" : p.MotionSpeed;
                _cfg.TextAlign = string.IsNullOrEmpty(p.TextAlign) ? "Center" : p.TextAlign;
                _cfg.TextShadowStyle = string.IsNullOrEmpty(p.TextShadowStyle) ? "Soft" : p.TextShadowStyle;
                _cfg.EnableParticles = p.EnableParticles;
                _cfg.EnableWordLift = p.EnableWordLift;
                _cfg.EnableAudioReactive = p.EnableAudioReactive.HasValue ? p.EnableAudioReactive.Value : false;
                _cfg.CustomCss = SanitizeCustomCss(p.CustomCss ?? "");
                // 窗口位置、锁定状态与 3D 空间姿态均属于用户桌面布局，切换视觉预设不破坏已调好的 3D 角度
                // 仅当预设明确非空指定了 WallpaperAdaptMode 时才更新适配开关，防止旧预设误关用户壁纸适配
                if (!string.IsNullOrEmpty(p.WallpaperAdaptMode))
                {
                    _cfg.WallpaperAdaptMode = p.WallpaperAdaptMode;
                    _cfg.AmbientHalo = p.AmbientHalo;
                }
                if (!string.IsNullOrWhiteSpace(p.Shadow3dStyle))
                {
                    _cfg.Shadow3dStyle = NormalizeShadow3dStyle(p.Shadow3dStyle);
                    _cfg.Enable3dCastShadow = !string.Equals(_cfg.Shadow3dStyle, "Off", StringComparison.OrdinalIgnoreCase);
                }
                if (p.Shadow3dDepth.HasValue && p.Shadow3dDepth.Value >= 0.15)
                {
                    _cfg.Shadow3dDepth = Math.Max(0.2, Math.Min(2.2, p.Shadow3dDepth.Value));
                }
                if (!string.IsNullOrWhiteSpace(p.ParticleStyle))
                {
                    _cfg.ParticleStyle = NormalizeParticleStyle(p.ParticleStyle);
                }
                if (p.SubFontScale.HasValue && p.SubFontScale.Value >= 0.25)
                {
                    _cfg.SubFontScale = Math.Max(0.35, Math.Min(0.70, p.SubFontScale.Value));
                }
                if (p.LineGapScale.HasValue && p.LineGapScale.Value >= 0.30)
                {
                    _cfg.LineGapScale = Math.Max(0.60, Math.Min(1.60, p.LineGapScale.Value));
                }
                _cfg.ActivePresetName = IOPath.GetFileNameWithoutExtension(filePath) ?? "";

                SelectWebSkin(_cfg.WebSkinName);
                ApplyAndSaveFromSettings("已切换预设：" + IOPath.GetFileNameWithoutExtension(filePath));
                if (!string.Equals(_cfg.WallpaperAdaptMode, "Off", StringComparison.OrdinalIgnoreCase))
                    TriggerBackdropSampleAsync();
                if (_settingsWin != null && _settingsWin.IsVisible) _settingsWin.SyncFromHost();
                return true;
            }
            catch { return false; }
        }

        public bool ImportPresetFile(string srcPath)
        {
            try
            {
                if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return false;
                Directory.CreateDirectory(PresetsDir);
                string fn = IOPath.GetFileName(srcPath);
                if (!fn.EndsWith(".snowtheme", StringComparison.OrdinalIgnoreCase))
                    fn = IOPath.GetFileNameWithoutExtension(fn) + ".snowtheme";
                string dst = IOPath.Combine(PresetsDir, fn);
                if (!string.Equals(IOPath.GetFullPath(srcPath), IOPath.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
                    File.Copy(srcPath, dst, true);
                return ApplyPresetFromFile(dst);
            }
            catch { return false; }
        }

        public void ApplyNamedPreset(string presetName)
        {
            ApplyPresetFromFile(IOPath.Combine(PresetsDir, presetName + ".snowtheme"));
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

        private Button MakeToolBtn(string text, Action onClick, bool accent = false)
        {
            var btn = new Button
            {
                Content = text,
                Margin = accent ? new Thickness(6, 0, 0, 0) : new Thickness(2, 0, 2, 0),
                Padding = accent ? new Thickness(10, 3, 10, 3) : new Thickness(8, 3, 8, 3),
                Foreground = BrushFromHex(accent ? "#FFF7E8" : "#FFEBD0"),
                Background = BrushFromHex(accent ? "#773C2912" : "#55161310"),
                BorderBrush = BrushFromHex(accent ? "#88FFD080" : "#44FFEBD0"),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                FontSize = 11,
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                    "<Border x:Name='Bd' CornerRadius='7' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>" +
                    "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
                    "</Border>" +
                    "<ControlTemplate.Triggers>" +
                    "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='BorderBrush' Value='#AAFFD080'/></Trigger>" +
                    "</ControlTemplate.Triggers>" +
                    "</ControlTemplate>")
            };
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private void ShowToast(string msg)
        {
            if (string.IsNullOrWhiteSpace(msg)) return;
            if (_webReady && _webCore != null)
            {
                try
                {
                    var tPayload = new Dictionary<string, object>
                    {
                        { "toast", msg },
                        { "seq", ++_toastSeq }
                    };
                    _webCore.PostWebMessageAsJson(_webJss.Serialize(tPayload));
                    return;
                }
                catch { }
            }
            _toastText.Text = msg;
            _toastHideAt = DateTime.UtcNow.AddMilliseconds(1700);
            var fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160));
            _toastBorder.BeginAnimation(OpacityProperty, fadeIn);
        }

        private void BuildTray()
        {
            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = CreateTrayIcon(),
                Text = "SnowLyrics v7.6 雪夜桌面歌词",
                Visible = true
            };

            Action syncUi = () =>
            {
                ApplyAndSaveFromSettings(null);
                if (_settingsWin != null && _settingsWin.IsVisible) _settingsWin.SyncFromHost();
            };

            var menu = new WinForms.ContextMenuStrip();
            var menuLook = new WinForms.ToolStripMenuItem("外观");
            var menuLyric = new WinForms.ToolStripMenuItem("歌词");
            var menuTool = new WinForms.ToolStripMenuItem("工具");
            _menuSong = new WinForms.ToolStripMenuItem("等待播放音乐...") { Enabled = false };
            menu.Items.Add(_menuSong);
            menu.Items.Add("⚙ 打开设置中心", null, (s, e) => OpenSettingsWindow());
            menu.Items.Add("🔍 搜词 / 换源...", null, (s, e) => OpenSettingsToLyricsSearch());
            menu.Items.Add("👁 显示 / 隐藏桌面歌词 (Ctrl+Alt+L)", null, (s, e) => ToggleVisibility());
            menu.Items.Add(new WinForms.ToolStripSeparator());

            _menuLock = new WinForms.ToolStripMenuItem("🔒 锁定位置 / 点击穿透 (Ctrl+Alt+K)")
            {
                CheckOnClick = true,
                Checked = _cfg.Locked
            };
            _menuLock.Click += (s, e) => ApplyLockState(_menuLock.Checked, true);
            menu.Items.Add(_menuLock);

            var menuTop = new WinForms.ToolStripMenuItem("📌 窗口始终置顶")
            {
                CheckOnClick = true,
                Checked = _cfg.Topmost
            };
            menuTop.Click += (s, e) => { _cfg.Topmost = menuTop.Checked; syncUi(); };
            menuLook.DropDownItems.Add(menuTop);

            var menuSweep = new WinForms.ToolStripMenuItem("✨ 已唱/未唱逐字扫光")
            {
                CheckOnClick = true,
                Checked = _cfg.KaraokeSweep
            };
            menuSweep.Click += (s, e) => { _cfg.KaraokeSweep = menuSweep.Checked; syncUi(); };
            menuLyric.DropDownItems.Add(menuSweep);

            var menuTrans = new WinForms.ToolStripMenuItem("🌐 显示双语翻译")
            {
                CheckOnClick = true,
                Checked = _cfg.ShowTranslation
            };
            menuTrans.Click += (s, e) => { _cfg.ShowTranslation = menuTrans.Checked; syncUi(); };
            menuLyric.DropDownItems.Add(menuTrans);

            var menuPrev = new WinForms.ToolStripMenuItem("📜 显示上一句（已唱余韵）")
            {
                CheckOnClick = true,
                Checked = _cfg.ShowPrevLine
            };
            menuPrev.Click += (s, e) => { _cfg.ShowPrevLine = menuPrev.Checked; syncUi(); };
            menuLyric.DropDownItems.Add(menuPrev);

            var menuMeta = new WinForms.ToolStripMenuItem("🎵 显示歌曲名")
            {
                CheckOnClick = true,
                Checked = _cfg.ShowMeta
            };
            menuMeta.Click += (s, e) => { _cfg.ShowMeta = menuMeta.Checked; syncUi(); };
            menuLyric.DropDownItems.Add(menuMeta);

            var menuAutoHide = new WinForms.ToolStripMenuItem("🌙 暂停 5 秒后自动渐隐")
            {
                CheckOnClick = true,
                Checked = _cfg.AutoHideOnPause
            };
            menuAutoHide.Click += (s, e) => { _cfg.AutoHideOnPause = menuAutoHide.Checked; syncUi(); };
            menuLyric.DropDownItems.Add(menuAutoHide);

            // Timing submenu
            var menuTime = new WinForms.ToolStripMenuItem("⏱ 歌词时间微调 (Ctrl+Alt+←/→)");
            menuTime.DropDownItems.Add("🎯 对齐到当前句 (Ctrl+Alt+Enter)", null, (s, e) => AlignToNearestLine());
            menuTime.DropDownItems.Add(new WinForms.ToolStripSeparator());
            menuTime.DropDownItems.Add("提前 2.0 秒 (-2s)", null, (s, e) => AdjustOffset(-2.0));
            menuTime.DropDownItems.Add("提前 0.5 秒 (-0.5s)", null, (s, e) => AdjustOffset(-0.5));
            menuTime.DropDownItems.Add("延后 0.5 秒 (+0.5s)", null, (s, e) => AdjustOffset(0.5));
            menuTime.DropDownItems.Add("延后 2.0 秒 (+2s)", null, (s, e) => AdjustOffset(2.0));
            menuTime.DropDownItems.Add("从头重新计时 (0:00)", null, (s, e) => ResetTimerToZero());
            menuLyric.DropDownItems.Add(menuTime);

            // Personal .snowtheme Presets submenu (dynamically refreshed with active check state)
            var menuTheme = new WinForms.ToolStripMenuItem("🎨 切换主题预设");
            menuTheme.DropDownOpening += (s, e) =>
            {
                menuTheme.DropDownItems.Clear();
                string curActive = _cfg.ActivePresetName ?? "";
                foreach (var pName in GetSavedPresetNames())
                {
                    string pn = pName;
                    var item = new WinForms.ToolStripMenuItem(pn);
                    item.Checked = string.Equals(pn, curActive, StringComparison.OrdinalIgnoreCase);
                    item.Click += (cs, ce) => ApplyNamedPreset(pn);
                    menuTheme.DropDownItems.Add(item);
                }
            };
            menuLook.DropDownItems.Add(menuTheme);

            // Glow intensity submenu (uses GlowScale)
            var menuGlow = new WinForms.ToolStripMenuItem("💫 发光强度");
            foreach (var g in new[] {
                Tuple.Create("柔和 (50%)", 0.5),
                Tuple.Create("标准 (100%)", 1.0),
                Tuple.Create("梦幻强光 (170%)", 1.7)
            })
            {
                double gs = g.Item2;
                menuGlow.DropDownItems.Add(g.Item1, null, (s, e) => { _cfg.GlowScale = gs; syncUi(); });
            }
            menuLook.DropDownItems.Add(menuGlow);

            // Opacity submenu
            var menuOp = new WinForms.ToolStripMenuItem("🫧 整体透明度");
            foreach (double op in new[] { 0.50, 0.75, 0.95, 1.0 })
            {
                double opCopy = op;
                menuOp.DropDownItems.Add(((int)Math.Round(op * 100)) + "%", null, (s, e) => { _cfg.Opacity = opCopy; syncUi(); });
            }
            menuLook.DropDownItems.Add(menuOp);

            // Font submenu
            var menuFont = new WinForms.ToolStripMenuItem("🔤 字体风格");
            foreach (var f in new[] {
                Tuple.Create("思源宋体 (冬夜文艺·推荐)", "Noto Serif SC"),
                Tuple.Create("思源黑体 (极简现代)", "Noto Sans SC"),
                Tuple.Create("微软雅黑 (清晰柔和)", "Microsoft YaHei UI"),
                Tuple.Create("楷体", "KaiTi")
            })
            {
                string fn = f.Item2;
                menuFont.DropDownItems.Add(f.Item1, null, (s, e) => { _cfg.CustomFontFile = ""; _cfg.FontFamily = fn; syncUi(); });
            }
            menuLook.DropDownItems.Add(menuFont);

            // Size submenu
            var menuSize = new WinForms.ToolStripMenuItem("📏 字号大小");
            foreach (int sz in new[] { 24, 30, 36, 44, 56 })
            {
                int szCopy = sz;
                menuSize.DropDownItems.Add(sz + " px", null, (s, e) => { _cfg.FontSize = szCopy; syncUi(); });
            }
            menuLook.DropDownItems.Add(menuSize);

            menuTool.DropDownItems.Add("🔄 重新拉取当前歌词（跳过缓存）", null, (s, e) => RefetchCurrentLyrics());
            menuTool.DropDownItems.Add("🧹 清空本地歌词缓存", null, (s, e) => ClearCachePublic());
            menuTool.DropDownItems.Add("🪟 归位到雪夜窗景中央", null, (s, e) => MoveToPreset("SnowWindow"));

            _menuStartup = new WinForms.ToolStripMenuItem("🚀 开机自动启动")
            {
                CheckOnClick = true,
                Checked = IsStartupEnabled()
            };
            _menuStartup.Click += (s, e) =>
            {
                SetStartupEnabled(_menuStartup.Checked);
                ShowToast(_menuStartup.Checked ? "已开启开机自启动" : "已关闭开机自启动");
            };
            menuTool.DropDownItems.Add(_menuStartup);

            menu.Items.Add(menuLook);
            menu.Items.Add(menuLyric);
            menu.Items.Add(menuTool);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("❌ 退出 SnowLyrics", null, (s, e) => ExitApplication());

            menu.Opening += (s, e) =>
            {
                _menuLock.Checked = _cfg.Locked;
                menuTop.Checked = _cfg.Topmost;
                menuSweep.Checked = _cfg.KaraokeSweep;
                menuTrans.Checked = _cfg.ShowTranslation;
                menuPrev.Checked = _cfg.ShowPrevLine;
                menuMeta.Checked = _cfg.ShowMeta;
                menuAutoHide.Checked = _cfg.AutoHideOnPause;
                _menuStartup.Checked = IsStartupEnabled();
                menuTheme.DropDownItems.Clear();
                foreach (var pName in GetSavedPresetNames())
                {
                    string pn = pName;
                    menuTheme.DropDownItems.Add(pn, null, (ps, pe) => ApplyNamedPreset(pn));
                }
            };

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left) OpenSettingsWindow();
            };
        }

        public void OpenSettingsWindow()
        {
            Dispatcher.Invoke(() =>
            {
                if (_settingsWin == null) _settingsWin = new SettingsWindow(this);
                _settingsWin.SyncFromHost();
                _settingsWin.Show();
                if (_settingsWin.WindowState == WindowState.Minimized)
                    _settingsWin.WindowState = WindowState.Normal;
                _settingsWin.Activate();
            });
        }

        public void OpenSettingsToLyricsSearch()
        {
            Dispatcher.Invoke(() =>
            {
                if (_settingsWin == null) _settingsWin = new SettingsWindow(this);
                _settingsWin.SyncFromHost();
                _settingsWin.Show();
                if (_settingsWin.WindowState == WindowState.Minimized)
                    _settingsWin.WindowState = WindowState.Normal;
                _settingsWin.Activate();
                _settingsWin.OpenLyricsSearch();
            });
        }

        public void ExitApplication()
        {
            _isClosingApp = true;
            if (_settingsWin != null)
            {
                try { _settingsWin.Close(); } catch { }
            }
            Close();
        }

        private void ScheduleSaveConfig()
        {
            if (_saveDebounceTimer == null)
            {
                _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                _saveDebounceTimer.Tick += (s, e) =>
                {
                    _saveDebounceTimer.Stop();
                    SaveConfig();
                };
            }
            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Start();
        }

        private static readonly Dictionary<string, string> _webFontAliasCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> _userFontFileCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static MediaFontFamily FindMatchingSystemFont(string family)
        {
            string raw = (family ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return null;
            foreach (var sf in Fonts.SystemFontFamilies)
            {
                if (string.Equals(sf.Source, raw, StringComparison.OrdinalIgnoreCase))
                    return sf;
                foreach (var val in sf.FamilyNames.Values)
                {
                    if (string.Equals(val, raw, StringComparison.OrdinalIgnoreCase))
                        return sf;
                }
            }
            return null;
        }

        private static string ResolveWebFontFamily(string family)
        {
            string raw = (family ?? "Noto Serif SC").Trim();
            if (string.IsNullOrEmpty(raw)) return "Noto Serif SC";
            if (raw.IndexOf(',') >= 0
                || string.Equals(raw, "Noto Serif SC", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "Noto Sans SC", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "KaiTi", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "FangSong", StringComparison.OrdinalIgnoreCase))
            {
                return raw;
            }
            string cached;
            if (_webFontAliasCache.TryGetValue(raw, out cached)) return cached;
            string resolved = raw;
            try
            {
                var sf = FindMatchingSystemFont(raw);
                if (sf != null)
                {
                    var names = new List<string>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    Action<string> addName = n =>
                    {
                        if (!string.IsNullOrWhiteSpace(n) && seen.Add(n.Trim()))
                            names.Add(n.Trim());
                    };
                    addName(raw);
                    addName(sf.Source);
                    var zhCn = System.Windows.Markup.XmlLanguage.GetLanguage("zh-cn");
                    var enUs = System.Windows.Markup.XmlLanguage.GetLanguage("en-us");
                    var zhTw = System.Windows.Markup.XmlLanguage.GetLanguage("zh-tw");
                    string locName;
                    if (sf.FamilyNames.TryGetValue(zhCn, out locName)) addName(locName);
                    if (sf.FamilyNames.TryGetValue(enUs, out locName)) addName(locName);
                    if (sf.FamilyNames.TryGetValue(zhTw, out locName)) addName(locName);
                    foreach (var v in sf.FamilyNames.Values) addName(v);
                    if (names.Count > 0) resolved = string.Join(", ", names);
                }
            }
            catch { }
            _webFontAliasCache[raw] = resolved;
            return resolved;
        }

        private static string ResolveUserFontFile(string family, int desiredWeight)
        {
            string raw = (family ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return "";
            string key = raw + "|" + desiredWeight;
            string cached;
            if (_userFontFileCache.TryGetValue(key, out cached)) return cached;

            string result = "";
            try
            {
                string userFontsDir = IOPath.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "Windows", "Fonts");
                if (Directory.Exists(userFontsDir))
                {
                    if (!userFontsDir.EndsWith(IOPath.DirectorySeparatorChar.ToString()))
                        userFontsDir += IOPath.DirectorySeparatorChar;

                    var sf = FindMatchingSystemFont(raw);
                    if (sf != null)
                    {
                        int bestDiff = int.MaxValue;
                        foreach (var tf in sf.GetTypefaces())
                        {
                            GlyphTypeface gtf;
                            if (!tf.TryGetGlyphTypeface(out gtf) || gtf.FontUri == null || !gtf.FontUri.IsFile) continue;
                            string localPath = gtf.FontUri.LocalPath;
                            if (string.IsNullOrEmpty(localPath)) continue;
                            if (!localPath.StartsWith(userFontsDir, StringComparison.OrdinalIgnoreCase)) continue;
                            string ext = (IOPath.GetExtension(localPath) ?? "").ToLowerInvariant();
                            if (ext != ".ttf" && ext != ".otf" && ext != ".woff2") continue;

                            int stylePenalty = tf.Style == FontStyles.Normal ? 0 : 1000;
                            int diff = Math.Abs(tf.Weight.ToOpenTypeWeight() - desiredWeight) + stylePenalty;
                            if (diff < bestDiff)
                            {
                                bestDiff = diff;
                                result = localPath.Substring(userFontsDir.Length).Replace('\\', '/');
                            }
                        }
                    }
                }
            }
            catch { result = ""; }

            _userFontFileCache[key] = result;
            return result;
        }

        public void ApplyAndSaveFromSettings(string toast)
        {
            _webFullSyncNeeded = true;
            if (_cfg.FilterCredits != _lastAppliedFilterCredits && _currentRawLyrics != null && !string.IsNullOrWhiteSpace(_currentRawLyrics.Content))
            {
                _lyrics = ParseCachedLyrics(_currentRawLyrics);
                _lyricsVersion++;
                _currentIndex = -1;
            }
            if (!_cfg.AutoHideOnPause && _isAutoFaded) RestoreFromAutoFade();
            if (!string.Equals(_cfg.WallpaperAdaptMode ?? "Off", "Off", StringComparison.OrdinalIgnoreCase))
                TriggerBackdropSampleAsync();
            ApplyVisualSettings();
            UpdateLyricRender();
            PushStateToWebSkin(true);
            if (!string.IsNullOrEmpty(toast))
            {
                SaveConfig();
                ShowToast(toast);
            }
            else
            {
                ScheduleSaveConfig();
            }
        }

        public void Flash3dAlignGuide()
        {
            _guide3dUntilUtc = DateTime.UtcNow.AddMilliseconds(1600);
            _webFullSyncNeeded = true;
            PushStateToWebSkin(true);
            if (_guide3dHideTimer == null)
            {
                _guide3dHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1650) };
                _guide3dHideTimer.Tick += (s, e) =>
                {
                    _guide3dHideTimer.Stop();
                    if (DateTime.UtcNow >= _guide3dUntilUtc)
                    {
                        _webFullSyncNeeded = true;
                        PushStateToWebSkin(true);
                    }
                };
            }
            _guide3dHideTimer.Stop();
            _guide3dHideTimer.Start();
        }

        public void TriggerBackdropSampleAsync()
        {
            TriggerBackdropSampleAsync(false);
        }

        public void TriggerBackdropSampleAsync(bool forceEvenIfPaused)
        {
            string mode = _cfg.WallpaperAdaptMode ?? "Off";
            if (string.Equals(mode, "Off", StringComparison.OrdinalIgnoreCase)) return;
            if (!_lyricsVisible || _fullscreenYielded || _isAutoFaded) return;
            if (!forceEvenIfPaused && !_isPlaying && _backdropHasSample) return;
            if (Interlocked.CompareExchange(ref _backdropSamplingFlag, 1, 0) != 0) return;

            System.Drawing.Rectangle bounds;
            if (_overlayForm != null && !_overlayForm.IsDisposed && _overlayForm.Visible)
                bounds = _overlayForm.Bounds;
            else
                bounds = new System.Drawing.Rectangle(
                    (int)Math.Round(Left * _dpiScale),
                    (int)Math.Round(Top * _dpiScale),
                    (int)Math.Max(120, Math.Round(ActualWidth * _dpiScale)),
                    (int)Math.Max(60, Math.Round(ActualHeight * _dpiScale)));

            string prevTone = _backdropTone;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var sample = WallpaperBackdropSampler.Sample(bounds, prevTone);
                    if (sample.Valid)
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            bool changed = !_backdropHasSample
                                || !string.Equals(_backdropTone, sample.Tone, StringComparison.Ordinal)
                                || !string.Equals(_backdropRgb, sample.DomRgb, StringComparison.Ordinal)
                                || !string.Equals(_backdropShadowRgb, sample.ShadowRgb, StringComparison.Ordinal);
                            _backdropHasSample = true;
                            _backdropTone = sample.Tone;
                            _backdropLuma = sample.Luma;
                            _backdropRgb = sample.DomRgb;
                            _backdropShadowRgb = sample.ShadowRgb;
                            if (changed)
                            {
                                _webFullSyncNeeded = true;
                                PushStateToWebSkin(true);
                            }
                            if (_settingsWin != null && _settingsWin.IsVisible)
                                _settingsWin.RefreshBackdropFromHost();
                        }));
                    }
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _backdropSamplingFlag, 0);
                }
            });
        }

        public void AdjustOffsetPublic(double delta) { AdjustOffset(delta); }
        public void ResetTimerPublic() { ResetTimerToZero(); }
        public void ResetOffsetOnlyPublic()
        {
            _timeOffset = 0.0;
            _currentIndex = -1;
            UpdateLyricRender();
            PushStateToWebSkin(true);
            SaveCurrentSongOffsetToCache();
            ShowToast("已归零本曲时间偏移");
        }
        private async void TriggerMediaControlAsync(string cmd)
        {
            bool ok = false;
            try
            {
                if (_foliaStage != null && _foliaStage.IsConnected && _foliaStage.HasActivePlayback
                    && (DateTime.UtcNow - _lastStageEventUtc).TotalSeconds < 6.0)
                {
                    string stageAct = cmd == "prev" ? "prev" : (cmd == "next" ? "next" : (_isPlaying ? "pause" : "resume"));
                    ok = await _foliaStage.SendControlAsync(stageAct);
                    if (ok) return;
                }
            }
            catch { }
            try
            {
                var sess = _hookedSession ?? (_smtcMgr != null ? _smtcMgr.GetCurrentSession() : null);
                if (sess != null)
                {
                    if (cmd == "prev") ok = await AwaitWinRt(sess.TrySkipPreviousAsync(), 1200);
                    else if (cmd == "next") ok = await AwaitWinRt(sess.TrySkipNextAsync(), 1200);
                    else ok = await AwaitWinRt(sess.TryTogglePlayPauseAsync(), 1200);
                }
            }
            catch { }
            if (!ok)
            {
                try
                {
                    byte vk = cmd == "prev" ? Win32Helper.VK_MEDIA_PREV_TRACK
                        : (cmd == "next" ? Win32Helper.VK_MEDIA_NEXT_TRACK : Win32Helper.VK_MEDIA_PLAY_PAUSE);
                    Win32Helper.SendMediaKey(vk);
                }
                catch { }
            }
        }
        public void SetLockPublic(bool locked) { ApplyLockState(locked, true); }
        public void SetStartupEnabledPublic(bool enable)
        {
            SetStartupEnabled(enable);
            if (_menuStartup != null) _menuStartup.Checked = enable;
            ShowToast(enable ? "已开启开机自启动" : "已关闭开机自启动");
        }

        private readonly Dictionary<string, bool> _hotkeyRegistered = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public static bool TryParseHotkeyString(string combo, out uint mods, out uint vk, out string displayText)
        {
            mods = Win32Helper.MOD_NOREPEAT;
            vk = 0;
            displayText = "";
            if (string.IsNullOrWhiteSpace(combo)) return false;

            string[] parts = combo.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            bool hasCtrl = false, hasAlt = false, hasShift = false, hasWin = false;
            string keyToken = "";
            foreach (string raw in parts)
            {
                string t = raw.Trim();
                string low = t.ToLowerInvariant();
                if (low == "ctrl" || low == "control") hasCtrl = true;
                else if (low == "alt") hasAlt = true;
                else if (low == "shift") hasShift = true;
                else if (low == "win" || low == "windows") hasWin = true;
                else keyToken = t;
            }
            if (string.IsNullOrEmpty(keyToken)) return false;
            if (hasCtrl) mods |= Win32Helper.MOD_CONTROL;
            if (hasAlt) mods |= Win32Helper.MOD_ALT;
            if (hasShift) mods |= Win32Helper.MOD_SHIFT;
            if (hasWin) mods |= Win32Helper.MOD_WIN;
            if ((mods & (Win32Helper.MOD_CONTROL | Win32Helper.MOD_ALT | Win32Helper.MOD_SHIFT | Win32Helper.MOD_WIN)) == 0)
                return false;

            string kl = keyToken.ToLowerInvariant();
            string friendlyKey = keyToken.ToUpperInvariant();
            if (keyToken.Length == 1)
            {
                char ch = char.ToUpperInvariant(keyToken[0]);
                if (ch >= 'A' && ch <= 'Z') { vk = (uint)ch; friendlyKey = ch.ToString(); }
                else if (ch >= '0' && ch <= '9') { vk = (uint)ch; friendlyKey = ch.ToString(); }
            }
            else if (kl.StartsWith("f"))
            {
                int fn;
                if (int.TryParse(kl.Substring(1), out fn) && fn >= 1 && fn <= 12)
                {
                    vk = (uint)(0x6F + fn);
                    friendlyKey = "F" + fn;
                }
            }
            else if (kl == "left" || kl == "←") { vk = 0x25; friendlyKey = "←"; }
            else if (kl == "up" || kl == "↑") { vk = 0x26; friendlyKey = "↑"; }
            else if (kl == "right" || kl == "→") { vk = 0x27; friendlyKey = "→"; }
            else if (kl == "down" || kl == "↓") { vk = 0x28; friendlyKey = "↓"; }
            else if (kl == "enter" || kl == "return") { vk = 0x0D; friendlyKey = "Enter"; }
            else if (kl == "space") { vk = 0x20; friendlyKey = "Space"; }
            else if (kl == "home") { vk = 0x24; friendlyKey = "Home"; }
            else if (kl == "end") { vk = 0x23; friendlyKey = "End"; }
            else if (kl == "pageup" || kl == "prior") { vk = 0x21; friendlyKey = "PgUp"; }
            else if (kl == "pagedown" || kl == "next") { vk = 0x22; friendlyKey = "PgDn"; }

            if (vk == 0) return false;
            var disp = new List<string>();
            if (hasCtrl) disp.Add("Ctrl");
            if (hasAlt) disp.Add("Alt");
            if (hasShift) disp.Add("Shift");
            if (hasWin) disp.Add("Win");
            disp.Add(friendlyKey);
            displayText = string.Join(" + ", disp);
            return true;
        }

        private string GetRawHotkeyConfig(string keyName)
        {
            if (string.Equals(keyName, "ToggleVisible", StringComparison.OrdinalIgnoreCase)) return _cfg.HotkeyToggleVisible;
            if (string.Equals(keyName, "ToggleLock", StringComparison.OrdinalIgnoreCase)) return _cfg.HotkeyToggleLock;
            if (string.Equals(keyName, "OffsetMinus", StringComparison.OrdinalIgnoreCase)) return _cfg.HotkeyOffsetMinus;
            if (string.Equals(keyName, "OffsetPlus", StringComparison.OrdinalIgnoreCase)) return _cfg.HotkeyOffsetPlus;
            if (string.Equals(keyName, "AlignLine", StringComparison.OrdinalIgnoreCase)) return _cfg.HotkeyAlignLine;
            return "";
        }

        public bool IsHotkeyRegistered(string keyName)
        {
            bool ok;
            return _hotkeyRegistered.TryGetValue(keyName ?? "", out ok) && ok;
        }

        public string GetHotkeyDisplayText(string keyName)
        {
            uint m, k;
            string disp;
            string raw = GetRawHotkeyConfig(keyName);
            if (TryParseHotkeyString(raw, out m, out k, out disp)) return disp;
            return string.IsNullOrWhiteSpace(raw) ? "未设置" : raw;
        }

        private void ReloadGlobalHotkeys(bool showBalloonOnConflict)
        {
            if (_hwndSource == null || _hwndSource.Handle == IntPtr.Zero) return;
            IntPtr h = _hwndSource.Handle;
            Win32Helper.UnregisterHotKey(h, Win32Helper.HK_TOGGLE_VISIBLE);
            Win32Helper.UnregisterHotKey(h, Win32Helper.HK_TOGGLE_LOCK);
            Win32Helper.UnregisterHotKey(h, Win32Helper.HK_OFFSET_MINUS);
            Win32Helper.UnregisterHotKey(h, Win32Helper.HK_OFFSET_PLUS);
            Win32Helper.UnregisterHotKey(h, Win32Helper.HK_ALIGN_LINE);

            var items = new Tuple<string, int, string>[]
            {
                Tuple.Create("ToggleVisible", Win32Helper.HK_TOGGLE_VISIBLE, _cfg.HotkeyToggleVisible),
                Tuple.Create("ToggleLock", Win32Helper.HK_TOGGLE_LOCK, _cfg.HotkeyToggleLock),
                Tuple.Create("OffsetMinus", Win32Helper.HK_OFFSET_MINUS, _cfg.HotkeyOffsetMinus),
                Tuple.Create("OffsetPlus", Win32Helper.HK_OFFSET_PLUS, _cfg.HotkeyOffsetPlus),
                Tuple.Create("AlignLine", Win32Helper.HK_ALIGN_LINE, _cfg.HotkeyAlignLine)
            };

            var failedHotkeys = new List<string>();
            foreach (var it in items)
            {
                uint mods, vk;
                string disp;
                bool ok = false;
                if (TryParseHotkeyString(it.Item3, out mods, out vk, out disp))
                    ok = Win32Helper.RegisterHotKey(h, it.Item2, mods, vk);
                else
                    disp = it.Item3 ?? "";
                _hotkeyRegistered[it.Item1] = ok;
                if (!ok && !string.IsNullOrEmpty(disp))
                    failedHotkeys.Add(disp);
            }

            if (showBalloonOnConflict && failedHotkeys.Count > 0 && _trayIcon != null)
            {
                try
                {
                    _trayIcon.ShowBalloonTip(4000, "SnowLyrics 热键冲突",
                        "以下快捷键被其他程序占用：" + string.Join("、", failedHotkeys),
                        WinForms.ToolTipIcon.Warning);
                }
                catch { }
            }
        }

        public bool UpdateGlobalHotkey(string keyName, string comboText)
        {
            uint mods, vk;
            string disp;
            if (!TryParseHotkeyString(comboText, out mods, out vk, out disp))
            {
                ShowToast("请使用带修饰键（如 Ctrl / Alt / Shift）的有效组合键");
                return false;
            }
            if (string.Equals(keyName, "ToggleVisible", StringComparison.OrdinalIgnoreCase)) _cfg.HotkeyToggleVisible = comboText;
            else if (string.Equals(keyName, "ToggleLock", StringComparison.OrdinalIgnoreCase)) _cfg.HotkeyToggleLock = comboText;
            else if (string.Equals(keyName, "OffsetMinus", StringComparison.OrdinalIgnoreCase)) _cfg.HotkeyOffsetMinus = comboText;
            else if (string.Equals(keyName, "OffsetPlus", StringComparison.OrdinalIgnoreCase)) _cfg.HotkeyOffsetPlus = comboText;
            else if (string.Equals(keyName, "AlignLine", StringComparison.OrdinalIgnoreCase)) _cfg.HotkeyAlignLine = comboText;
            else return false;

            SaveConfig();
            ReloadGlobalHotkeys(false);
            bool ok = IsHotkeyRegistered(keyName);
            ShowToast(ok ? ("快捷键已更新：" + disp) : ("热键 " + disp + " 被其他程序占用"));
            return ok;
        }

        public void ResetDefaultHotkeys()
        {
            _cfg.HotkeyToggleVisible = "Ctrl+Alt+L";
            _cfg.HotkeyToggleLock = "Ctrl+Alt+K";
            _cfg.HotkeyOffsetMinus = "Ctrl+Alt+Left";
            _cfg.HotkeyOffsetPlus = "Ctrl+Alt+Right";
            _cfg.HotkeyAlignLine = "Ctrl+Alt+Enter";
            SaveConfig();
            ReloadGlobalHotkeys(false);
            ShowToast("已恢复默认全局快捷键");
        }

        public void RefetchCurrentLyrics()
        {
            if (!string.IsNullOrEmpty(_currentTitle))
            {
                _currentIndex = -1;
                SetCurrentText("正在重新搜索歌词...", false);
                StartFetchLyrics(_currentSongId, _currentTitle, _currentArtist, true);
            }
        }

        public void SearchCustomLyrics(string keyword)
        {
            if (string.IsNullOrWhiteSpace(keyword)) return;
            _currentIndex = -1;
            SetCurrentText("正在搜索：" + keyword.Trim(), false);
            StartFetchLyrics(_currentSongId, keyword.Trim(), "", true);
        }

        public string GetActiveSearchSeed()
        {
            if (string.IsNullOrEmpty(_currentTitle)) return "";
            return string.IsNullOrEmpty(_currentArtist) ? _currentTitle : (_currentTitle + " " + _currentArtist);
        }

        public Task<List<LyricCandidateInfo>> SearchLyricCandidatesAsync(string keyword)
        {
            string kw = (keyword ?? "").Trim();
            string pref = _cfg.PreferredSource ?? "Kugou";
            return Task.Run(() =>
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                if (string.IsNullOrEmpty(kw)) return new List<LyricCandidateInfo>();

                var tKg = Task.Run(() =>
                {
                    var list = new List<LyricCandidateInfo>();
                    try
                    {
                        var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                        string enc = Uri.EscapeDataString(kw);
                        string sJson = HttpGet("http://mobilecdn.kugou.com/api/v3/search/song?format=json&keyword=" + enc + "&page=1&pagesize=5");
                        var root = jss.DeserializeObject(sJson) as Dictionary<string, object>;
                        var data = (root != null && root.ContainsKey("data")) ? root["data"] as Dictionary<string, object> : null;
                        var infoArr = (data != null && data.ContainsKey("info")) ? data["info"] as object[] : null;
                        if (infoArr != null)
                        {
                            foreach (var obj in infoArr)
                            {
                                if (list.Count >= 4) break;
                                var item = obj as Dictionary<string, object>;
                                if (item == null) continue;
                                string sn = item.ContainsKey("songname") ? Convert.ToString(item["songname"]) : "";
                                string singer = item.ContainsKey("singername") ? Convert.ToString(item["singername"]) : "";
                                string hash = item.ContainsKey("hash") ? Convert.ToString(item["hash"]) : "";
                                int dur = item.ContainsKey("duration") ? Convert.ToInt32(item["duration"]) : 0;
                                if (string.IsNullOrEmpty(sn) || string.IsNullOrEmpty(hash)) continue;

                                try
                                {
                                    string lrcKw = string.IsNullOrWhiteSpace(singer) ? sn : (singer + " - " + sn);
                                    string lrcSearch = HttpGet(string.Format("http://lyrics.kugou.com/search?ver=1&man=yes&client=pc&keyword={0}&duration={1}&hash={2}", Uri.EscapeDataString(lrcKw), dur * 1000, hash));
                                    var lrcRoot = jss.DeserializeObject(lrcSearch) as Dictionary<string, object>;
                                    var cands = (lrcRoot != null && lrcRoot.ContainsKey("candidates")) ? lrcRoot["candidates"] as object[] : null;
                                    if (cands == null || cands.Length == 0) continue;
                                    var c0 = cands[0] as Dictionary<string, object>;
                                    if (c0 == null) continue;
                                    string cid = c0.ContainsKey("id") ? Convert.ToString(c0["id"]) : "";
                                    string ckey = c0.ContainsKey("accesskey") ? Convert.ToString(c0["accesskey"]) : "";
                                    if (string.IsNullOrEmpty(cid) || string.IsNullOrEmpty(ckey)) continue;

                                    list.Add(new LyricCandidateInfo
                                    {
                                        Source = "酷狗",
                                        Badge = "逐字 KRC",
                                        Title = sn,
                                        Artist = singer,
                                        DurationSec = dur,
                                        KugouId = cid,
                                        KugouAccessKey = ckey
                                    });
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                    return list;
                });

                var tNe = Task.Run(() =>
                {
                    var list = new List<LyricCandidateInfo>();
                    try
                    {
                        var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                        string enc = Uri.EscapeDataString(kw);
                        string neSearch = HttpRequest("POST", "https://music.163.com/api/cloudsearch/pc?s=" + enc + "&type=1&limit=4", "https://music.163.com/");
                        var root = jss.DeserializeObject(neSearch) as Dictionary<string, object>;
                        var result = (root != null && root.ContainsKey("result")) ? root["result"] as Dictionary<string, object> : null;
                        var songs = (result != null && result.ContainsKey("songs")) ? result["songs"] as object[] : null;
                        if (songs != null)
                        {
                            foreach (var obj in songs)
                            {
                                if (list.Count >= 3) break;
                                var s = obj as Dictionary<string, object>;
                                if (s == null || !s.ContainsKey("id")) continue;
                                string sid = Convert.ToString(s["id"]);
                                string sname = s.ContainsKey("name") ? Convert.ToString(s["name"]) : "";
                                int dur = s.ContainsKey("dt") ? (int)(Convert.ToDouble(s["dt"]) / 1000.0) : 0;
                                string artist = "";
                                if (s.ContainsKey("ar") && s["ar"] is object[])
                                {
                                    var ars = (object[])s["ar"];
                                    if (ars.Length > 0 && ars[0] is Dictionary<string, object>)
                                    {
                                        var a0 = (Dictionary<string, object>)ars[0];
                                        if (a0.ContainsKey("name")) artist = Convert.ToString(a0["name"]);
                                    }
                                }
                                list.Add(new LyricCandidateInfo
                                {
                                    Source = "网易云",
                                    Badge = "双语 LRC",
                                    Title = sname,
                                    Artist = artist,
                                    DurationSec = dur,
                                    NetEaseSongId = sid
                                });
                            }
                        }
                    }
                    catch { }
                    return list;
                });

                var tQq = Task.Run(() =>
                {
                    var list = new List<LyricCandidateInfo>();
                    try
                    {
                        var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                        string enc = Uri.EscapeDataString(kw);
                        string qqSearch = HttpGet("https://c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&p=1&n=5&w=" + enc, "https://y.qq.com/");
                        var qRoot = jss.DeserializeObject(qqSearch) as Dictionary<string, object>;
                        var qData = (qRoot != null && qRoot.ContainsKey("data")) ? qRoot["data"] as Dictionary<string, object> : null;
                        var qSong = (qData != null && qData.ContainsKey("song")) ? qData["song"] as Dictionary<string, object> : null;
                        var qArr = (qSong != null && qSong.ContainsKey("list")) ? qSong["list"] as object[] : null;
                        if (qArr != null)
                        {
                            foreach (var obj in qArr)
                            {
                                if (list.Count >= 3) break;
                                var s = obj as Dictionary<string, object>;
                                if (s == null) continue;
                                string mid = s.ContainsKey("songmid") ? Convert.ToString(s["songmid"]) : "";
                                string sname = s.ContainsKey("songname") ? Convert.ToString(s["songname"]) : "";
                                if (string.IsNullOrEmpty(mid) || string.IsNullOrEmpty(sname)) continue;
                                int dur = s.ContainsKey("interval") ? Convert.ToInt32(s["interval"]) : 0;
                                string qArtist = "";
                                if (s.ContainsKey("singer") && s["singer"] is object[])
                                {
                                    var sgs = (object[])s["singer"];
                                    if (sgs.Length > 0 && sgs[0] is Dictionary<string, object>)
                                    {
                                        var a0 = (Dictionary<string, object>)sgs[0];
                                        if (a0.ContainsKey("name")) qArtist = Convert.ToString(a0["name"]);
                                    }
                                }
                                list.Add(new LyricCandidateInfo
                                {
                                    Source = "QQ 音乐",
                                    Badge = "双语 LRC",
                                    Title = sname,
                                    Artist = qArtist,
                                    DurationSec = dur,
                                    QqSongMid = mid
                                });
                            }
                        }
                    }
                    catch { }
                    return list;
                });

                var tLrclib = Task.Run(() =>
                {
                    var list = new List<LyricCandidateInfo>();
                    try
                    {
                        var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                        string enc = Uri.EscapeDataString(kw);
                        string lrJson = HttpGet("https://lrclib.net/api/search?q=" + enc);
                        var arr = jss.DeserializeObject(lrJson) as object[];
                        if (arr != null)
                        {
                            foreach (var obj in arr)
                            {
                                if (list.Count >= 3) break;
                                var item = obj as Dictionary<string, object>;
                                if (item == null) continue;
                                string synced = item.ContainsKey("syncedLyrics") ? Convert.ToString(item["syncedLyrics"]) : "";
                                if (string.IsNullOrWhiteSpace(synced) || !RxLrcHasTime.IsMatch(synced)) continue;
                                string sname = item.ContainsKey("trackName") ? Convert.ToString(item["trackName"]) : "";
                                string artist = item.ContainsKey("artistName") ? Convert.ToString(item["artistName"]) : "";
                                if (string.IsNullOrWhiteSpace(sname)) continue;
                                int dur = 0;
                                if (item.ContainsKey("duration") && item["duration"] != null)
                                {
                                    try { dur = (int)Math.Round(Convert.ToDouble(item["duration"])); } catch { }
                                }
                                list.Add(new LyricCandidateInfo
                                {
                                    Source = "LRCLIB",
                                    Badge = "同步 LRC",
                                    Title = sname,
                                    Artist = artist,
                                    DurationSec = dur,
                                    LrcLibSynced = synced
                                });
                            }
                        }
                    }
                    catch { }
                    return list;
                });

                Task.WaitAll(new Task[] { tKg, tNe, tQq, tLrclib });
                var kgList = tKg.Result;
                var neList = tNe.Result;
                var qqList = tQq.Result;
                var lrList = tLrclib.Result;

                var merged = new List<LyricCandidateInfo>();
                if (pref == "NetEase") { merged.AddRange(neList); merged.AddRange(qqList); merged.AddRange(kgList); merged.AddRange(lrList); }
                else if (pref == "QQMusic") { merged.AddRange(qqList); merged.AddRange(kgList); merged.AddRange(neList); merged.AddRange(lrList); }
                else if (pref == "LrcLib") { merged.AddRange(lrList); merged.AddRange(kgList); merged.AddRange(qqList); merged.AddRange(neList); }
                else { merged.AddRange(kgList); merged.AddRange(qqList); merged.AddRange(neList); merged.AddRange(lrList); }
                return merged;
            });
        }

        private static CachedLyrics FetchCandidateLyricsSync(LyricCandidateInfo cand)
        {
            if (cand == null) return null;
            if (cand.Prefetched != null && !string.IsNullOrWhiteSpace(cand.Prefetched.Content))
                return cand.Prefetched;

            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            CachedLyrics fetched = null;
            try
            {
                if (!string.IsNullOrEmpty(cand.KugouId) && !string.IsNullOrEmpty(cand.KugouAccessKey))
                {
                    try
                    {
                        string krcJson = HttpGet(string.Format("http://lyrics.kugou.com/download?ver=1&client=pc&id={0}&accesskey={1}&fmt=krc&charset=utf8", cand.KugouId, cand.KugouAccessKey));
                        string b64 = ExtractJsonField(krcJson, "content");
                        if (!string.IsNullOrEmpty(b64))
                        {
                            string decoded = DecodeKrc(Convert.FromBase64String(b64));
                            if (!string.IsNullOrEmpty(decoded) && Regex.IsMatch(decoded, @"\[\d+,\d+\]"))
                                fetched = new CachedLyrics { Source = "酷狗逐字", Format = "krc", Content = decoded, Duration = cand.DurationSec };
                        }
                    }
                    catch { }
                    if (fetched == null)
                    {
                        string lrcJson = HttpGet(string.Format("http://lyrics.kugou.com/download?ver=1&client=pc&id={0}&accesskey={1}&fmt=lrc&charset=utf8", cand.KugouId, cand.KugouAccessKey));
                        string b64 = ExtractJsonField(lrcJson, "content");
                        if (!string.IsNullOrEmpty(b64))
                        {
                            string lrc = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                            if (Regex.IsMatch(lrc, @"\[\d{1,2}:\d{2}"))
                                fetched = new CachedLyrics { Source = "酷狗歌词", Format = "lrc", Content = lrc, Duration = cand.DurationSec };
                        }
                    }
                }
                else if (!string.IsNullOrEmpty(cand.NetEaseSongId))
                {
                    var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                    string neLrc = HttpGet("https://music.163.com/api/song/lyric?id=" + cand.NetEaseSongId + "&lv=1&kv=1&tv=-1&rv=-1", "https://music.163.com/");
                    var lrcRoot = jss.DeserializeObject(neLrc) as Dictionary<string, object>;
                    if (lrcRoot != null)
                    {
                        string lrc = "", tlrc = "", rlrc = "";
                        if (lrcRoot.ContainsKey("lrc") && lrcRoot["lrc"] is Dictionary<string, object>)
                        {
                            var ld = (Dictionary<string, object>)lrcRoot["lrc"];
                            if (ld.ContainsKey("lyric")) lrc = Convert.ToString(ld["lyric"]);
                        }
                        if (lrcRoot.ContainsKey("tlyric") && lrcRoot["tlyric"] is Dictionary<string, object>)
                        {
                            var td = (Dictionary<string, object>)lrcRoot["tlyric"];
                            if (td.ContainsKey("lyric")) tlrc = Convert.ToString(td["lyric"]);
                        }
                        if (lrcRoot.ContainsKey("romalrc") && lrcRoot["romalrc"] is Dictionary<string, object>)
                        {
                            var rd = (Dictionary<string, object>)lrcRoot["romalrc"];
                            if (rd.ContainsKey("lyric")) rlrc = Convert.ToString(rd["lyric"]);
                        }
                        if (!string.IsNullOrWhiteSpace(lrc) && Regex.IsMatch(lrc, @"\[\d{1,2}:\d{2}"))
                            fetched = new CachedLyrics { Source = "网易云歌词", Format = "lrc", Content = lrc, TranslationLrc = tlrc, RomajiLrc = rlrc, Duration = cand.DurationSec };
                    }
                }
                else if (!string.IsNullOrEmpty(cand.QqSongMid))
                {
                    var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                    string qqLrc = HttpGet("https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=" + Uri.EscapeDataString(cand.QqSongMid) + "&format=json&nobase64=1", "https://y.qq.com/");
                    var lrcRoot = jss.DeserializeObject(qqLrc) as Dictionary<string, object>;
                    if (lrcRoot != null)
                    {
                        string lrc = lrcRoot.ContainsKey("lyric") ? DecodeHtmlEntitiesBasic(Convert.ToString(lrcRoot["lyric"])) : "";
                        string tlrc = lrcRoot.ContainsKey("trans") ? DecodeHtmlEntitiesBasic(Convert.ToString(lrcRoot["trans"])) : "";
                        if (!string.IsNullOrWhiteSpace(lrc) && Regex.IsMatch(lrc, @"\[\d{1,2}:\d{2}"))
                            fetched = new CachedLyrics { Source = "QQ 音乐", Format = "lrc", Content = lrc, TranslationLrc = tlrc, Duration = cand.DurationSec };
                    }
                }
                else if (!string.IsNullOrWhiteSpace(cand.LrcLibSynced))
                {
                    if (RxLrcHasTime.IsMatch(cand.LrcLibSynced))
                        fetched = new CachedLyrics { Source = "LRCLIB", Format = "lrc", Content = cand.LrcLibSynced, Duration = cand.DurationSec };
                }
            }
            catch { }

            if (fetched != null && !string.IsNullOrWhiteSpace(fetched.Content))
                cand.Prefetched = fetched;
            return fetched;
        }

        public Task<LyricCandidatePreview> PreviewLyricCandidateAsync(LyricCandidateInfo cand)
        {
            bool fc = _cfg.FilterCredits;
            return Task.Run(() =>
            {
                var res = new LyricCandidatePreview();
                if (cand == null)
                {
                    res.ErrorMessage = "无效候选项";
                    return res;
                }
                CachedLyrics fetched = FetchCandidateLyricsSync(cand);
                if (fetched == null || string.IsNullOrWhiteSpace(fetched.Content))
                {
                    res.ErrorMessage = "该版本暂未提供可用时间轴歌词";
                    return res;
                }
                var parsed = ParseCachedLyricsReadOnly(fetched, fc);
                if (parsed == null || parsed.Count == 0)
                {
                    res.ErrorMessage = "解析后无有效时间轴歌词行";
                    return res;
                }

                bool hasWords = (fetched.Format == "krc") || parsed.Any(x => x.Words != null && x.Words.Count > 0);
                bool hasTrans = parsed.Any(x => !string.IsNullOrWhiteSpace(x.Translation)) || !string.IsNullOrWhiteSpace(fetched.TranslationLrc);
                bool hasRomaji = parsed.Any(x => !string.IsNullOrWhiteSpace(x.Romaji)) || !string.IsNullOrWhiteSpace(fetched.RomajiLrc);
                var tags = new List<string>();
                tags.Add(hasWords ? "逐字 KRC" : "同步 LRC");
                if (hasTrans) tags.Add("含双语翻译");
                if (hasRomaji) tags.Add("含注音");
                tags.Add(parsed.Count + " 行");
                res.SummaryBadge = string.Join(" · ", tags);

                for (int i = 0; i < parsed.Count && res.SampleLines.Count < 4; i++)
                {
                    var line = parsed[i];
                    string txt = (line.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(txt)) continue;
                    int sec = Math.Max(0, (int)Math.Floor(line.Time));
                    string ts = string.Format("{0:D2}:{1:D2}", sec / 60, sec % 60);
                    string tr = (line.Translation ?? "").Trim();
                    string rowText = string.IsNullOrEmpty(tr) ? (ts + "  " + txt) : (ts + "  " + txt + "  /  " + tr);
                    res.SampleLines.Add(rowText);
                }
                res.Ok = res.SampleLines.Count > 0;
                if (!res.Ok) res.ErrorMessage = "未提取到有效歌词文本";
                return res;
            });
        }

        public Task<bool> ApplyLyricCandidateAsync(LyricCandidateInfo cand)
        {
            if (cand == null) return Task.FromResult(false);
            string bindSongId = _currentSongId;
            return Task.Run(() =>
            {
                CachedLyrics fetched = FetchCandidateLyricsSync(cand);

                if (fetched == null || string.IsNullOrWhiteSpace(fetched.Content)) return false;

                var parsed = ParseCachedLyrics(fetched);
                if (parsed == null || parsed.Count == 0) return false;

                fetched.UserOffsetSec = Math.Round(_timeOffset, 3);
                // Permanently bind this chosen lyric version to the currently playing song's local cache!
                if (!string.IsNullOrEmpty(bindSongId))
                    WriteCache(bindSongId, fetched);

                Dispatcher.Invoke(() =>
                {
                    if (!string.IsNullOrEmpty(bindSongId) && !string.Equals(bindSongId, _currentSongId, StringComparison.Ordinal))
                        return;
                    _currentRawLyrics = fetched;
                    _lyrics = parsed;
                    _lyricsVersion++;
                    _currentSourceBadge = cand.Source + " · 手选绑定";
                    _currentIndex = -1;
                    UpdateLyricRender();
                    PushStateToWebSkin(true);
                    ShowToast("已切换并永久绑定该版歌词");
                });
                return true;
            });
        }

        private static string ReadTextSmartEncoding(string filePath)
        {
            byte[] raw = File.ReadAllBytes(filePath);
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
                return Encoding.Unicode.GetString(raw, 2, raw.Length - 2);
            if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(raw);
            }
            catch
            {
                try { return Encoding.GetEncoding(936).GetString(raw); }
                catch { return Encoding.Default.GetString(raw); }
            }
        }

        public string GetSuggestedExportLrcFileName()
        {
            string title = (_currentTitle ?? "").Trim();
            string artist = (_currentArtist ?? "").Trim();
            string raw = string.IsNullOrEmpty(title)
                ? "SnowLyrics"
                : (string.IsNullOrEmpty(artist) ? title : (title + " - " + artist));
            foreach (char ch in IOPath.GetInvalidFileNameChars())
                raw = raw.Replace(ch, '_');
            raw = raw.Trim();
            return (string.IsNullOrEmpty(raw) ? "SnowLyrics" : raw) + ".lrc";
        }

        public bool ExportCurrentLyricsToLrc(string dstPath)
        {
            try
            {
                if (_lyrics == null || _lyrics.Count == 0)
                {
                    ShowToast("当前没有可导出的同步歌词");
                    return false;
                }
                if (string.IsNullOrWhiteSpace(dstPath)) return false;

                var sb = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(_currentTitle))
                    sb.AppendLine("[ti:" + _currentTitle.Trim() + "]");
                if (!string.IsNullOrWhiteSpace(_currentArtist))
                    sb.AppendLine("[ar:" + _currentArtist.Trim() + "]");
                sb.AppendLine("[by:SnowLyrics v8.0]");

                foreach (var line in _lyrics)
                {
                    if (line == null || string.IsNullOrWhiteSpace(line.Text)) continue;
                    double sec = Math.Max(0.0, line.Time);
                    int min = (int)(sec / 60.0);
                    double rem = sec - min * 60.0;
                    string ts = string.Format(CultureInfo.InvariantCulture, "[{0:D2}:{1:00.00}]", min, rem);
                    sb.AppendLine(ts + line.Text.Trim());
                    if (!string.IsNullOrWhiteSpace(line.Translation))
                        sb.AppendLine(ts + line.Translation.Trim());
                }

                File.WriteAllText(dstPath, sb.ToString(), new UTF8Encoding(false));
                ShowToast("已导出歌词：" + IOPath.GetFileName(dstPath));
                return true;
            }
            catch
            {
                ShowToast("导出 LRC 失败，请检查目标路径权限");
                return false;
            }
        }

        public void LoadLocalLrcFile(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return;
                string content = ReadTextSmartEncoding(filePath);
                var rawLrc = new CachedLyrics { Source = "本地 LRC", Format = "lrc", Content = content };
                var parsed = ParseCachedLyrics(rawLrc);
                if (parsed.Count > 0)
                {
                    _currentRawLyrics = rawLrc;
                    _lyrics = parsed;
                    _lyricsVersion++;
                    _currentSourceBadge = "本地 LRC";
                    _currentIndex = -1;
                    UpdateLyricRender();
                    PushStateToWebSkin(true);
                    ShowToast("已导入本地歌词：" + IOPath.GetFileName(filePath));
                }
                else
                {
                    ShowToast("未在文件中检测到有效时间轴歌词");
                }
            }
            catch { ShowToast("读取本地歌词失败"); }
        }

        public void ClearCachePublic()
        {
            try
            {
                if (Directory.Exists(_cacheDir)) Directory.Delete(_cacheDir, true);
                ShowToast("本地歌词缓存已清空");
            }
            catch { }
        }

        public void ResetAllDefaults()
        {
            _cfg = new AppConfig();
            ApplyVisualSettings();
            ApplyLockState(false, false);
            SaveConfig();
            SelectWebSkin(_cfg.WebSkinName);
            PushStateToWebSkin(true);
            ShowToast("已恢复默认配置");
        }

        public void MoveToPreset(string preset)
        {
            double sw = SystemParameters.PrimaryScreenWidth;
            double sh = SystemParameters.PrimaryScreenHeight;
            _cfg.Left = Math.Round((sw - _cfg.Width) / 2.0);
            if (preset == "Top") _cfg.Top = 36;
            else if (preset == "Bottom") _cfg.Top = Math.Max(80, Math.Round(sh - _targetDipHeight - 54));
            else _cfg.Top = 82;
            ApplyVisualSettings();
            PushStateToWebSkin(true);
            SaveConfig();
            ShowToast("已更新歌词位置");
        }

        public string GetNowPlayingDisplay()
        {
            if (string.IsNullOrEmpty(_currentTitle)) return "等待播放音乐...";
            return string.IsNullOrEmpty(_currentArtist) ? _currentTitle : (_currentTitle + " · " + _currentArtist);
        }

        public string GetLyricSourceBadge() { return _currentSourceBadge; }
        public double GetTimeOffset() { return _timeOffset; }
        public int LyricsVersion { get { return _lyricsVersion; } }
        public int CurrentLyricIndex { get { return _currentIndex; } }

        public string GetSyncModeDisplay()
        {
            if (!HasActiveSong()) return "待机";
            if (_useSmtcTime) return "SMTC 实时轴";
            if (_cfg.EnablePlayerUiSync && (DateTime.UtcNow - _lastUiaSyncUtc).TotalSeconds < 4.0) return "酷狗进度直读";
            if (_waitingForAudioOnset) return "等待出声起跑";
            return "出声侦测计时";
        }

        public Tuple<string, bool> GetFoliaChannelStatus()
        {
            try
            {
                if (_foliaStage != null && _foliaStage.IsConnected)
                    return Tuple.Create("Stage API 实时直连", true);

                string connFile = IOPath.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Folia", "stage", "connection.json");
                if (File.Exists(connFile))
                    return Tuple.Create("Stage API 重连中", false);

                if (_currentSourceBadge != null
                    && _currentSourceBadge.IndexOf("Folia", StringComparison.OrdinalIgnoreCase) >= 0)
                    return Tuple.Create("Folia 32109 直连", true);
            }
            catch { }
            return Tuple.Create("SMTC 通用同步", false);
        }

        private static string ResolveFoliaResourcesDir()
        {
            try
            {
                var ps = Process.GetProcessesByName("Folia");
                try
                {
                    foreach (var p in ps)
                    {
                        try
                        {
                            string exe = p.MainModule != null ? p.MainModule.FileName : "";
                            if (!string.IsNullOrEmpty(exe))
                            {
                                string resDir = IOPath.Combine(IOPath.GetDirectoryName(exe), "resources");
                                if (Directory.Exists(resDir)) return resDir;
                            }
                        }
                        catch { }
                    }
                }
                finally
                {
                    foreach (var p in ps) { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return @"D:\Folia\resources";
        }

        public Tuple<string, bool, string> GetFoliaModStatus()
        {
            string resDir = ResolveFoliaResourcesDir();
            string targetDir = IOPath.Combine(resDir, "mods", "snowlyrics-bridge");
            bool ok = Directory.Exists(targetDir)
                && File.Exists(IOPath.Combine(targetDir, "mod.json"))
                && File.Exists(IOPath.Combine(targetDir, "index.cjs"))
                && File.Exists(IOPath.Combine(targetDir, "client.mjs"));
            return Tuple.Create(ok ? "已安装 (v1.0.0)" : "未安装 / 需修复", ok, targetDir);
        }

        public Tuple<bool, string> InstallOrRepairFoliaMod()
        {
            try
            {
                string srcDir = IOPath.Combine(_baseDir, "folia-mod", "snowlyrics-bridge");
                if (!Directory.Exists(srcDir))
                    return Tuple.Create(false, "未找到模组源目录：" + srcDir);

                string targetDir = GetFoliaModStatus().Item3;
                string parentMods = IOPath.GetDirectoryName(targetDir);
                string parentRes = IOPath.GetDirectoryName(parentMods);
                if (!Directory.Exists(parentRes))
                    return Tuple.Create(false, "未检测到 Folia 安装目录：" + parentRes);

                if (!Directory.Exists(targetDir))
                    Directory.CreateDirectory(targetDir);

                string[] files = new[] { "mod.json", "index.cjs", "client.mjs" };
                foreach (string f in files)
                {
                    string src = IOPath.Combine(srcDir, f);
                    if (!File.Exists(src))
                        return Tuple.Create(false, "缺少模组文件：" + src);
                    File.Copy(src, IOPath.Combine(targetDir, f), true);
                }

                ShowToast("Folia 桥接模组已安装/修复，请重启 Folia 生效");
                return Tuple.Create(true, targetDir);
            }
            catch (Exception ex)
            {
                return Tuple.Create(false, ex.Message);
            }
        }

        private static Version ParseVersionSafe(string ver)
        {
            string s = (ver ?? "").Trim().TrimStart('v', 'V');
            if (string.IsNullOrEmpty(s)) return new Version(0, 0, 0, 0);
            if (!s.Contains(".")) s += ".0";
            Version v;
            if (Version.TryParse(s, out v)) return v;
            var parts = s.Split('.');
            int maj = 0, min = 0, bld = 0, rev = 0;
            if (parts.Length > 0) int.TryParse(parts[0], out maj);
            if (parts.Length > 1) int.TryParse(parts[1], out min);
            if (parts.Length > 2) int.TryParse(parts[2], out bld);
            if (parts.Length > 3) int.TryParse(parts[3], out rev);
            return new Version(Math.Max(0, maj), Math.Max(0, min), Math.Max(0, bld), Math.Max(0, rev));
        }

        private static int CompareVersionStrings(string a, string b)
        {
            return ParseVersionSafe(a).CompareTo(ParseVersionSafe(b));
        }

        public Task<AppUpdateInfo> CheckForUpdateAsync()
        {
            return Task.Run(() =>
            {
                var info = new AppUpdateInfo { CurrentVersion = AppVersion };
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    long ts = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                    string url = UpdateManifestUrl + "?t=" + ts;
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Timeout = 10000;
                    req.ReadWriteTimeout = 10000;
                    req.UserAgent = "SnowLyrics/" + AppVersion;

                    string json;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        json = sr.ReadToEnd();

                    var jss = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 };
                    var root = jss.DeserializeObject(json) as Dictionary<string, object>;
                    if (root == null)
                    {
                        info.Error = "更新清单格式无效";
                        return info;
                    }

                    string latest = root.ContainsKey("version") ? Convert.ToString(root["version"]).Trim() : "";
                    if (string.IsNullOrEmpty(latest))
                    {
                        info.Error = "更新清单缺少版本号字段";
                        return info;
                    }

                    info.LatestVersion = latest.TrimStart('v', 'V');
                    info.HasUpdate = CompareVersionStrings(info.LatestVersion, AppVersion) > 0;
                    info.ReleaseDate = root.ContainsKey("date") ? Convert.ToString(root["date"]) : "";
                    info.SizeText = root.ContainsKey("sizeText") ? Convert.ToString(root["sizeText"]) : "";
                    info.Sha256 = root.ContainsKey("sha256") ? Convert.ToString(root["sha256"]).Trim() : "";
                    info.DownloadUrl = root.ContainsKey("downloadUrl") ? Convert.ToString(root["downloadUrl"]).Trim() : "";
                    info.ReleaseUrl = root.ContainsKey("releaseUrl") ? Convert.ToString(root["releaseUrl"]).Trim() : "";

                    if (root.ContainsKey("changelog"))
                    {
                        var clArr = root["changelog"] as object[];
                        if (clArr != null)
                        {
                            var lines = new List<string>();
                            for (int i = 0; i < clArr.Length; i++)
                            {
                                string ln = Convert.ToString(clArr[i] ?? "").Trim();
                                if (!string.IsNullOrEmpty(ln)) lines.Add("· " + ln);
                            }
                            info.Changelog = string.Join("\n", lines);
                        }
                        else
                        {
                            info.Changelog = Convert.ToString(root["changelog"] ?? "").Trim();
                        }
                    }

                    info.Success = true;
                    return info;
                }
                catch (WebException wex)
                {
                    var resp = wex.Response as HttpWebResponse;
                    if (resp != null && resp.StatusCode == HttpStatusCode.NotFound)
                        info.Error = "线上尚未发布更新清单（请先同步最新版至下载站）";
                    else
                        info.Error = "检查更新失败：" + wex.Message;
                    return info;
                }
                catch (Exception ex)
                {
                    info.Error = "检查更新失败：" + ex.Message;
                    return info;
                }
            });
        }

        public Task<Tuple<bool, string>> DownloadAndApplyUpdateAsync(AppUpdateInfo info, Action<int, string> onProgress)
        {
            return Task.Run(() =>
            {
                if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
                    return Tuple.Create(false, "未找到有效更新包下载地址");

                string tmpDir = IOPath.Combine(_baseDir, "update_tmp");
                try
                {
                    if (Directory.Exists(tmpDir))
                        Directory.Delete(tmpDir, true);
                    Directory.CreateDirectory(tmpDir);

                    string zipPath = IOPath.Combine(tmpDir, "SnowLyrics-update.zip");
                    string extractDir = IOPath.Combine(tmpDir, "extracted");
                    Directory.CreateDirectory(extractDir);

                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    if (onProgress != null) onProgress(0, "正在连接下载站...");

                    var req = (HttpWebRequest)WebRequest.Create(info.DownloadUrl);
                    req.Method = "GET";
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 30000;
                    req.UserAgent = "SnowLyrics/" + AppVersion;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var rs = resp.GetResponseStream())
                    using (var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        long total = resp.ContentLength;
                        byte[] buf = new byte[65536];
                        long readSum = 0;
                        int lastPct = -1;
                        int n;
                        while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                        {
                            fs.Write(buf, 0, n);
                            readSum += n;
                            if (total > 0 && onProgress != null)
                            {
                                int pct = (int)Math.Min(92, (readSum * 92L) / total);
                                if (pct != lastPct)
                                {
                                    lastPct = pct;
                                    onProgress(pct, string.Format("正在下载更新包 ({0:0.0} / {1:0.0} MB)...", readSum / 1048576.0, total / 1048576.0));
                                }
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(info.Sha256))
                    {
                        if (onProgress != null) onProgress(94, "正在校验 SHA256...");
                        string actualHex;
                        using (var sha = SHA256.Create())
                        using (var fs = File.OpenRead(zipPath))
                        {
                            byte[] hash = sha.ComputeHash(fs);
                            var sb = new StringBuilder(64);
                            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                            actualHex = sb.ToString();
                        }
                        if (!string.Equals(actualHex, info.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Delete(zipPath); } catch { }
                            return Tuple.Create(false, "SHA256 校验失败，已中止更新");
                        }
                    }

                    if (onProgress != null) onProgress(97, "正在解压更新包...");
                    ZipFile.ExtractToDirectory(zipPath, extractDir);

                    string newExe = IOPath.Combine(extractDir, "SnowLyrics.exe");
                    if (!File.Exists(newExe))
                        return Tuple.Create(false, "安装包异常：未在解压目录中找到 SnowLyrics.exe");

                    string psPath = IOPath.Combine(tmpDir, "apply-update.ps1");
                    int pid = Process.GetCurrentProcess().Id;
                    string psScript =
                        "param([int]$ParentPid, [string]$SrcDir, [string]$DstDir, [string]$TmpDir)\r\n" +
                        "$ErrorActionPreference = 'Stop'\r\n" +
                        "$wait = 0\r\n" +
                        "while ($wait -lt 60) {\r\n" +
                        "    $p = Get-Process -Id $ParentPid -ErrorAction SilentlyContinue\r\n" +
                        "    if (-not $p) { break }\r\n" +
                        "    Start-Sleep -Milliseconds 250\r\n" +
                        "    $wait++\r\n" +
                        "}\r\n" +
                        "if (Get-Process -Id $ParentPid -ErrorAction SilentlyContinue) {\r\n" +
                        "    Stop-Process -Id $ParentPid -Force -ErrorAction SilentlyContinue\r\n" +
                        "    Start-Sleep -Milliseconds 400\r\n" +
                        "}\r\n" +
                        "$skipTop = @('config.json','cache','webview_data','webview2_data','update_tmp','screenshots','dist','logs')\r\n" +
                        "$items = Get-ChildItem -Path $SrcDir -Recurse -File\r\n" +
                        "foreach ($f in $items) {\r\n" +
                        "    $rel = $f.FullName.Substring($SrcDir.Length).TrimStart('\\','/')\r\n" +
                        "    $top = ($rel -split '[\\\\/]')[0]\r\n" +
                        "    if ($skipTop -contains $top.ToLowerInvariant()) { continue }\r\n" +
                        "    $target = Join-Path $DstDir $rel\r\n" +
                        "    $parent = Split-Path -Parent $target\r\n" +
                        "    if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }\r\n" +
                        "    Copy-Item -Path $f.FullName -Destination $target -Force\r\n" +
                        "}\r\n" +
                        "$exe = Join-Path $DstDir 'SnowLyrics.exe'\r\n" +
                        "if (Test-Path $exe) {\r\n" +
                        "    Start-Process -FilePath $exe -WorkingDirectory $DstDir\r\n" +
                        "}\r\n" +
                        "Start-Sleep -Milliseconds 300\r\n" +
                        "Remove-Item -Path $TmpDir -Recurse -Force -ErrorAction SilentlyContinue\r\n";

                    File.WriteAllText(psPath, psScript, new UTF8Encoding(false));

                    if (onProgress != null) onProgress(100, "准备重启应用新版...");
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = string.Format(
                            "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{0}\" -ParentPid {1} -SrcDir \"{2}\" -DstDir \"{3}\" -TmpDir \"{4}\"",
                            psPath, pid, extractDir, _baseDir.TrimEnd('\\'), tmpDir),
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    Process.Start(psi);

                    Dispatcher.BeginInvoke(new Action(() => ExitApplication()));
                    return Tuple.Create(true, "正在自动重启并应用更新...");
                }
                catch (Exception ex)
                {
                    return Tuple.Create(false, "应用更新失败：" + ex.Message);
                }
            });
        }

        public List<Tuple<double, string>> GetLyricLinesSnapshot()
        {
            var res = new List<Tuple<double, string>>(_lyrics.Count);
            for (int i = 0; i < _lyrics.Count; i++)
                res.Add(Tuple.Create(_lyrics[i].Time, _lyrics[i].Text ?? ""));
            return res;
        }

        // One-tap calibration: press the hotkey the moment you hear a line start.
        public void AlignToNearestLine()
        {
            if (_lyrics == null || _lyrics.Count == 0) { ShowToast("还没有歌词可对齐"); return; }
            double nowSec = GetPlaybackSeconds() + _timeOffset;
            int best = -1;
            double bestDist = 3.0;
            for (int i = 0; i < _lyrics.Count; i++)
            {
                double d = Math.Abs(_lyrics[i].Time - nowSec);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            if (best < 0) { ShowToast("刚才附近没有歌词句，等下一句再按一次"); return; }
            SyncToLyricLine(best);
        }

        private static string NormalizeSongOffsetKey(string songId, string title, string artist)
        {
            if (!string.IsNullOrWhiteSpace(title))
                return (title.Trim() + "|" + (artist ?? "").Trim()).ToLowerInvariant();
            return (songId ?? "").Trim().ToLowerInvariant();
        }

        private void LoadSongOffsets()
        {
            _songOffsets.Clear();
            try
            {
                if (string.IsNullOrEmpty(_songOffsetsPath) || !File.Exists(_songOffsetsPath)) return;
                string json = ReadTextSmartEncoding(_songOffsetsPath);
                if (string.IsNullOrWhiteSpace(json)) return;
                var raw = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                if (raw == null) return;
                foreach (var kv in raw)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
                    double v;
                    if (double.TryParse(Convert.ToString(kv.Value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                    {
                        if (Math.Abs(v) >= 0.01 && Math.Abs(v) <= 60.0)
                            _songOffsets[kv.Key.Trim()] = Math.Round(v, 3);
                    }
                }
            }
            catch { }
        }

        private void SaveSongOffsets()
        {
            if (string.IsNullOrEmpty(_songOffsetsPath)) return;
            try
            {
                string json = new JavaScriptSerializer().Serialize(_songOffsets);
                string tmp = _songOffsetsPath + ".tmp";
                lock (_ioSyncLock)
                {
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    File.Copy(tmp, _songOffsetsPath, true);
                    File.Delete(tmp);
                }
            }
            catch { }
        }

        private double GetRememberedSongOffset(string songId, string title, string artist)
        {
            double val;
            string key = NormalizeSongOffsetKey(songId, title, artist);
            if (!string.IsNullOrEmpty(key) && _songOffsets.TryGetValue(key, out val))
                return Math.Max(-30.0, Math.Min(30.0, val));
            if (!string.IsNullOrEmpty(songId) && _songOffsets.TryGetValue(songId.Trim().ToLowerInvariant(), out val))
                return Math.Max(-30.0, Math.Min(30.0, val));
            try
            {
                if (!string.IsNullOrEmpty(songId))
                {
                    var cached = TryReadCache(songId);
                    if (cached != null && Math.Abs(cached.UserOffsetSec) >= 0.01)
                    {
                        double clamped = Math.Max(-30.0, Math.Min(30.0, Math.Round(cached.UserOffsetSec, 3)));
                        if (!string.IsNullOrEmpty(key))
                        {
                            _songOffsets[key] = clamped;
                            SaveSongOffsets();
                        }
                        return clamped;
                    }
                }
            }
            catch { }
            return 0.0;
        }

        private void SaveCurrentSongOffsetToCache()
        {
            if (string.IsNullOrEmpty(_currentSongId) && string.IsNullOrEmpty(_currentTitle)) return;
            try
            {
                string key = NormalizeSongOffsetKey(_currentSongId, _currentTitle, _currentArtist);
                if (!string.IsNullOrEmpty(key))
                {
                    if (Math.Abs(_timeOffset) < 0.01)
                    {
                        _songOffsets.Remove(key);
                        if (!string.IsNullOrEmpty(_currentSongId))
                            _songOffsets.Remove(_currentSongId.Trim().ToLowerInvariant());
                    }
                    else
                    {
                        _songOffsets[key] = Math.Round(_timeOffset, 3);
                    }
                    SaveSongOffsets();
                }
                if (!string.IsNullOrEmpty(_currentSongId))
                {
                    var cached = TryReadCache(_currentSongId) ?? _currentRawLyrics;
                    if (cached != null && !string.IsNullOrWhiteSpace(cached.Content))
                    {
                        cached.UserOffsetSec = Math.Round(_timeOffset, 3);
                        WriteCache(_currentSongId, cached);
                    }
                }
            }
            catch { }
        }

        public void SyncToLyricLine(int index)
        {
            if (index < 0 || index >= _lyrics.Count) return;
            _waitingForAudioOnset = false;
            if (_isPlaying && !_stopwatch.IsRunning) _stopwatch.Start();
            double rawElapsed = GetPlaybackSeconds();
            _timeOffset = _lyrics[index].Time - rawElapsed;
            _currentIndex = -1;
            UpdateLyricRender();
            PushStateToWebSkin(true);
            SaveCurrentSongOffsetToCache();
            ShowToast("已精准对齐到该句（偏移 " + _timeOffset.ToString("+0.00;-0.00;0.00") + "s，已记入当前歌曲）");
        }
        public string GetCurrentTimeDisplay()
        {
            double nowSec = Math.Max(0.0, GetPlaybackSeconds() + _timeOffset);
            var ts = TimeSpan.FromSeconds(nowSec);
            return string.Format("{0:D2}:{1:D2}", (int)ts.TotalMinutes, ts.Seconds);
        }

        public string GetCacheSummary()
        {
            try
            {
                if (!Directory.Exists(_cacheDir)) return "当前暂无本地缓存（0 首歌曲）";
                var files = Directory.GetFiles(_cacheDir, "*.json");
                long bytes = files.Sum(f => new FileInfo(f).Length);
                return string.Format("已缓存 {0} 首歌曲 · 占用 {1:0.0} KB（位置：{2}）", files.Length, bytes / 1024.0, _cacheDir);
            }
            catch { return "缓存状态不可用"; }
        }

        public Tuple<int, double> GetCacheStats()
        {
            try
            {
                if (!Directory.Exists(_cacheDir)) return Tuple.Create(0, 0.0);
                var files = Directory.GetFiles(_cacheDir, "*.json");
                long bytes = files.Sum(f => new FileInfo(f).Length);
                return Tuple.Create(files.Length, bytes / 1024.0);
            }
            catch { return Tuple.Create(0, 0.0); }
        }

        public bool HasActiveSong() { return !string.IsNullOrEmpty(_currentTitle); }

        private void SetOverlayShown(bool show)
        {
            if (_overlayForm != null && !_overlayForm.IsDisposed)
            {
                _overlayForm.Visible = show;
                if (show)
                {
                    Win32Helper.ForceShow(_overlayForm.Handle, _cfg.Topmost);
                    _appliedOverlayTopmost = _cfg.Topmost;
                    _effectiveClickThrough = null;
                    UpdateDynamicHitPassthrough();
                }
            }
            else
            {
                Visibility = show ? Visibility.Visible : Visibility.Hidden;
                if (show)
                {
                    var h = new WindowInteropHelper(this).Handle;
                    if (h != IntPtr.Zero) Win32Helper.ForceShow(h, _cfg.Topmost);
                }
            }
        }

        public void ToggleVisibility()
        {
            if (_lyricsVisible)
            {
                _lyricsVisible = false;
                _userHidden = true;
                _fullscreenYielded = false;
                SetOverlayShown(false);
            }
            else
            {
                _lyricsVisible = true;
                _userHidden = false;
                _fullscreenYielded = false;
                SetOverlayShown(true);
            }
        }

        public bool IsStartupEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    return key != null && key.GetValue("SnowLyrics") != null;
                }
            }
            catch { return false; }
        }

        private void SetStartupEnabled(bool enable)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        string exePath = Process.GetCurrentProcess().MainModule.FileName;
                        key.SetValue("SnowLyrics", "\"" + exePath + "\"");
                    }
                    else
                    {
                        key.DeleteValue("SnowLyrics", false);
                    }
                }
            }
            catch { }
        }

        private static System.Drawing.Icon CreateTrayIcon()
        {
            try
            {
                string icoPath = IOPath.Combine(AppDomain.CurrentDomain.BaseDirectory, "SnowLyrics.ico");
                if (File.Exists(icoPath))
                    return new System.Drawing.Icon(icoPath, new System.Drawing.Size(16, 16));
                var extracted = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
                if (extracted != null) return extracted;
            }
            catch { }
            return System.Drawing.SystemIcons.Application;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            ApplyVisualSettings();
            ApplyLockState(_cfg.Locked, false);
            var h = new WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero)
            {
                _hwndSource = HwndSource.FromHwnd(h);
                if (_hwndSource != null)
                {
                    if (_cfg.UseWebSkin && _hwndSource.CompositionTarget != null)
                    {
                        _hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
                        Win32Helper.EnableFullGlass(h);
                    }
                    _hwndSource.AddHook(WndProc);
                }
                Win32Helper.ForceShow(h, _cfg.Topmost);

                // Register global hotkeys and report conflicts cleanly via tray balloon
                ReloadGlobalHotkeys(true);
            }
            _renderTimer.Start();
            _smtcTimer.Start();
            if (_foliaStage == null)
            {
                _foliaStage = new FoliaStageClient(OnFoliaStageSnapshot);
                _foliaStage.Start();
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if ((uint)msg == Win32Helper.WM_SHOW_SETTINGS)
            {
                OpenSettingsWindow();
                handled = true;
            }
            else if ((uint)msg == Win32Helper.WM_TOGGLE_VISIBLE)
            {
                ToggleVisibility();
                handled = true;
            }
            else if ((uint)msg == Win32Helper.WM_SHOW_LYRICS)
            {
                if (!_lyricsVisible) ToggleVisibility();
                handled = true;
            }
            else if ((uint)msg == Win32Helper.WM_HIDE_LYRICS)
            {
                if (_lyricsVisible) ToggleVisibility();
                handled = true;
            }
            else if ((uint)msg == Win32Helper.WM_QUIT_APP)
            {
                ExitApplication();
                handled = true;
            }
            else if (msg == Win32Helper.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == Win32Helper.HK_TOGGLE_VISIBLE) { ToggleVisibility(); handled = true; }
                else if (id == Win32Helper.HK_TOGGLE_LOCK) { ApplyLockState(!_cfg.Locked, true); handled = true; }
                else if (id == Win32Helper.HK_OFFSET_MINUS) { AdjustOffset(-0.5); handled = true; }
                else if (id == Win32Helper.HK_OFFSET_PLUS) { AdjustOffset(0.5); handled = true; }
                else if (id == Win32Helper.HK_ALIGN_LINE) { AlignToNearestLine(); handled = true; }
            }
            return IntPtr.Zero;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero) Win32Helper.ForceShow(h, _cfg.Topmost);
            if (_hostVisibleMs < 0) _hostVisibleMs = _coldStartSw.ElapsedMilliseconds;
            InitWebSkinAsync();
            _dbgPath = IOPath.Combine(_baseDir, "smtc-debug.log");
            _dbgSmtc = File.Exists(IOPath.Combine(_baseDir, "debug-smtc.flag"));
            if (_dbgSmtc) { try { File.WriteAllText(_dbgPath, ""); } catch { } }
            _uiaProbe = new KugouUiaProbe(IOPath.Combine(_baseDir, "sync-probe.json"), OnUiaProgressRead);
            _uiaProbe.Enabled = _cfg.EnablePlayerUiSync;
            _uiaProbe.WriteDebugJson = File.Exists(IOPath.Combine(_baseDir, "debug-uia.flag"));
            _uiaProbe.Start();
            if (_wallpaperTimer != null) _wallpaperTimer.Start();
            if (!string.Equals(_cfg.WallpaperAdaptMode ?? "Off", "Off", StringComparison.OrdinalIgnoreCase))
                TriggerBackdropSampleAsync();

            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            try
            {
                _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
                var wakeThread = new Thread(() =>
                {
                    while (!_wakeStop)
                    {
                        try
                        {
                            var ev = _wakeEvent;
                            if (ev == null) break;
                            if (ev.WaitOne(500) && !_wakeStop)
                            {
                                Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    OpenSettingsWindow();
                                    ShowToast("SnowLyrics 已在运行中");
                                }));
                            }
                        }
                        catch { break; }
                    }
                }) { IsBackground = true, Name = "SnowLyricsWakeListener" };
                wakeThread.Start();
            }
            catch { }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    UpdateDpiScale();
                    SyncOverlayGeometry();
                    if (!string.Equals(_cfg.WallpaperAdaptMode ?? "Off", "Off", StringComparison.OrdinalIgnoreCase))
                        TriggerBackdropSampleAsync();
                }));
            }
            catch { }
        }

        private void OnUiaProgressRead(double posSec, double durSec, string player)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_cfg.EnablePlayerUiSync || _useSmtcTime || !HasActiveSong()) return;
                _lastUiaSyncUtc = DateTime.UtcNow;

                double currentNoOffset = GetPlaybackSeconds();

                // 1. Clean 1-second boundary tick: snap if base clock drifted >= 0.85s (preserve user _timeOffset)
                if (_lastUiaRawPos >= 0 && Math.Abs(posSec - (_lastUiaRawPos + 1.0)) < 0.05)
                {
                    if (Math.Abs(currentNoOffset - posSec) >= 0.85)
                    {
                        _waitingForAudioOnset = false;
                        _basePosSec = posSec;
                        if (_isPlaying) _stopwatch.Restart();
                        else _stopwatch.Reset();
                        _currentIndex = -1;
                        UpdateLyricRender();
                        PushStateToWebSkin(true);
                    }
                }
                // 2. Immediate seek / mid-song snap if off by >= 1.8s (preserve user _timeOffset)
                else if (Math.Abs(currentNoOffset - posSec) >= 1.8)
                {
                    _waitingForAudioOnset = false;
                    _basePosSec = posSec + 0.35;
                    if (_isPlaying) _stopwatch.Restart();
                    else _stopwatch.Reset();
                    _currentIndex = -1;
                    UpdateLyricRender();
                    PushStateToWebSkin(true);
                }

                _lastUiaRawPos = posSec;
            }));
        }

        private void OnClosed(object sender, EventArgs e)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _wakeStop = true;
            if (_wakeEvent != null)
            {
                try { _wakeEvent.Set(); _wakeEvent.Dispose(); } catch { }
                _wakeEvent = null;
            }
            if (_saveDebounceTimer != null && _saveDebounceTimer.IsEnabled)
            {
                _saveDebounceTimer.Stop();
                SaveConfig();
            }
            _renderTimer.Stop();
            _smtcTimer.Stop();
            if (_foliaStage != null)
            {
                try { _foliaStage.Dispose(); } catch { }
                _foliaStage = null;
            }
            if (_wallpaperTimer != null) _wallpaperTimer.Stop();
            if (_guide3dHideTimer != null) _guide3dHideTimer.Stop();
            if (_skinReloadTimer != null) _skinReloadTimer.Stop();
            UnhookCurrentSmtcSession();
            AudioPeakHelper.Shutdown();
            if (_uiaProbe != null) _uiaProbe.Dispose();
            if (_fetchCts != null) { try { _fetchCts.Cancel(); _fetchCts.Dispose(); } catch { } }
            if (_skinWatcher != null)
            {
                try { _skinWatcher.EnableRaisingEvents = false; _skinWatcher.Dispose(); } catch { }
            }
            ReleaseWebCompositionResources();
            if (_overlayForm != null)
            {
                try { _overlayForm.Close(); _overlayForm.Dispose(); } catch { }
            }

            var h = new WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero)
            {
                Win32Helper.UnregisterHotKey(h, Win32Helper.HK_TOGGLE_VISIBLE);
                Win32Helper.UnregisterHotKey(h, Win32Helper.HK_TOGGLE_LOCK);
                Win32Helper.UnregisterHotKey(h, Win32Helper.HK_OFFSET_MINUS);
            Win32Helper.UnregisterHotKey(h, Win32Helper.HK_ALIGN_LINE);
                Win32Helper.UnregisterHotKey(h, Win32Helper.HK_OFFSET_PLUS);
            }
            if (_hwndSource != null) _hwndSource.RemoveHook(WndProc);

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                try { if (_trayIcon.ContextMenuStrip != null) _trayIcon.ContextMenuStrip.Dispose(); } catch { }
                try { if (_trayIcon.Icon != null) _trayIcon.Icon.Dispose(); } catch { }
                _trayIcon.Dispose();
            }
        }

        private void ApplyVisualSettings()
        {
            _webFullSyncNeeded = true;
            if (_uiaProbe != null) _uiaProbe.Enabled = _cfg.EnablePlayerUiSync;
            if (double.IsNaN(_cfg.Left) || _cfg.Left <= -30000)
                _cfg.Left = Math.Round((SystemParameters.PrimaryScreenWidth - _cfg.Width) / 2.0);

            if (_overlayForm != null && !_overlayForm.IsDisposed)
            {
                SyncOverlayGeometry();
            }
            else
            {
                // Multi-monitor & DPI bounds guard: never let lyrics start off-screen
                double vLeft = SystemParameters.VirtualScreenLeft;
                double vTop = SystemParameters.VirtualScreenTop;
                double vRight = vLeft + SystemParameters.VirtualScreenWidth;
                double vBottom = vTop + SystemParameters.VirtualScreenHeight;
                if (_cfg.Left < vLeft - _cfg.Width + 80 || _cfg.Left > vRight - 80)
                    _cfg.Left = Math.Round((SystemParameters.PrimaryScreenWidth - _cfg.Width) / 2.0);
                if (_cfg.Top < vTop - 40 || _cfg.Top > vBottom - 60)
                    _cfg.Top = 82;

                Left = _cfg.Left;
                Top = _cfg.Top;
                Width = _cfg.Width;
                Topmost = _cfg.Topmost;
                Opacity = 1.0;
                if (!_isAutoFaded && _rootBorder != null) _rootBorder.Opacity = _cfg.Opacity;
            }

            if (_webReady) return;

            var fam = new MediaFontFamily(_cfg.FontFamily);
            _metaText.FontFamily = fam;
            _prevLyric.FontFamily = fam;
            _unsungLyric.FontFamily = fam;
            _sungLyric.FontFamily = fam;
            _transLyric.FontFamily = fam;
            _nextLyric.FontFamily = fam;

            double fs = _cfg.FontSize;
            _unsungLyric.FontSize = fs;
            _sungLyric.FontSize = fs;
            _unsungLyric.LineHeight = Math.Round(fs * 1.40);
            _sungLyric.LineHeight = Math.Round(fs * 1.40);

            _prevLyric.FontSize = Math.Max(12, Math.Round(fs * 0.48));
            _transLyric.FontSize = Math.Max(13, Math.Round(fs * 0.52));
            _nextLyric.FontSize = Math.Max(13, Math.Round(fs * 0.54));
            _metaText.FontSize = Math.Max(11, Math.Round(fs * 0.40));

            ThemePalette t;
            if (!_themes.TryGetValue(_cfg.Theme ?? "SnowWhite", out t))
                t = _themes["SnowWhite"];

            double glowScale = _cfg.GlowScale >= 0 ? _cfg.GlowScale : 1.0;

            _sungLyric.Foreground = BrushFromHex(t.SungColor);
            _unsungLyric.Foreground = BrushFromHex(t.UnsungColor);
            _sungGlow.Color = ColorFromHex(t.GlowColor);
            _sungGlow.BlurRadius = t.GlowBlur * Math.Max(0.1, glowScale);
            _sungGlow.Opacity = glowScale <= 0.01 ? 0.0 : Math.Min(1.0, t.GlowOpacity * glowScale);
            _prevLyric.Foreground = BrushFromHex(t.PrevColor);
            _nextLyric.Foreground = BrushFromHex(t.NextColor);
            _transLyric.Foreground = BrushFromHex(t.TransColor);
            _metaText.Foreground = BrushFromHex(t.MetaColor);

            var dotBrush = BrushFromHex(t.DotColor);
            var dotGlow = ColorFromHex(t.GlowColor);
            foreach (var d in _interludeDots)
            {
                d.Fill = dotBrush;
                var eff = d.Effect as DropShadowEffect;
                if (eff != null) eff.Color = dotGlow;
            }

            _metaText.Visibility = _cfg.ShowMeta ? Visibility.Visible : Visibility.Collapsed;
            _prevLyric.Visibility = _cfg.ShowPrevLine ? Visibility.Visible : Visibility.Collapsed;
            _nextLyric.Visibility = _cfg.ShowNextLine ? Visibility.Visible : Visibility.Collapsed;
            UpdateTranslationVisibility();
        }

        private void UpdateTranslationVisibility()
        {
            bool hasTrans = !string.IsNullOrWhiteSpace(_transLyric.Text);
            _transLyric.Visibility = (_cfg.ShowTranslation && hasTrans) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PushHoverState(bool hovering)
        {
            if (_webHovering == hovering) return;
            _webHovering = hovering;
            if (!_webReady || _webCore == null) return;
            try
            {
                _webCore.PostWebMessageAsJson(hovering ? "{\"hover\":true}" : "{\"hover\":false}");
            }
            catch { }
        }

        private void SetEffectiveClickThrough(bool passThrough)
        {
            if (passThrough) PushHoverState(false);
            IntPtr targetHwnd = (_overlayForm != null && !_overlayForm.IsDisposed)
                ? _overlayForm.Handle
                : new WindowInteropHelper(this).Handle;
            if (_overlayForm != null && !_overlayForm.IsDisposed)
                _overlayForm.PassThrough = passThrough;

            if (targetHwnd != IntPtr.Zero && _effectiveClickThrough.HasValue && _effectiveClickThrough.Value == passThrough)
            {
                DateTime now = DateTime.UtcNow;
                if ((now - _lastExStyleCheckUtc).TotalMilliseconds < 500.0) return;
                _lastExStyleCheckUtc = now;
                int curEx = Win32Helper.GetWindowLong(targetHwnd, Win32Helper.GWL_EXSTYLE);
                bool hasExTrans = (curEx & Win32Helper.WS_EX_TRANSPARENT) != 0;
                bool hasLayered = (curEx & Win32Helper.WS_EX_LAYERED) != 0;
                if (hasExTrans == passThrough && hasLayered) return;
            }

            _effectiveClickThrough = passThrough;
            _lastExStyleCheckUtc = DateTime.UtcNow;
            if (passThrough && _overlayForm != null && !_overlayForm.IsDisposed)
                _overlayForm.SendSyntheticMouseLeave();
            if (targetHwnd != IntPtr.Zero)
                Win32Helper.SetClickThrough(targetHwnd, passThrough);
        }

        private void UpdateDynamicHitPassthrough()
        {
            if (!_lyricsVisible || _fullscreenYielded) return;
            if (_cfg.Locked || _isAutoFaded)
            {
                SetEffectiveClickThrough(true);
                PushHoverState(false);
                return;
            }
            if (!_webReady || !_hasStageBounds || _overlayForm == null || _overlayForm.IsDisposed)
            {
                SetEffectiveClickThrough(false);
                PushHoverState(false);
                return;
            }
            // Never flip click-through on while left mouse button is held down during drag/click
            if (_effectiveClickThrough == false && (Win32Helper.GetAsyncKeyState(0x01) & 0x8000) != 0)
                return;

            Win32Helper.POINT pt;
            if (!Win32Helper.GetCursorPos(out pt)) return;
            UpdateDpiScale();
            double relX = (pt.X - _overlayForm.Left) / _dpiScale;
            double relY = (pt.Y - _overlayForm.Top) / _dpiScale;
            double bottomPad = (_effectiveClickThrough == false) ? 38.0 : 12.0;
            bool insideStage = relX >= (_stageLeft - 12) && relX <= (_stageRight + 12)
                            && relY >= (_stageTop - 8) && relY <= (_stageBottom + bottomPad);
            SetEffectiveClickThrough(!insideStage);
            PushHoverState(insideStage);
        }

        private void ApplyLockState(bool locked, bool notify)
        {
            _cfg.Locked = locked;
            _effectiveClickThrough = null;
            if (locked) PushHoverState(false);
            SetEffectiveClickThrough(locked);

            if (locked)
            {
                _rootBorder.Background = _ambientMist;
                _rootBorder.BorderBrush = MediaBrushes.Transparent;
                _hoverBar.Opacity = 0;
                _hoverBar.IsHitTestVisible = false;
            }
            else if (!_isHovering)
            {
                _rootBorder.Background = _ambientMist;
            }
            if (_menuLock != null) _menuLock.Checked = locked;
            if (_settingsWin != null && _settingsWin.IsVisible) _settingsWin.SyncFromHost();
            PushStateToWebSkin(true);
            SaveConfig();
            if (notify) ShowToast(locked ? "已锁定 · 按 Ctrl+Alt+K 解锁" : "已解锁 · 可拖动与滚轮调字号");
        }

        private void SetCurrentText(string text, bool animate)
        {
            string val = text ?? "";
            if (_curLineText == val && _webReady) return;
            _curLineText = val;
            if (_webReady) return;

            if (_sungLyric.Text == val) return;
            _unsungLyric.Text = val;
            _sungLyric.Text = val;

            if (animate)
            {
                var slide = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(280))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                _currentSlide.BeginAnimation(TranslateTransform.YProperty, slide);

                var fade = new DoubleAnimation(0.28, 1.0, TimeSpan.FromMilliseconds(280));
                _currentContainer.BeginAnimation(OpacityProperty, fade);
            }
        }

        private void SetSweepProgress(double progress)
        {
            if (!_cfg.KaraokeSweep)
            {
                _stopMid.Offset = 1.0;
                _stopEnd.Offset = 1.0;
                return;
            }

            double p = Math.Max(0.0, Math.Min(1.0, progress));
            const double feather = 0.065;
            _stopStart.Offset = 0.0;
            if (p <= 0.001)
            {
                _stopMid.Offset = 0.0;
                _stopEnd.Offset = 0.0;
            }
            else if (p >= 0.999)
            {
                _stopMid.Offset = 1.0;
                _stopEnd.Offset = 1.0;
            }
            else
            {
                _stopMid.Offset = Math.Max(0.0, p - feather * 0.5);
                _stopEnd.Offset = Math.Min(1.0, p + feather * 0.5);
            }
        }

        private void SmtcTrace(double smtc, double live, double est, bool alive, bool jump, bool seek, bool anchor, bool playing)
        {
            if (!_dbgSmtc) return;
            try
            {
                System.IO.File.AppendAllText(_dbgPath, string.Format("{0:HH:mm:ss.fff} smtc={1,8:0.000} live={2,8:0.000} est={3,8:0.000} base={4,8:0.000} off={5,5:0.00} alive={6} jump={7} seek={8} anchor={9} idx={10} play={11}\n",
                    DateTime.Now, smtc, live, est, _basePosSec, _timeOffset, alive ? 1 : 0, jump ? 1 : 0, seek ? 1 : 0, anchor ? 1 : 0, _currentIndex, playing ? 1 : 0));
            }
            catch { }
        }

        private void AdjustOffset(double delta)
        {
            _timeOffset = Math.Round(_timeOffset + delta, 2);
            _currentIndex = -1;
            UpdateLyricRender();
            PushStateToWebSkin(true);
            SaveCurrentSongOffsetToCache();
            ShowToast(string.Format("时间偏移 {0:+0.0;-0.0;0.0}s", _timeOffset));
        }

        private void ResetTimerToZero()
        {
            _waitingForAudioOnset = false;
            _timeOffset = 0.0;
            _basePosSec = 0.0;
            _stopwatch.Restart();
            _currentIndex = -1;
            UpdateLyricRender();
            PushStateToWebSkin(true);
            SaveCurrentSongOffsetToCache();
            ShowToast("已从 0:00 重新计时");
        }

        private void RestoreFromAutoFade()
        {
            if (!_isAutoFaded) return;
            _isAutoFaded = false;
            if (_webReady)
            {
                PushStateToWebSkin(true);
            }
            else
            {
                var anim = new DoubleAnimation(_cfg.Opacity, TimeSpan.FromMilliseconds(320));
                _rootBorder.BeginAnimation(OpacityProperty, anim);
            }
        }

        private void UpdateLyricRender()
        {
            // Adaptive frame rate & WebView2 memory target: 60fps during active playback, low-power 120ms when idle/paused/faded
            bool activeRender = _isPlaying && _lyricsVisible && !_fullscreenYielded && !_isAutoFaded;
            int targetMs = activeRender ? 16 : 120;
            if (_renderTimer != null && (int)_renderTimer.Interval.TotalMilliseconds != targetMs)
                _renderTimer.Interval = TimeSpan.FromMilliseconds(targetMs);
            if (_uiaProbe != null)
                _uiaProbe.IdleOrSmtcActive = (_useSmtcTime || !HasActiveSong() || !_isPlaying);

            if (_webReady && _webCore != null)
            {
                bool wantLow = !activeRender;
                if (wantLow != _lowMemMode)
                {
                    _lowMemMode = wantLow;
                    try
                    {
                        _webCore.MemoryUsageTargetLevel = wantLow
                            ? CoreWebView2MemoryUsageTargetLevel.Low
                            : CoreWebView2MemoryUsageTargetLevel.Normal;
                    }
                    catch { }
                }
            }

            // Fullscreen Game / Video Auto-Yield (throttled every 400ms)
            if ((DateTime.UtcNow - _lastFullscreenCheckUtc).TotalMilliseconds >= 400)
            {
                _lastFullscreenCheckUtc = DateTime.UtcNow;
                if (!_userHidden)
                {
                    IntPtr lyricsHwnd = (_overlayForm != null && !_overlayForm.IsDisposed)
                        ? _overlayForm.Handle
                        : new WindowInteropHelper(this).Handle;
                    bool full = _cfg.AutoHideFullscreen && Win32Helper.IsForegroundAppFullscreen(_ownPid, lyricsHwnd);
                    if (full && _lyricsVisible && !_fullscreenYielded)
                    {
                        _fullscreenYielded = true;
                        SetOverlayShown(false);
                    }
                    else if (!full && _fullscreenYielded)
                    {
                        _fullscreenYielded = false;
                        SetOverlayShown(true);
                    }
                }
            }

            UpdateDynamicHitPassthrough();

            // WASAPI audio-onset trigger: start stopwatch on exact frame real audio outputs
            if (_waitingForAudioOnset && _isPlaying)
            {
                float pk = AudioPeakHelper.GetMasterPeak();
                double waited = (DateTime.UtcNow - _audioOnsetWaitStart).TotalSeconds;
                if (pk > 0.0015f || pk < 0f || waited >= 2.2)
                {
                    _waitingForAudioOnset = false;
                    _stopwatch.Restart();
                }
            }

            // Anti-Win+D recovery: keep lyrics visible if user pressed Win+D
            if (_cfg.PreventWinDHide && _lyricsVisible && !_fullscreenYielded)
            {
                IntPtr targetH = (_overlayForm != null && !_overlayForm.IsDisposed)
                    ? _overlayForm.Handle
                    : new WindowInteropHelper(this).Handle;
                if (targetH != IntPtr.Zero && !Win32Helper.IsWindowVisible(targetH))
                {
                    Win32Helper.ForceShow(targetH, _cfg.Topmost);
                    if (_overlayForm != null && !_overlayForm.IsDisposed && targetH == _overlayForm.Handle)
                        _appliedOverlayTopmost = _cfg.Topmost;
                    _effectiveClickThrough = null;
                    UpdateDynamicHitPassthrough();
                }
            }

            // Handle toast auto-hide
            if (_toastHideAt != DateTime.MinValue && DateTime.UtcNow >= _toastHideAt)
            {
                _toastHideAt = DateTime.MinValue;
                var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(320));
                _toastBorder.BeginAnimation(OpacityProperty, fadeOut);
            }

            // Handle auto-fade & idle memory trim on pause
            if (_isPlaying)
            {
                _idleTrimDone = false;
            }
            else if (!_idleTrimDone && _pausedSince != DateTime.MinValue && (DateTime.UtcNow - _pausedSince).TotalSeconds >= 60.0)
            {
                _idleTrimDone = true;
                try { GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false); } catch { }
            }

            if (_cfg.AutoHideOnPause && !_isPlaying && !_isHovering && _pausedSince != DateTime.MinValue)
            {
                if (!_isAutoFaded && (DateTime.UtcNow - _pausedSince).TotalSeconds >= 5.0)
                {
                    _isAutoFaded = true;
                    if (_webReady)
                    {
                        PushStateToWebSkin(true);
                    }
                    else
                    {
                        var fade = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(700));
                        _rootBorder.BeginAnimation(OpacityProperty, fade);
                    }
                }
            }
            else if (_isAutoFaded && (_isPlaying || _isHovering))
            {
                RestoreFromAutoFade();
            }

            double nowSec = Math.Max(0.0, GetPlaybackSeconds() + _timeOffset);
            if (!_webReady && _timeReadout != null)
            {
                var ts = TimeSpan.FromSeconds(nowSec);
                _timeReadout.Text = string.Format("{0:D2}:{1:D2}", (int)ts.TotalMinutes, ts.Seconds);
            }

            if (_lyrics.Count == 0)
            {
                _currentRomaji = "";
                _curInInterlude = false;
                _curInterludeRemain = 0.0;
                _curPreSong = false;
                if (!_webReady)
                {
                    _interludePanel.Visibility = Visibility.Collapsed;
                    SetSweepProgress(1.0);
                }
                PushStateToWebSkin(false);
                return;
            }

            int idx = -1;
            for (int i = 0; i < _lyrics.Count; i++)
            {
                if (_lyrics[i].Time <= nowSec) idx = i;
                else break;
            }

            // Determine interlude breathing & 3-2-1 countdown state
            bool inInterlude = false;
            double remainToNext = 0.0;
            if (idx < 0)
            {
                remainToNext = _lyrics[0].Time - nowSec;
                if (_lyrics[0].Time >= 3.2 && remainToNext > 0.12)
                    inInterlude = true;
            }
            else if (idx >= 0 && idx + 1 < _lyrics.Count)
            {
                var cur = _lyrics[idx];
                double curEnd = cur.Duration > 0 ? (cur.Time + cur.Duration) : (cur.Time + Math.Max(2.2, cur.Text.Length * 0.42));
                double gap = _lyrics[idx + 1].Time - curEnd;
                remainToNext = _lyrics[idx + 1].Time - nowSec;
                if (gap >= 4.0 && nowSec > curEnd + 1.0 && remainToNext > 0.12)
                    inInterlude = true;
            }

            _curInInterlude = inInterlude;
            _curInterludeRemain = inInterlude ? Math.Max(0.0, remainToNext) : 0.0;
            _curPreSong = (idx < 0);
            if (!_webReady)
            {
                if (inInterlude)
                {
                    _interludePanel.Visibility = Visibility.Visible;
                    double phase = nowSec * 2.6;
                    for (int i = 0; i < 3; i++)
                    {
                        double wave = 0.5 + 0.5 * Math.Sin(phase - i * 0.85);
                        _interludeDots[i].Opacity = 0.22 + 0.78 * wave;
                    }
                }
                else
                {
                    _interludePanel.Visibility = Visibility.Collapsed;
                }
            }

            if (idx < 0)
            {
                _curPrevText = "";
                SetCurrentText(_lyrics[0].Text, false);
                _curTransText = _lyrics[0].Translation ?? "";
                _currentRomaji = _lyrics[0].Romaji ?? "";
                _curNextText = _lyrics.Count > 1 ? _lyrics[1].Text : "";
                if (!_webReady)
                {
                    _prevLyric.Text = _curPrevText;
                    _transLyric.Text = _curTransText;
                    UpdateTranslationVisibility();
                    _nextLyric.Text = _curNextText;
                    SetSweepProgress(0.0);
                }
                PushStateToWebSkin(false);
                return;
            }

            var line = _lyrics[idx];
            if (idx != _currentIndex)
            {
                _currentIndex = idx;
                _curPrevText = idx > 0 ? _lyrics[idx - 1].Text : "";
                SetCurrentText(line.Text, true);
                _curTransText = line.Translation ?? "";
                _currentRomaji = line.Romaji ?? "";
                _curNextText = (idx + 1 < _lyrics.Count) ? _lyrics[idx + 1].Text : "";
                if (!_webReady)
                {
                    _prevLyric.Text = _curPrevText;
                    _transLyric.Text = _curTransText;
                    UpdateTranslationVisibility();
                    _nextLyric.Text = _curNextText;
                }
            }

            // Compute exact word-level KRC progress or smooth LRC progress
            if (!_webReady)
            {
                double progress = ComputeLineProgress(line, idx, nowSec);
                SetSweepProgress(progress);
            }
            PushStateToWebSkin(false);
        }

        private double ComputeLineProgress(LyricLine line, int idx, double nowSec)
        {
            double elapsed = nowSec - line.Time;
            if (elapsed <= 0) return 0.0;

            if (line.Words != null && line.Words.Count > 0 && line.TotalWeight > 0)
            {
                foreach (var w in line.Words)
                {
                    if (elapsed < w.OffsetSec)
                        return w.WeightStart / line.TotalWeight;
                    if (elapsed <= w.OffsetSec + w.DurationSec)
                    {
                        double frac = w.DurationSec > 0.01 ? ((elapsed - w.OffsetSec) / w.DurationSec) : 1.0;
                        double weightPos = w.WeightStart + (w.WeightEnd - w.WeightStart) * Math.Max(0.0, Math.Min(1.0, frac));
                        return weightPos / line.TotalWeight;
                    }
                }
                return 1.0;
            }

            // LRC smooth fallback
            double nextT = (idx + 1 < _lyrics.Count) ? _lyrics[idx + 1].Time : (line.Time + 5.0);
            double rawDur = Math.Max(0.6, nextT - line.Time);
            double effectiveDur = line.Duration > 0
                ? line.Duration
                : Math.Min(rawDur, Math.Max(2.2, line.Text.Length * 0.42));
            return elapsed / effectiveDur;
        }

        private static async Task<T> AwaitWinRt<T>(Windows.Foundation.IAsyncOperation<T> op, int timeoutMs = 2500)
        {
            if (op == null) return default(T);
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (info, status) =>
            {
                try
                {
                    if (status == Windows.Foundation.AsyncStatus.Completed)
                        tcs.TrySetResult(info.GetResults());
                    else
                        tcs.TrySetResult(default(T));
                }
                catch { tcs.TrySetResult(default(T)); }
            };
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            if (done != tcs.Task)
            {
                try { op.Cancel(); } catch { }
                return default(T);
            }
            return await tcs.Task;
        }

        private static async Task<uint> AwaitWinRtWithProgress(Windows.Foundation.IAsyncOperation<uint> op, int timeoutMs = 2000)
        {
            if (op == null) return 0;
            var tcs = new TaskCompletionSource<uint>();
            op.Completed = (info, status) =>
            {
                try
                {
                    if (status == Windows.Foundation.AsyncStatus.Completed)
                        tcs.TrySetResult(info.GetResults());
                    else
                        tcs.TrySetResult(0);
                }
                catch { tcs.TrySetResult(0); }
            };
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            if (done != tcs.Task)
            {
                try { op.Cancel(); } catch { }
                return 0;
            }
            return await tcs.Task;
        }

        private static void RgbToHsv(double r, double g, double b, out double h, out double s, out double v)
        {
            r /= 255.0; g /= 255.0; b /= 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double d = max - min;
            v = max;
            s = max > 1e-5 ? d / max : 0.0;
            if (d < 1e-5) { h = 0.0; return; }
            if (Math.Abs(max - r) < 1e-5) h = 60.0 * (((g - b) / d) % 6.0);
            else if (Math.Abs(max - g) < 1e-5) h = 60.0 * ((b - r) / d + 2.0);
            else h = 60.0 * ((r - g) / d + 4.0);
            if (h < 0) h += 360.0;
        }

        private static void HsvToRgb(double h, double s, double v, out int r, out int g, out int b)
        {
            h = ((h % 360.0) + 360.0) % 360.0;
            double c = v * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = v - c;
            double rr = 0, gg = 0, bb = 0;
            if (h < 60) { rr = c; gg = x; }
            else if (h < 120) { rr = x; gg = c; }
            else if (h < 180) { gg = c; bb = x; }
            else if (h < 240) { gg = x; bb = c; }
            else if (h < 300) { rr = x; bb = c; }
            else { rr = c; bb = x; }
            r = Math.Max(0, Math.Min(255, (int)Math.Round((rr + m) * 255.0)));
            g = Math.Max(0, Math.Min(255, (int)Math.Round((gg + m) * 255.0)));
            b = Math.Max(0, Math.Min(255, (int)Math.Round((bb + m) * 255.0)));
        }

        private static Tuple<string, string, string, string> ComputeAlbumPaletteFromBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                using (var ms = new MemoryStream(bytes))
                using (var src = System.Drawing.Image.FromStream(ms))
                using (var bmp = new Bitmap(24, 24, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.Bilinear;
                        g.DrawImage(src, 0, 0, 24, 24);
                    }
                    double[] wSum = new double[12];
                    double[] hSin = new double[12];
                    double[] hCos = new double[12];
                    double[] sSum = new double[12];
                    for (int y = 0; y < 24; y++)
                    {
                        for (int x = 0; x < 24; x++)
                        {
                            var px = bmp.GetPixel(x, y);
                            double h, s, v;
                            RgbToHsv(px.R, px.G, px.B, out h, out s, out v);
                            if (v < 0.22 || s < 0.14) continue;
                            int bin = Math.Max(0, Math.Min(11, (int)(h / 30.0)));
                            double w = s * v;
                            double rad = h * Math.PI / 180.0;
                            wSum[bin] += w;
                            hSin[bin] += Math.Sin(rad) * w;
                            hCos[bin] += Math.Cos(rad) * w;
                            sSum[bin] += s * w;
                        }
                    }
                    int best1 = -1;
                    for (int i = 0; i < 12; i++)
                    {
                        if (best1 < 0 || wSum[i] > wSum[best1]) best1 = i;
                    }
                    if (best1 < 0 || wSum[best1] <= 0.01)
                    {
                        return Tuple.Create("#DDF2FF", "#9AD8FF", "rgba(122, 200, 255, 0.78)", "170, 224, 255");
                    }
                    double h1 = Math.Atan2(hSin[best1], hCos[best1]) * 180.0 / Math.PI;
                    if (h1 < 0) h1 += 360.0;
                    double s1 = sSum[best1] / wSum[best1];

                    int best2 = -1;
                    for (int i = 0; i < 12; i++)
                    {
                        if (wSum[i] <= 0.01) continue;
                        double hTmp = Math.Atan2(hSin[i], hCos[i]) * 180.0 / Math.PI;
                        if (hTmp < 0) hTmp += 360.0;
                        double diff = Math.Abs(hTmp - h1);
                        if (diff > 180.0) diff = 360.0 - diff;
                        if (diff >= 36.0 && (best2 < 0 || wSum[i] > wSum[best2]))
                            best2 = i;
                    }
                    double h2 = (h1 + 38.0) % 360.0;
                    double s2 = s1;
                    if (best2 >= 0)
                    {
                        h2 = Math.Atan2(hSin[best2], hCos[best2]) * 180.0 / Math.PI;
                        if (h2 < 0) h2 += 360.0;
                        s2 = sSum[best2] / wSum[best2];
                    }

                    int r1, g1, b1, r2, g2, b2, rg, gg, bg;
                    HsvToRgb(h1, Math.Max(0.45, Math.Min(0.82, s1)), 0.98, out r1, out g1, out b1);
                    HsvToRgb(h2, Math.Max(0.45, Math.Min(0.82, s2)), 0.98, out r2, out g2, out b2);
                    HsvToRgb(h1, Math.Max(0.55, Math.Min(0.90, s1)), 0.95, out rg, out gg, out bg);

                    string onHex = string.Format("#{0:X2}{1:X2}{2:X2}", r1, g1, b1);
                    string endHex = string.Format("#{0:X2}{1:X2}{2:X2}", r2, g2, b2);
                    string glowHex = string.Format("rgba({0}, {1}, {2}, 0.78)", rg, gg, bg);
                    string prgb = string.Format("{0}, {1}, {2}", rg, gg, bg);
                    return Tuple.Create(onHex, endHex, glowHex, prgb);
                }
            }
            catch { return null; }
        }

        private static string MakeCoverThumbnailDataUri(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            try
            {
                using (var ms = new MemoryStream(bytes))
                using (var src = System.Drawing.Image.FromStream(ms))
                using (var dst = new Bitmap(96, 96, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                using (var outMs = new MemoryStream())
                {
                    int sw = src.Width;
                    int sh = src.Height;
                    int side = Math.Min(sw, sh);
                    if (side <= 0) return "";
                    int sx = (sw - side) / 2;
                    int sy = (sh - side) / 2;
                    using (var g = Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(src, new System.Drawing.Rectangle(0, 0, 96, 96), sx, sy, side, side, GraphicsUnit.Pixel);
                    }
                    dst.Save(outMs, System.Drawing.Imaging.ImageFormat.Jpeg);
                    return "data:image/jpeg;base64," + Convert.ToBase64String(outMs.ToArray());
                }
            }
            catch { return ""; }
        }

        private void ApplyAlbumPalette(string songId, Tuple<string, string, string, string> palette, string coverDataUri)
        {
            if (palette == null && string.IsNullOrEmpty(coverDataUri)) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!string.Equals(songId, _currentSongId, StringComparison.Ordinal)) return;
                if (!string.IsNullOrEmpty(coverDataUri))
                    _currentCoverDataUri = coverDataUri;
                if (palette != null)
                {
                    _albumOnHex = palette.Item1;
                    _albumEndHex = palette.Item2;
                    _albumGlowHex = palette.Item3;
                    _albumParticleRgb = palette.Item4;
                    _albumHasColors = true;
                }
                _albumSongId = songId;
                _webFullSyncNeeded = true;
                PushStateToWebSkin(true);
                if (_settingsWin != null && _settingsWin.IsVisible)
                    _settingsWin.SyncFromHost();
            }));
        }

        private async void ExtractAlbumPaletteFromStageAsync(string coverUrl, string songId)
        {
            if (_foliaStage == null || string.IsNullOrWhiteSpace(coverUrl) || string.IsNullOrEmpty(songId)) return;
            try
            {
                byte[] bytes = await _foliaStage.FetchCoverBytesAsync(coverUrl);
                if (bytes == null || bytes.Length == 0) return;
                var result = await Task.Run(() => Tuple.Create(ComputeAlbumPaletteFromBytes(bytes), MakeCoverThumbnailDataUri(bytes)));
                ApplyAlbumPalette(songId, result.Item1, result.Item2);
            }
            catch { }
        }

        private async void ExtractAlbumPaletteAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumbRef, string songId)
        {
            if (thumbRef == null || string.IsNullOrEmpty(songId)) return;
            try
            {
                using (var stream = await AwaitWinRt(thumbRef.OpenReadAsync(), 1800))
                {
                    if (stream == null || stream.Size == 0 || stream.Size > 4 * 1024 * 1024) return;
                    uint len = (uint)stream.Size;
                    byte[] bytes = new byte[len];
                    using (var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0)))
                    {
                        uint loaded = await AwaitWinRtWithProgress(reader.LoadAsync(len), 1800);
                        if (loaded == 0) return;
                        if (loaded < len) Array.Resize(ref bytes, (int)loaded);
                        reader.ReadBytes(bytes);
                    }

                    var result = await Task.Run(() => Tuple.Create(ComputeAlbumPaletteFromBytes(bytes), MakeCoverThumbnailDataUri(bytes)));
                    ApplyAlbumPalette(songId, result.Item1, result.Item2);
                }
            }
            catch { }
        }

        private void OnSmtcMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
        {
            Dispatcher.BeginInvoke(new Action(async () => await PollSmtcAsync()));
        }

        private void OnSmtcPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
        {
            Dispatcher.BeginInvoke(new Action(async () => await PollSmtcAsync()));
        }

        private void OnSmtcTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
        {
            Dispatcher.BeginInvoke(new Action(async () => await PollSmtcAsync()));
        }

        private void UnhookCurrentSmtcSession()
        {
            if (_hookedSession == null) return;
            try
            {
                _hookedSession.MediaPropertiesChanged -= OnSmtcMediaPropertiesChanged;
                _hookedSession.PlaybackInfoChanged -= OnSmtcPlaybackInfoChanged;
                _hookedSession.TimelinePropertiesChanged -= OnSmtcTimelinePropertiesChanged;
            }
            catch { }
            _hookedSession = null;
        }

        private void BeginTrackTransition(string songId, string title, string artist, double basePosSec, bool useAuthoritativeClock, bool isPlaying, double durationSec)
        {
            _currentSongId = songId;
            _currentTitle = title;
            _currentArtist = artist;
            _lyrics = new List<LyricLine>();
            _currentRawLyrics = null;
            _lyricsVersion++;
            _currentIndex = -1;
            _timeOffset = GetRememberedSongOffset(songId, title, artist);
            _lastUiaRawPos = -1.0;
            _pendingSeekPos = -1;
            _useSmtcTime = useAuthoritativeClock;
            _basePosSec = useAuthoritativeClock ? Math.Max(0.0, basePosSec) : 0.0;

            if (_useSmtcTime)
            {
                _waitingForAudioOnset = false;
                if (isPlaying) _stopwatch.Restart();
                else _stopwatch.Reset();
            }
            else
            {
                float peak = AudioPeakHelper.GetMasterPeak();
                if (peak < 0f || peak > 0.0015f)
                {
                    _waitingForAudioOnset = false;
                    if (isPlaying) _stopwatch.Restart();
                    else _stopwatch.Reset();
                }
                else
                {
                    _waitingForAudioOnset = true;
                    _audioOnsetWaitStart = DateTime.UtcNow;
                    _stopwatch.Reset();
                }
            }

            string meta = string.IsNullOrEmpty(artist) ? title : (title + " - " + artist);
            _curMetaText = meta;
            _curPrevText = "";
            _curTransText = "";
            _currentRomaji = "";
            _curNextText = "正在加载歌词...";
            _currentSourceBadge = "正在同步";
            _menuSong.Text = "正在播放: " + meta;
            if (!_webReady)
            {
                _metaText.Text = _curMetaText;
                _prevLyric.Text = _curPrevText;
                _transLyric.Text = _curTransText;
                UpdateTranslationVisibility();
                _nextLyric.Text = _curNextText;
                SetSweepProgress(1.0);
            }
            SetCurrentText(title, true);
            _albumHasColors = false;
            _albumSongId = "";
            _stageCoverSongId = "";
            _currentCoverDataUri = "";
            _albumOnHex = "";
            _albumEndHex = "";
            _albumGlowHex = "";
            _albumParticleRgb = "";
            PushStateToWebSkin(true);

            StartFetchLyrics(songId, title, artist, false, durationSec);
        }

        private void OnFoliaStageSnapshot(FoliaStageSnapshot snap)
        {
            if (snap == null || _isClosingApp) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_isClosingApp || snap == null) return;
                if (snap.PlayerState == "IDLE" || string.IsNullOrEmpty(snap.Title)) return;

                _lastStageEventUtc = DateTime.UtcNow;
                bool isPlaying = snap.PlayerState == "PLAYING";
                long nowMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                double ageSec = (snap.SampledAtMs > 0 && isPlaying)
                    ? Math.Max(0.0, Math.Min(3.0, (nowMs - snap.SampledAtMs) / 1000.0))
                    : 0.0;
                double exactPos = Math.Max(0.0, snap.PositionMs / 1000.0 + ageSec);

                string title = snap.Title.Trim();
                string artist = (snap.Artist ?? "").Trim();
                string songId = title + "|||" + artist;

                bool wasPlaying = _isPlaying;
                if (isPlaying)
                {
                    _isPlaying = true;
                    _pausedSince = DateTime.MinValue;
                }
                else
                {
                    if (_isPlaying || _pausedSince == DateTime.MinValue)
                        _pausedSince = DateTime.UtcNow;
                    _isPlaying = false;
                }
                _playbackRate = 1.0;

                if (songId != _currentSongId)
                {
                    _lastSmtcPos = exactPos;
                    _lastSmtcUpdatedTime = DateTimeOffset.UtcNow;
                    BeginTrackTransition(songId, title, artist, exactPos, true, isPlaying, snap.DurationMs / 1000.0);
                    if (!string.IsNullOrEmpty(snap.CoverUrl))
                    {
                        _stageCoverSongId = songId;
                        ExtractAlbumPaletteFromStageAsync(snap.CoverUrl, songId);
                    }
                }
                else
                {
                    if (!_albumHasColors && _stageCoverSongId != songId && !string.IsNullOrEmpty(snap.CoverUrl))
                    {
                        _stageCoverSongId = songId;
                        ExtractAlbumPaletteFromStageAsync(snap.CoverUrl, songId);
                    }
                    double localEst = GetPlaybackSeconds();
                    if (Math.Abs(exactPos - localEst) > 0.06 || wasPlaying != isPlaying || !_useSmtcTime)
                    {
                        _useSmtcTime = true;
                        _basePosSec = exactPos;
                        _lastSmtcPos = exactPos;
                        if (isPlaying) _stopwatch.Restart();
                        else _stopwatch.Reset();
                    }
                }
            }));
        }

        private async Task PollSmtcAsync()
        {
            if (_isPollingSmtc) return;
            _isPollingSmtc = true;
            try
            {
                if (_smtcMgr == null)
                    _smtcMgr = await AwaitWinRt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                if (_smtcMgr == null) return;

                bool stageAuthoritative = _foliaStage != null && _foliaStage.IsConnected && _foliaStage.HasActivePlayback
                    && (DateTime.UtcNow - _lastStageEventUtc).TotalSeconds < 6.0;

                var session = _smtcMgr.GetCurrentSession();
                if (session == null)
                {
                    if (stageAuthoritative) return;
                    UnhookCurrentSmtcSession();
                    if (_uiaProbe != null) _uiaProbe.PreferredProcName = "";
                    if (_isPlaying) { _isPlaying = false; _pausedSince = DateTime.UtcNow; _stopwatch.Stop(); }
                    return;
                }

                string rawAppId = "";
                try { rawAppId = session.SourceAppUserModelId ?? ""; } catch { }
                string appId = rawAppId.ToLowerInvariant();
                var pbPre = session.GetPlaybackInfo();
                bool isPlayingPre = pbPre != null && pbPre.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                if (stageAuthoritative && (appId.Contains("folia") || _foliaStage.IsPlaying || !isPlayingPre))
                {
                    return;
                }

                // Hook instant SMTC events so song switches are detected with ~0ms lag
                if (!ReferenceEquals(session, _hookedSession))
                {
                    UnhookCurrentSmtcSession();
                    _hookedSession = session;
                    try
                    {
                        session.MediaPropertiesChanged += OnSmtcMediaPropertiesChanged;
                        session.PlaybackInfoChanged += OnSmtcPlaybackInfoChanged;
                        session.TimelinePropertiesChanged += OnSmtcTimelinePropertiesChanged;
                    }
                    catch { }
                }

                if (_uiaProbe != null)
                {
                    if (rawAppId.IndexOf("kugou", StringComparison.OrdinalIgnoreCase) >= 0)
                        _uiaProbe.PreferredProcName = "KuGou";
                    else if (rawAppId.IndexOf("cloudmusic", StringComparison.OrdinalIgnoreCase) >= 0
                          || rawAppId.IndexOf("netease", StringComparison.OrdinalIgnoreCase) >= 0)
                        _uiaProbe.PreferredProcName = "CloudMusic";
                    else if (rawAppId.IndexOf("qqmusic", StringComparison.OrdinalIgnoreCase) >= 0)
                        _uiaProbe.PreferredProcName = "QQMusic";
                    else
                        _uiaProbe.PreferredProcName = "";
                }

                var props = await AwaitWinRt(session.TryGetMediaPropertiesAsync());
                if (props == null) return;

                string title = (props.Title ?? "").Trim();
                string artist = (props.Artist ?? "").Trim();
                if (string.IsNullOrEmpty(title)) return;
                string songId = title + "|||" + artist;

                var pb = pbPre ?? session.GetPlaybackInfo();
                bool isPlaying = pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                double playbackRate = (pb != null && pb.PlaybackRate.HasValue && pb.PlaybackRate.Value > 0.1 && pb.PlaybackRate.Value <= 4.0)
                    ? pb.PlaybackRate.Value : 1.0;

                bool wasPlaying = _isPlaying;
                if (isPlaying)
                {
                    _isPlaying = true;
                    _pausedSince = DateTime.MinValue;
                    if (!wasPlaying && songId == _currentSongId && !_waitingForAudioOnset) _stopwatch.Restart();
                }
                else
                {
                    if (_isPlaying || _pausedSince == DateTime.MinValue)
                        _pausedSince = DateTime.UtcNow;
                    if (wasPlaying && songId == _currentSongId)
                    {
                        _basePosSec = GetPlaybackSeconds();
                        _stopwatch.Reset();
                    }
                    _isPlaying = false;
                }
                _playbackRate = playbackRate;

                var tl = session.GetTimelineProperties();
                double smtcPos = tl != null ? tl.Position.TotalSeconds : 0.0;
                double smtcEnd = tl != null ? tl.EndTime.TotalSeconds : 0.0;
                DateTimeOffset tlUpdated = tl != null ? tl.LastUpdatedTime : DateTimeOffset.MinValue;
                bool isMediaSessionPlayer = appId.Contains("folia") || appId.Contains("chrome") || appId.Contains("msedge") || appId.Contains("electron") || appId.Contains("spotify");

                // SMTC reports the position captured at tl.LastUpdatedTime.
                // Chromium/Electron/Folia apps (MediaSession API) only push Position on track start,
                // seek, pause, or resume, so Position + (Now - LastUpdatedTime) is the exact live clock!
                if (Math.Abs(smtcPos - _lastSmtcPos) > 0.02) _lastSmtcChangeUtc = DateTime.UtcNow;
                bool smtcAlive = (DateTime.UtcNow - _lastSmtcChangeUtc).TotalSeconds < 3.0;

                double livePos = smtcPos;
                bool validMediaSessionTimeline = false;
                if (tl != null && tlUpdated.Year >= 2020)
                {
                    try
                    {
                        double age = (DateTimeOffset.Now - tlUpdated).TotalSeconds;
                        double scaledAge = Math.Max(0.0, age) * playbackRate;
                        if (isMediaSessionPlayer && smtcEnd > 5 && age >= -0.2 && (smtcPos + scaledAge) <= smtcEnd + 2.5)
                        {
                            validMediaSessionTimeline = true;
                            smtcAlive = true;
                            livePos = isPlaying ? Math.Max(0.0, smtcPos + scaledAge) : smtcPos;
                        }
                        else if (isPlaying && smtcAlive && age > 0 && age < 3)
                        {
                            livePos = smtcPos + scaledAge;
                        }
                    }
                    catch { }
                }
                if (_dbgSmtc) SmtcTrace(smtcPos, livePos, -1, smtcAlive, false, false, false, isPlaying);

                if (songId != _currentSongId)
                {
                    bool useClock = validMediaSessionTimeline || (smtcEnd > 5 && smtcPos > 0);
                    _lastSmtcPos = smtcPos;
                    _lastSmtcUpdatedTime = tlUpdated;
                    BeginTrackTransition(songId, title, artist, livePos, useClock, isPlaying, smtcEnd);
                    if (props.Thumbnail != null)
                        ExtractAlbumPaletteAsync(props.Thumbnail, songId);
                }
                else
                {
                    if (!_albumHasColors && _albumSongId != songId && props.Thumbnail != null)
                    {
                        _albumSongId = songId;
                        ExtractAlbumPaletteAsync(props.Thumbnail, songId);
                    }
                    if (validMediaSessionTimeline)
                    {
                        double localEst = GetPlaybackSeconds();
                        double drift = Math.Abs(livePos - localEst);
                        bool updatedChanged = tlUpdated != _lastSmtcUpdatedTime;
                        bool shouldAnchor = updatedChanged || !_useSmtcTime || drift > 0.12;
                        SmtcTrace(smtcPos, livePos, localEst, true, updatedChanged, updatedChanged, shouldAnchor, isPlaying);
                        if (shouldAnchor)
                        {
                            _useSmtcTime = true;
                            _basePosSec = livePos;
                            _lastSmtcUpdatedTime = tlUpdated;
                            if (isPlaying) _stopwatch.Restart();
                            else _stopwatch.Reset();
                        }
                        _lastSmtcPos = smtcPos;
                    }
                    else if (smtcPos > 0)
                    {
                        double localEst = GetPlaybackSeconds();
                        double drift = Math.Abs(livePos - localEst);
                        // A large jump means a seek, but players also briefly report 0/near-0 while they
                        // re-buffer the seek target. Only trust a jump once a second poll confirms it.
                        bool jump = Math.Abs(smtcPos - _lastSmtcPos) > 1.5;
                        bool seeked = false;
                        if (jump)
                        {
                            if (_pendingSeekPos >= 0 && Math.Abs(smtcPos - _pendingSeekPos) < 0.6) seeked = true;
                            else _pendingSeekPos = smtcPos;
                        }
                        else { _pendingSeekPos = -1; }
                        // Anchor when the clock was never trusted, when a live source really drifted,
                        // or on a confirmed seek. Never anchor against a frozen timeline or an
                        // unconfirmed jump (that is what dragged the lyrics back to 0:00).
                        bool shouldAnchor = seeked || (!_useSmtcTime && smtcAlive) || (smtcAlive && !jump && drift > 0.35);
                        SmtcTrace(smtcPos, livePos, localEst, smtcAlive, jump, seeked, shouldAnchor, isPlaying);
                        if (shouldAnchor)
                        {
                            _useSmtcTime = true;
                            _basePosSec = seeked ? smtcPos : livePos;
                            if (isPlaying) _stopwatch.Restart();
                            else _stopwatch.Reset();
                        }
                        _lastSmtcPos = smtcPos;
                    }

                    if (isPlaying)
                    {
                        if (!_waitingForAudioOnset && !_stopwatch.IsRunning) _stopwatch.Start();
                    }
                    else
                    {
                        if (_stopwatch.IsRunning) _stopwatch.Stop();
                    }
                }
            }
            catch { }
            finally { _isPollingSmtc = false; }
        }

        private string GetCacheFilePath(string songId)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes("v2|" + songId));
                var sb = new StringBuilder();
                for (int i = 0; i < 12; i++) sb.Append(hash[i].ToString("x2"));
                return IOPath.Combine(_cacheDir, sb.ToString() + ".json");
            }
        }

        private CachedLyrics TryReadCache(string songId)
        {
            try
            {
                string path = GetCacheFilePath(songId);
                if (!File.Exists(path)) return null;
                var ser = new DataContractJsonSerializer(typeof(CachedLyrics));
                using (var fs = File.OpenRead(path))
                    return (CachedLyrics)ser.ReadObject(fs);
            }
            catch { return null; }
        }

        private void WriteCache(string songId, CachedLyrics data)
        {
            try
            {
                WriteJsonAtomic(GetCacheFilePath(songId), data);
            }
            catch { }
        }

        private static List<LyricLine> ParseCachedLyricsReadOnly(CachedLyrics res, bool filterCredits)
        {
            if (res == null || string.IsNullOrWhiteSpace(res.Content)) return new List<LyricLine>();
            List<LyricLine> list;
            if (res.Format == "folia") list = ParseFoliaJson(res.Content, filterCredits);
            else if (res.Format == "krc") list = ParseKrc(res.Content, filterCredits);
            else return ParseLrc(res.Content, res.TranslationLrc, res.RomajiLrc, filterCredits);

            if (list != null && list.Count > 0)
            {
                if (!string.IsNullOrWhiteSpace(res.TranslationLrc) && !list.Any(x => !string.IsNullOrWhiteSpace(x.Translation)))
                    MergeExtraTrackByTime(list, res.TranslationLrc, true);
                if (!string.IsNullOrWhiteSpace(res.RomajiLrc) && !list.Any(x => !string.IsNullOrWhiteSpace(x.Romaji)))
                    MergeExtraTrackByTime(list, res.RomajiLrc, false);
            }
            return list;
        }

        private List<LyricLine> ParseCachedLyrics(CachedLyrics res)
        {
            bool fc = _cfg.FilterCredits;
            _lastAppliedFilterCredits = fc;
            return ParseCachedLyricsReadOnly(res, fc);
        }

        private static bool LooksLikeForeignLyrics(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            int cjk = 0, foreign = 0;
            int step = Math.Max(1, text.Length / 1500);
            for (int i = 0; i < text.Length; i += step)
            {
                char ch = text[i];
                if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z')
                    || (ch >= '\u3040' && ch <= '\u30FF')
                    || (ch >= '\uAC00' && ch <= '\uD7AF'))
                {
                    foreign++;
                }
                else if (ch >= '\u4E00' && ch <= '\u9FFF')
                {
                    cjk++;
                }
            }
            return foreign >= 18 && cjk < Math.Max(10, foreign / 4);
        }

        private static void MergeExtraTrackByTime(List<LyricLine> lines, string extraLrc, bool isTranslation)
        {
            if (lines == null || lines.Count == 0 || string.IsNullOrWhiteSpace(extraLrc)) return;
            var track = ParseLrcRaw(extraLrc, false);
            if (track == null || track.Count == 0) return;
            foreach (var line in lines)
            {
                string matched = FindNearestTrackText(track, line.Time, 0.75);
                if (string.IsNullOrWhiteSpace(matched)) continue;
                if (isTranslation) line.Translation = matched;
                else line.Romaji = matched;
            }
        }

        private void StartFetchLyrics(string songId, string title, string artist, bool bypassCache, double expectedDurSec = 0)
        {
            if (_fetchCts != null)
            {
                try { _fetchCts.Cancel(); } catch { }
                try { _fetchCts.Dispose(); } catch { }
            }
            _fetchCts = new CancellationTokenSource();
            var ct = _fetchCts.Token;

            Task.Run(() =>
            {
                if (ct.IsCancellationRequested) return null;
                // 0. Prefer live Folia local Lyric API (http://127.0.0.1:32109/v1/lyric) when running
                var folia = TryFetchFoliaApi(title, artist, ct);
                if (folia != null && !string.IsNullOrWhiteSpace(folia.Content))
                    return folia;

                if (ct.IsCancellationRequested) return null;
                if (!bypassCache)
                {
                    var cached = TryReadCache(songId);
                    if (cached != null && !string.IsNullOrWhiteSpace(cached.Content))
                        return cached;
                }
                var fetched = FetchLyricsSync(title, artist, _cfg.PreferredSource ?? "Kugou", expectedDurSec, ct);
                if (!ct.IsCancellationRequested && fetched != null && !string.IsNullOrWhiteSpace(fetched.Content))
                    WriteCache(songId, fetched);
                return fetched;
            }, ct).ContinueWith(t =>
            {
                if (ct.IsCancellationRequested || t.IsCanceled || t.IsFaulted || songId != _currentSongId) return;
                var res = t.Result;
                Dispatcher.Invoke(() =>
                {
                    if (ct.IsCancellationRequested || songId != _currentSongId) return;
                    if (res != null && !string.IsNullOrWhiteSpace(res.Content))
                    {
                        _currentRawLyrics = res;
                        if (Math.Abs(res.UserOffsetSec) > 0.001 && Math.Abs(_timeOffset) < 0.001)
                            _timeOffset = Math.Max(-30.0, Math.Min(30.0, res.UserOffsetSec));
                        _lyrics = ParseCachedLyrics(res);
                        _lyricsVersion++;
                        bool hasWordTiming = _lyrics.Any(l => l.Words != null && l.Words.Count > 0);
                        _currentSourceBadge = res.Source + ((res.Format == "krc" || hasWordTiming) ? " · 逐字" : " · LRC");
                        _currentIndex = -1;
                        if (_lyrics.Count > 0)
                        {
                            UpdateLyricRender();
                            PushStateToWebSkin(true);
                            string offsetHint = Math.Abs(_timeOffset) >= 0.05
                                ? (" · 已恢复偏移 " + _timeOffset.ToString("+0.0;-0.0") + "s")
                                : "";
                            if (res.Format == "folia") ShowToast("Folia 歌词已直连同步" + offsetHint);
                            else if (res.Format == "krc") ShowToast("逐字歌词已同步 · " + res.Source + offsetHint);
                            else if (!string.IsNullOrEmpty(offsetHint)) ShowToast("已恢复本曲偏移 " + _timeOffset.ToString("+0.0;-0.0") + "s");
                        }
                        else
                        {
                            _curPrevText = "";
                            SetCurrentText("纯音乐，请欣赏", true);
                            _curNextText = "";
                            if (!_webReady)
                            {
                                _prevLyric.Text = "";
                                SetSweepProgress(1.0);
                                _nextLyric.Text = "";
                            }
                            PushStateToWebSkin(true);
                        }
                    }
                    else
                    {
                        _currentRawLyrics = null;
                        _lyrics = new List<LyricLine>();
                        _lyricsVersion++;
                        _curPrevText = "";
                        SetCurrentText(_currentTitle, false);
                        _curNextText = "暂未找到同步歌词";
                        if (!_webReady)
                        {
                            _prevLyric.Text = "";
                            SetSweepProgress(1.0);
                            _nextLyric.Text = _curNextText;
                        }
                        PushStateToWebSkin(true);
                    }
                });
            });
        }

        private static CachedLyrics TryFetchFoliaApi(string title, string artist, CancellationToken ct)
        {
            string exactTitle = (title ?? "").Trim();
            string strippedTitle = StripArtistPrefixFromTitle(exactTitle, artist);
            string cleanTitle = RxBracketSuffix.Replace(strippedTitle, "").Trim();
            if (string.IsNullOrEmpty(cleanTitle)) cleanTitle = strippedTitle;
            if (string.IsNullOrEmpty(cleanTitle)) cleanTitle = exactTitle;
            var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (ct.IsCancellationRequested) return null;
                string raw = null;
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:32109/v1/lyric");
                    req.Method = "GET";
                    req.Timeout = 500;
                    req.ReadWriteTimeout = 500;
                    req.Proxy = null;
                    using (ct.Register(() => { try { req.Abort(); } catch { } }))
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        raw = sr.ReadToEnd();
                }
                catch
                {
                    // Connection refused / Folia not running or cancelled -> bail immediately
                    return null;
                }

                if (!string.IsNullOrWhiteSpace(raw) && raw.Trim() != "null")
                {
                    try
                    {
                        var root = jss.DeserializeObject(raw) as Dictionary<string, object>;
                        if (root != null && root.ContainsKey("lines") && root["lines"] is object[])
                        {
                            var linesArr = (object[])root["lines"];
                            string fTitle = root.ContainsKey("title") ? Convert.ToString(root["title"]) : "";
                            bool titleOk = string.IsNullOrWhiteSpace(fTitle)
                                || string.IsNullOrWhiteSpace(exactTitle)
                                || IsTitleCompatible(fTitle, exactTitle, cleanTitle);

                            if (titleOk && linesArr.Length > 0)
                            {
                                return new CachedLyrics
                                {
                                    Source = "Folia",
                                    Format = "folia",
                                    Content = raw
                                };
                            }
                        }
                    }
                    catch { }
                }

                // Folia Lyric API is alive, but may still be loading lyrics right after a track switch
                if (attempt < 3)
                {
                    if (ct.WaitHandle.WaitOne(350)) return null;
                }
            }
            return null;
        }

        private static List<LyricLine> ParseFoliaJson(string json, bool filterCredits = true)
        {
            var list = new List<LyricLine>();
            if (string.IsNullOrWhiteSpace(json)) return list;
            try
            {
                var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                var root = jss.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null || !root.ContainsKey("lines") || !(root["lines"] is object[])) return list;

                var linesArr = (object[])root["lines"];
                double rawOffset = root.ContainsKey("offset") && root["offset"] != null ? Convert.ToDouble(root["offset"], CultureInfo.InvariantCulture) : 0.0;
                double offsetSec = Math.Abs(rawOffset) > 15.0 ? (rawOffset / 1000.0) : rawOffset;
                double clipStartMs = root.ContainsKey("clipStartMs") && root["clipStartMs"] != null ? Convert.ToDouble(root["clipStartMs"], CultureInfo.InvariantCulture) : 0.0;
                double clipStartSec = clipStartMs > 0.0 ? (clipStartMs / 1000.0) : 0.0;

                // Detect whether Folia timestamps are seconds or milliseconds
                double maxStart = 0;
                foreach (var o in linesArr)
                {
                    var d = o as Dictionary<string, object>;
                    if (d != null && d.ContainsKey("startTime") && d["startTime"] != null)
                        maxStart = Math.Max(maxStart, Convert.ToDouble(d["startTime"], CultureInfo.InvariantCulture));
                }
                double timeScale = maxStart > 2000.0 ? 0.001 : 1.0;

                foreach (var obj in linesArr)
                {
                    var ld = obj as Dictionary<string, object>;
                    if (ld == null) continue;
                    string text = ld.ContainsKey("text") ? CleanLyricSymbols(Convert.ToString(ld["text"])) : "";
                    if (string.IsNullOrWhiteSpace(text)) continue;

                    double startSec = (ld.ContainsKey("startTime") && ld["startTime"] != null ? Convert.ToDouble(ld["startTime"], CultureInfo.InvariantCulture) : 0.0) * timeScale;
                    double endSec = (ld.ContainsKey("endTime") && ld["endTime"] != null ? Convert.ToDouble(ld["endTime"], CultureInfo.InvariantCulture) : 0.0) * timeScale;
                    if (clipStartSec > 0.5 && endSec > 0.0 && endSec <= clipStartSec) continue;
                    double adjStart = Math.Max(0.0, startSec + offsetSec - clipStartSec);
                    double durSec = endSec > startSec ? (endSec - startSec) : 0.0;

                    string trans = ld.ContainsKey("translation") ? CleanLyricSymbols(Convert.ToString(ld["translation"])) : "";
                    string roma = ld.ContainsKey("romanization") ? CleanLyricSymbols(Convert.ToString(ld["romanization"])) : "";

                    var words = new List<LyricWord>();
                    double accWeight = 0.0;
                    if (ld.ContainsKey("words") && ld["words"] is object[])
                    {
                        foreach (var wo in (object[])ld["words"])
                        {
                            var wd = wo as Dictionary<string, object>;
                            if (wd == null) continue;
                            string wTxt = wd.ContainsKey("text") ? Convert.ToString(wd["text"]) : "";
                            if (string.IsNullOrEmpty(wTxt)) continue;
                            double wStart = (wd.ContainsKey("startTime") && wd["startTime"] != null ? Convert.ToDouble(wd["startTime"], CultureInfo.InvariantCulture) : startSec) * timeScale;
                            double wEnd = (wd.ContainsKey("endTime") && wd["endTime"] != null ? Convert.ToDouble(wd["endTime"], CultureInfo.InvariantCulture) : wStart) * timeScale;
                            double wWeight = VisualCharWeight(wTxt);
                            words.Add(new LyricWord
                            {
                                OffsetSec = Math.Max(0.0, wStart - startSec),
                                DurationSec = Math.Max(0.05, wEnd - wStart),
                                Text = wTxt,
                                WeightStart = accWeight,
                                WeightEnd = accWeight + wWeight
                            });
                            accWeight += wWeight;
                        }
                    }

                    list.Add(new LyricLine
                    {
                        Time = adjStart,
                        Duration = durSec,
                        Text = text,
                        Translation = trans,
                        Romaji = roma,
                        Words = words,
                        TotalWeight = accWeight
                    });
                }
            }
            catch { }
            var ordered = list.OrderBy(x => x.Time).ToList();
            return filterCredits ? FilterCreditLines(ordered) : ordered;
        }

        private static string StripArtistPrefixFromTitle(string title, string artist)
        {
            if (string.IsNullOrWhiteSpace(title)) return "";
            string t = title.Trim();
            string[] seps = new[] { " - ", " — ", " – " };
            foreach (string sep in seps)
            {
                int idx = t.IndexOf(sep, StringComparison.Ordinal);
                if (idx > 0 && idx + sep.Length < t.Length)
                {
                    string left = t.Substring(0, idx).Trim();
                    string right = t.Substring(idx + sep.Length).Trim();
                    if (!string.IsNullOrEmpty(right) && (string.IsNullOrWhiteSpace(artist) || IsArtistMatch(left, artist) || left.Length <= 24))
                        return right;
                }
            }
            return t;
        }

        private static string NormalizeMatchKey(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            string noBracket = RxBracketSuffix.Replace(s, "");
            if (string.IsNullOrWhiteSpace(noBracket)) noBracket = s;
            return RxNormStrip.Replace(noBracket, "").ToLowerInvariant();
        }

        private static bool IsTitleCompatible(string candTitle, string targetExact, string targetClean)
        {
            string nc = NormalizeMatchKey(candTitle);
            string nt1 = NormalizeMatchKey(targetExact);
            string nt2 = NormalizeMatchKey(targetClean);
            if (string.IsNullOrEmpty(nc) || (string.IsNullOrEmpty(nt1) && string.IsNullOrEmpty(nt2))) return false;
            if (nc == nt1 || nc == nt2) return true;
            if (nt2.Length >= 2 && (nc.Contains(nt2) || nt2.Contains(nc))) return true;
            if (nt1.Length >= 2 && (nc.Contains(nt1) || nt1.Contains(nc))) return true;
            // Character-set overlap check for minor spelling / spacing / traditional-simplified differences
            string tgt = string.IsNullOrEmpty(nt2) ? nt1 : nt2;
            if (tgt.Length >= 3)
            {
                int shared = 0;
                foreach (char ch in tgt)
                    if (nc.IndexOf(ch) >= 0) shared++;
                if ((double)shared / tgt.Length >= 0.72 && (double)shared / Math.Max(1, nc.Length) >= 0.45)
                    return true;
            }
            return false;
        }

        private static bool IsArtistMatch(string candArtist, string targetArtist)
        {
            if (string.IsNullOrWhiteSpace(targetArtist)) return true;
            if (string.IsNullOrWhiteSpace(candArtist)) return false;
            string nc = NormalizeMatchKey(candArtist);
            string nt = NormalizeMatchKey(targetArtist);
            if (string.IsNullOrEmpty(nc) || string.IsNullOrEmpty(nt)) return false;
            if (nc == nt || nc.Contains(nt) || nt.Contains(nc)) return true;
            var parts = RxArtistSplit.Split(targetArtist).Where(p => p.Length >= 2);
            foreach (var p in parts)
            {
                string np = NormalizeMatchKey(p);
                if (np.Length >= 2 && nc.Contains(np)) return true;
            }
            return false;
        }

        private static CachedLyrics FetchLyricsSync(string title, string artist, string preferredSource = "Kugou", double expectedDurSec = 0, CancellationToken ct = default(CancellationToken))
        {
            if (ct.IsCancellationRequested) return null;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            string exactTitle = title.Trim();
            string strippedTitle = StripArtistPrefixFromTitle(exactTitle, artist);
            string cleanTitle = RxBracketSuffix.Replace(strippedTitle, "").Trim();
            if (string.IsNullOrEmpty(cleanTitle)) cleanTitle = strippedTitle;
            if (string.IsNullOrEmpty(cleanTitle)) cleanTitle = exactTitle;
            string cleanArtist = RxArtistPrimary.Replace(artist ?? "", "").Trim();

            var queries = new List<string>();
            Action<string> addQ = q =>
            {
                string qt = (q ?? "").Trim();
                if (!string.IsNullOrEmpty(qt) && !queries.Contains(qt)) queries.Add(qt);
            };
            addQ(strippedTitle + " " + cleanArtist);
            addQ(cleanTitle + " " + cleanArtist);
            addQ(exactTitle + " " + cleanArtist);
            addQ(cleanTitle);

            var order = new List<string>();
            if (preferredSource == "NetEase") order.AddRange(new[] { "NetEase", "QQMusic", "Kugou", "LrcLib" });
            else if (preferredSource == "QQMusic") order.AddRange(new[] { "QQMusic", "Kugou", "NetEase", "LrcLib" });
            else if (preferredSource == "LrcLib") order.AddRange(new[] { "LrcLib", "QQMusic", "Kugou", "NetEase" });
            else order.AddRange(new[] { "Kugou", "QQMusic", "NetEase", "LrcLib" });

            CachedLyrics best = null;
            foreach (string src in order)
            {
                if (ct.IsCancellationRequested) return null;
                if (src == "Kugou")
                {
                    var r = TryFetchKugou(queries, exactTitle, cleanTitle, cleanArtist, expectedDurSec, ct);
                    if (r != null) { best = r; break; }
                }
                else if (src == "QQMusic")
                {
                    foreach (string qq in queries.Take(2))
                    {
                        if (ct.IsCancellationRequested) return null;
                        var r = TryFetchQQMusic(qq, exactTitle, cleanTitle, cleanArtist, expectedDurSec, ct);
                        if (r != null) { best = r; break; }
                    }
                    if (best != null) break;
                }
                else if (src == "NetEase")
                {
                    foreach (string nq in queries.Take(3))
                    {
                        if (ct.IsCancellationRequested) return null;
                        var r = TryFetchNetEase(nq, exactTitle, cleanTitle, cleanArtist, expectedDurSec, ct);
                        if (r != null) { best = r; break; }
                    }
                    if (best != null) break;
                }
                else if (src == "LrcLib")
                {
                    var r = TryFetchLrcLib(cleanTitle, cleanArtist, ct);
                    if (r != null) { best = r; break; }
                }
            }

            // 外文/冷门 Remix 歌曲：若首选源缺少中文翻译，静默从网易云跨源补全双语或罗马音轨道
            if (best != null && !string.IsNullOrWhiteSpace(best.Content)
                && !string.Equals(best.Source, "网易云歌词", StringComparison.Ordinal)
                && string.IsNullOrWhiteSpace(best.TranslationLrc))
            {
                bool hasEmbeddedKrcTrans = string.Equals(best.Format, "krc", StringComparison.OrdinalIgnoreCase)
                    && best.Content.IndexOf("\"type\":1", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!hasEmbeddedKrcTrans && LooksLikeForeignLyrics(best.Content))
                {
                    try
                    {
                        CachedLyrics neSup = null;
                        string q1 = (cleanTitle + " " + cleanArtist).Trim();
                        if (!string.IsNullOrEmpty(q1) && !ct.IsCancellationRequested)
                            neSup = TryFetchNetEase(q1, exactTitle, cleanTitle, cleanArtist, expectedDurSec, ct);
                        if ((neSup == null || (string.IsNullOrWhiteSpace(neSup.TranslationLrc) && string.IsNullOrWhiteSpace(neSup.RomajiLrc)))
                            && !string.IsNullOrEmpty(cleanTitle) && !string.Equals(q1, cleanTitle, StringComparison.Ordinal) && !ct.IsCancellationRequested)
                        {
                            var neSup2 = TryFetchNetEase(cleanTitle, exactTitle, cleanTitle, cleanArtist, expectedDurSec, ct);
                            if (neSup2 != null && (!string.IsNullOrWhiteSpace(neSup2.TranslationLrc) || !string.IsNullOrWhiteSpace(neSup2.RomajiLrc)))
                                neSup = neSup2;
                        }
                        if (neSup != null)
                        {
                            bool enriched = false;
                            if (!string.IsNullOrWhiteSpace(neSup.TranslationLrc))
                            {
                                best.TranslationLrc = neSup.TranslationLrc;
                                enriched = true;
                            }
                            if (string.IsNullOrWhiteSpace(best.RomajiLrc) && !string.IsNullOrWhiteSpace(neSup.RomajiLrc))
                            {
                                best.RomajiLrc = neSup.RomajiLrc;
                                enriched = true;
                            }
                            if (enriched && best.Source.IndexOf("双语", StringComparison.Ordinal) < 0)
                                best.Source = best.Source + " + 网易双语";
                        }
                    }
                    catch { }
                }
            }
            return best ?? new CachedLyrics();
        }

        private static CachedLyrics TryFetchKugou(List<string> queries, string exactTitle, string cleanTitle, string cleanArtist, double expectedDurSec = 0, CancellationToken ct = default(CancellationToken))
        {
            var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
            string[] badTags = new[] { "Live", "现场", "演唱会", "翻唱", "DJ", "Remix", "伴奏", "弦乐", "加长版", "抖音", "考古", "r&b", "R&B", "完整版", "变速", "降调" };
            string normExact = NormalizeMatchKey(exactTitle);
            string normClean = NormalizeMatchKey(cleanTitle);

            foreach (string q in queries)
            {
                if (ct.IsCancellationRequested) return null;
                try
                {
                    string enc = Uri.EscapeDataString(q);
                    string sJson = HttpGet("http://mobilecdn.kugou.com/api/v3/search/song?format=json&keyword=" + enc + "&page=1&pagesize=10", null, ct);
                    var root = jss.DeserializeObject(sJson) as Dictionary<string, object>;
                    if (root == null || !root.ContainsKey("data")) continue;
                    var data = root["data"] as Dictionary<string, object>;
                    if (data == null || !data.ContainsKey("info")) continue;
                    var infoArr = data["info"] as object[];
                    if (infoArr == null || infoArr.Length == 0) continue;

                    var scored = new List<Tuple<int, string, string, int, string>>();
                    foreach (var obj in infoArr)
                    {
                        var item = obj as Dictionary<string, object>;
                        if (item == null) continue;
                        string sn = item.ContainsKey("songname") ? Convert.ToString(item["songname"]) : "";
                        string singer = item.ContainsKey("singername") ? Convert.ToString(item["singername"]) : "";
                        string album = item.ContainsKey("album_name") ? Convert.ToString(item["album_name"]) : "";
                        string hash = item.ContainsKey("hash") ? Convert.ToString(item["hash"]) : "";
                        int dur = item.ContainsKey("duration") ? Convert.ToInt32(item["duration"]) : 0;
                        if (string.IsNullOrEmpty(sn) || string.IsNullOrEmpty(hash)) continue;

                        // Hard gate: reject completely unrelated song titles
                        if (!IsTitleCompatible(sn, exactTitle, cleanTitle)) continue;

                        string normSn = NormalizeMatchKey(sn);
                        bool exactTitleHit = normSn == normExact || normSn == normClean;
                        bool artistHit = IsArtistMatch(singer, cleanArtist);

                        // If we have an artist and neither artist matches nor title is exact, skip to avoid wrong songs
                        if (!string.IsNullOrWhiteSpace(cleanArtist) && !artistHit && !exactTitleHit) continue;

                        int score = exactTitleHit ? 0 : 4;
                        if (!string.IsNullOrWhiteSpace(cleanArtist))
                            score += artistHit ? -10 : 12;

                        // Duration check against SMTC timeline when available
                        if (expectedDurSec > 10 && dur > 0)
                        {
                            double diff = Math.Abs(dur - expectedDurSec);
                            if (diff <= 6) score -= 5;
                            else if (diff > 60 && !artistHit) continue;
                            else if (diff > 25) score += 10;
                        }

                        // Penalize covers / DJ / Live / Douyin clips unless explicitly requested
                        foreach (string tag in badTags)
                        {
                            bool wanted = exactTitle.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0;
                            bool hasTag = sn.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0
                                || singer.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0
                                || album.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0;
                            if (hasTag && !wanted) score += 8;
                        }
                        if (dur > 0 && dur < 130 && expectedDurSec <= 0) score += 6; // Short clip / TikTok snippet
                        if (string.IsNullOrWhiteSpace(album)) score += 2;

                        scored.Add(Tuple.Create(score, sn, singer, dur, hash));
                    }

                    foreach (var it in scored.OrderBy(x => x.Item1))
                    {
                        if (ct.IsCancellationRequested) return null;
                        string lrcKw = string.IsNullOrWhiteSpace(it.Item3) ? it.Item2 : (it.Item3 + " - " + it.Item2);
                        string encLrcKw = Uri.EscapeDataString(lrcKw);
                        string lrcSearch = HttpGet(string.Format("http://lyrics.kugou.com/search?ver=1&man=yes&client=pc&keyword={0}&duration={1}&hash={2}", encLrcKw, it.Item4 * 1000, it.Item5), null, ct);
                        var lrcRoot = jss.DeserializeObject(lrcSearch) as Dictionary<string, object>;
                        if (lrcRoot == null || !lrcRoot.ContainsKey("candidates")) continue;
                        var cands = lrcRoot["candidates"] as object[];
                        if (cands == null || cands.Length == 0) continue;

                        // Pick best candidate matching song title, singer & highest Kugou score
                        var bestCand = cands
                            .OfType<Dictionary<string, object>>()
                            .Where(c =>
                            {
                                string csong = c.ContainsKey("song") ? Convert.ToString(c["song"]) : "";
                                return string.IsNullOrWhiteSpace(csong) || IsTitleCompatible(csong, exactTitle, cleanTitle);
                            })
                            .OrderByDescending(c =>
                            {
                                int sc = c.ContainsKey("score") ? Convert.ToInt32(c["score"]) : 0;
                                string csinger = c.ContainsKey("singer") ? Convert.ToString(c["singer"]) : "";
                                if (!string.IsNullOrWhiteSpace(cleanArtist) && IsArtistMatch(csinger, cleanArtist))
                                    sc += 140;
                                else if (!string.IsNullOrWhiteSpace(it.Item3) && csinger.IndexOf(it.Item3, StringComparison.OrdinalIgnoreCase) >= 0)
                                    sc += 80;
                                if (expectedDurSec > 10 && c.ContainsKey("duration"))
                                {
                                    double cdur = Convert.ToDouble(c["duration"]) / 1000.0;
                                    if (cdur > 10 && Math.Abs(cdur - expectedDurSec) <= 6) sc += 50;
                                }
                                return sc;
                            })
                            .FirstOrDefault();

                        if (bestCand == null) continue;
                        string id = bestCand.ContainsKey("id") ? Convert.ToString(bestCand["id"]) : "";
                        string key = bestCand.ContainsKey("accesskey") ? Convert.ToString(bestCand["accesskey"]) : "";
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(key)) continue;

                        try
                        {
                            string krcJson = HttpGet(string.Format("http://lyrics.kugou.com/download?ver=1&client=pc&id={0}&accesskey={1}&fmt=krc&charset=utf8", id, key), null, ct);
                            string b64 = ExtractJsonField(krcJson, "content");
                            if (!string.IsNullOrEmpty(b64))
                            {
                                string decoded = DecodeKrc(Convert.FromBase64String(b64));
                                if (!string.IsNullOrEmpty(decoded) && RxKrcHasLine.IsMatch(decoded))
                                {
                                    return new CachedLyrics
                                    {
                                        Source = "酷狗逐字",
                                        Format = "krc",
                                        Content = decoded,
                                        Duration = it.Item4
                                    };
                                }
                            }
                        }
                        catch { }

                        if (ct.IsCancellationRequested) return null;
                        try
                        {
                            string lrcJson = HttpGet(string.Format("http://lyrics.kugou.com/download?ver=1&client=pc&id={0}&accesskey={1}&fmt=lrc&charset=utf8", id, key), null, ct);
                            string b64 = ExtractJsonField(lrcJson, "content");
                            if (!string.IsNullOrEmpty(b64))
                            {
                                string lrc = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                                if (RxLrcHasTime.IsMatch(lrc))
                                {
                                    return new CachedLyrics
                                    {
                                        Source = "酷狗歌词",
                                        Format = "lrc",
                                        Content = lrc,
                                        Duration = it.Item4
                                    };
                                }
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return null;
        }

        private static CachedLyrics TryFetchNetEase(string query, string exactTitle, string cleanTitle, string cleanArtist, double expectedDurSec = 0, CancellationToken ct = default(CancellationToken))
        {
            try
            {
                if (ct.IsCancellationRequested) return null;
                var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                string enc = Uri.EscapeDataString(query);
                string neSearch = HttpRequest("POST", "https://music.163.com/api/cloudsearch/pc?s=" + enc + "&type=1&limit=8", "https://music.163.com/", ct);
                var root = jss.DeserializeObject(neSearch) as Dictionary<string, object>;
                if (root == null || !root.ContainsKey("result")) return null;
                var result = root["result"] as Dictionary<string, object>;
                if (result == null || !result.ContainsKey("songs")) return null;
                var songs = result["songs"] as object[];
                if (songs == null || songs.Length == 0) return null;

                string normExact = NormalizeMatchKey(exactTitle);
                string normClean = NormalizeMatchKey(cleanTitle);
                var ranked = new List<Tuple<int, string>>();

                foreach (var obj in songs)
                {
                    var s = obj as Dictionary<string, object>;
                    if (s == null || !s.ContainsKey("id")) continue;
                    string songId = Convert.ToString(s["id"]);
                    string name = s.ContainsKey("name") ? Convert.ToString(s["name"]) : "";
                    if (!IsTitleCompatible(name, exactTitle, cleanTitle)) continue;

                    string artistsJoined = "";
                    if (s.ContainsKey("ar") && s["ar"] is object[])
                    {
                        var arArr = (object[])s["ar"];
                        artistsJoined = string.Join(" ", arArr.OfType<Dictionary<string, object>>()
                            .Where(a => a.ContainsKey("name"))
                            .Select(a => Convert.ToString(a["name"])));
                    }

                    string normName = NormalizeMatchKey(name);
                    bool exactHit = normName == normExact || normName == normClean;
                    bool artistHit = IsArtistMatch(artistsJoined, cleanArtist);
                    if (!string.IsNullOrWhiteSpace(cleanArtist) && !artistHit && !exactHit) continue;

                    int sc = exactHit ? 0 : 4;
                    if (!string.IsNullOrWhiteSpace(cleanArtist))
                        sc += artistHit ? -10 : 12;

                    if (expectedDurSec > 10 && s.ContainsKey("dt"))
                    {
                        double durSec = Convert.ToDouble(s["dt"]) / 1000.0;
                        if (durSec > 10)
                        {
                            double diff = Math.Abs(durSec - expectedDurSec);
                            if (diff <= 6) sc -= 5;
                            else if (diff > 60 && !artistHit) continue;
                            else if (diff > 25) sc += 10;
                        }
                    }

                    ranked.Add(Tuple.Create(sc, songId));
                }

                foreach (var entry in ranked.OrderBy(x => x.Item1))
                {
                    if (ct.IsCancellationRequested) return null;
                    string songId = entry.Item2;
                    string neLrc = HttpGet("https://music.163.com/api/song/lyric?id=" + songId + "&lv=1&kv=1&tv=-1&rv=-1", "https://music.163.com/", ct);
                    var lrcRoot = jss.DeserializeObject(neLrc) as Dictionary<string, object>;
                    if (lrcRoot == null) continue;
                    string lrc = "";
                    string tlrc = "";
                    string rlrc = "";
                    if (lrcRoot.ContainsKey("lrc") && lrcRoot["lrc"] is Dictionary<string, object>)
                    {
                        var ld = (Dictionary<string, object>)lrcRoot["lrc"];
                        if (ld.ContainsKey("lyric")) lrc = Convert.ToString(ld["lyric"]);
                    }
                    if (lrcRoot.ContainsKey("tlyric") && lrcRoot["tlyric"] is Dictionary<string, object>)
                    {
                        var td = (Dictionary<string, object>)lrcRoot["tlyric"];
                        if (td.ContainsKey("lyric")) tlrc = Convert.ToString(td["lyric"]);
                    }
                    if (lrcRoot.ContainsKey("romalrc") && lrcRoot["romalrc"] is Dictionary<string, object>)
                    {
                        var rd = (Dictionary<string, object>)lrcRoot["romalrc"];
                        if (rd.ContainsKey("lyric")) rlrc = Convert.ToString(rd["lyric"]);
                    }
                    if (!string.IsNullOrWhiteSpace(lrc) && RxLrcHasTime.IsMatch(lrc))
                        return new CachedLyrics { Source = "网易云歌词", Format = "lrc", Content = lrc, TranslationLrc = tlrc, RomajiLrc = rlrc };
                }
            }
            catch { }
            return null;
        }

        private static string DecodeHtmlEntitiesBasic(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&apos;", "'")
                    .Replace("&#39;", "'")
                    .Replace("&quot;", "\"")
                    .Replace("&#34;", "\"")
                    .Replace("&amp;", "&")
                    .Replace("&lt;", "<")
                    .Replace("&gt;", ">")
                    .Replace("&#10;", "\n")
                    .Replace("&#13;", "");
        }

        private static CachedLyrics TryFetchQQMusic(string query, string exactTitle, string cleanTitle, string cleanArtist, double expectedDurSec = 0, CancellationToken ct = default(CancellationToken))
        {
            try
            {
                if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(query)) return null;
                string url = "https://c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&p=1&n=6&w=" + Uri.EscapeDataString(query);
                string qqSearch = HttpGet(url, "https://y.qq.com/", ct);
                var jss = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                var root = jss.DeserializeObject(qqSearch) as Dictionary<string, object>;
                var data = (root != null && root.ContainsKey("data")) ? root["data"] as Dictionary<string, object> : null;
                var song = (data != null && data.ContainsKey("song")) ? data["song"] as Dictionary<string, object> : null;
                var list = (song != null && song.ContainsKey("list")) ? song["list"] as object[] : null;
                if (list == null || list.Length == 0) return null;

                string normExact = NormalizeMatchKey(exactTitle);
                string normClean = NormalizeMatchKey(cleanTitle);
                var ranked = new List<Tuple<int, string, double>>();
                foreach (var obj in list)
                {
                    var s = obj as Dictionary<string, object>;
                    if (s == null) continue;
                    string mid = s.ContainsKey("songmid") ? Convert.ToString(s["songmid"]) : "";
                    string name = s.ContainsKey("songname") ? Convert.ToString(s["songname"]) : "";
                    if (string.IsNullOrEmpty(mid) || string.IsNullOrEmpty(name)) continue;

                    string artistsJoined = "";
                    if (s.ContainsKey("singer") && s["singer"] is object[])
                    {
                        var sgs = (object[])s["singer"];
                        artistsJoined = string.Join(" ", sgs.OfType<Dictionary<string, object>>()
                            .Where(a => a.ContainsKey("name"))
                            .Select(a => Convert.ToString(a["name"])));
                    }

                    string normName = NormalizeMatchKey(name);
                    bool exactHit = normName == normExact || normName == normClean;
                    bool artistHit = IsArtistMatch(artistsJoined, cleanArtist);
                    if (!string.IsNullOrWhiteSpace(cleanArtist) && !artistHit && !exactHit) continue;

                    int sc = exactHit ? 0 : 4;
                    if (!string.IsNullOrWhiteSpace(cleanArtist))
                        sc += artistHit ? -10 : 12;

                    double durSec = s.ContainsKey("interval") ? Convert.ToDouble(s["interval"]) : 0.0;
                    if (expectedDurSec > 10 && durSec > 10)
                    {
                        double diff = Math.Abs(durSec - expectedDurSec);
                        if (diff <= 6) sc -= 5;
                        else if (diff > 60 && !artistHit) continue;
                        else if (diff > 25) sc += 10;
                    }
                    ranked.Add(Tuple.Create(sc, mid, durSec));
                }

                foreach (var entry in ranked.OrderBy(x => x.Item1))
                {
                    if (ct.IsCancellationRequested) return null;
                    string qqLrc = HttpGet("https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=" + Uri.EscapeDataString(entry.Item2) + "&format=json&nobase64=1", "https://y.qq.com/", ct);
                    var lrcRoot = jss.DeserializeObject(qqLrc) as Dictionary<string, object>;
                    if (lrcRoot == null) continue;
                    string lrc = lrcRoot.ContainsKey("lyric") ? DecodeHtmlEntitiesBasic(Convert.ToString(lrcRoot["lyric"])) : "";
                    string tlrc = lrcRoot.ContainsKey("trans") ? DecodeHtmlEntitiesBasic(Convert.ToString(lrcRoot["trans"])) : "";
                    if (!string.IsNullOrWhiteSpace(lrc) && RxLrcHasTime.IsMatch(lrc))
                        return new CachedLyrics { Source = "QQ 音乐", Format = "lrc", Content = lrc, TranslationLrc = tlrc, Duration = entry.Item3 };
                }
            }
            catch { }
            return null;
        }

        private static CachedLyrics TryFetchLrcLib(string cleanTitle, string cleanArtist, CancellationToken ct = default(CancellationToken))
        {
            try
            {
                if (ct.IsCancellationRequested) return null;
                string url = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(cleanTitle) + "&artist_name=" + Uri.EscapeDataString(cleanArtist);
                string lrclib = HttpGet(url, null, ct);
                var lm = RxLrcLibSynced.Match(lrclib);
                if (lm.Success)
                {
                    string lrc = UnescapeJson(lm.Groups[1].Value);
                    if (RxLrcHasTime.IsMatch(lrc))
                        return new CachedLyrics { Source = "LRCLIB", Format = "lrc", Content = lrc };
                }
            }
            catch { }
            return null;
        }

        private static string DecodeKrc(byte[] raw)
        {
            if (raw == null || raw.Length <= 6) return "";
            if (raw[0] != (byte)'k' || raw[1] != (byte)'r' || raw[2] != (byte)'c' || raw[3] != (byte)'1')
                return "";

            int len = raw.Length - 4;
            byte[] dec = new byte[len];
            for (int i = 0; i < len; i++)
                dec[i] = (byte)(raw[i + 4] ^ KrcXorKey[i % 16]);

            // Skip 2-byte zlib header (0x78 0x9C) for DeflateStream
            using (var ms = new MemoryStream(dec, 2, len - 2))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var sr = new StreamReader(ds, Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static double VisualCharWeight(string text)
        {
            double w = 0;
            foreach (char c in text)
            {
                if (c == ' ') w += 0.55;
                else if (c > 0x7F) w += 2.0; // CJK full-width
                else w += 1.05;
            }
            return Math.Max(0.2, w);
        }

        private static List<LyricLine> ParseKrc(string krcText, bool filterCredits = true)
        {
            var list = new List<LyricLine>();
            if (string.IsNullOrWhiteSpace(krcText)) return list;

            double offsetSec = 0.0;
            var offM = RxOffsetTag.Match(krcText);
            if (offM.Success) offsetSec = double.Parse(offM.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0;

            // Parse optional KRC bilingual translation (type 1) & romaji/jyutping (type 0)
            List<string> transLines;
            List<string> romajiLines;
            ParseKrcLanguageTracks(krcText, out transLines, out romajiLines);

            int lyricRowIdx = 0;
            foreach (string raw in krcText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var lm = RxKrcLine.Match(raw);
                if (!lm.Success) continue;

                double startSec = Math.Max(0.0, double.Parse(lm.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0 - offsetSec);
                double durSec = double.Parse(lm.Groups[2].Value, CultureInfo.InvariantCulture) / 1000.0;
                string body = lm.Groups[3].Value;

                var words = new List<LyricWord>();
                var fullText = new StringBuilder();
                double accWeight = 0.0;

                foreach (Match wm in RxKrcWord.Matches(body))
                {
                    double wOff = double.Parse(wm.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0;
                    double wDur = double.Parse(wm.Groups[2].Value, CultureInfo.InvariantCulture) / 1000.0;
                    string wTxt = wm.Groups[3].Value;
                    if (string.IsNullOrEmpty(wTxt)) continue;

                    double wWeight = VisualCharWeight(wTxt);
                    words.Add(new LyricWord
                    {
                        OffsetSec = wOff,
                        DurationSec = wDur,
                        Text = wTxt,
                        WeightStart = accWeight,
                        WeightEnd = accWeight + wWeight
                    });
                    accWeight += wWeight;
                    fullText.Append(wTxt);
                }

                string lineRaw = fullText.Length > 0 ? fullText.ToString() : RxStripAngleTags.Replace(body, "");
                string lineStr = CleanLyricSymbols(lineRaw);
                string trans = CleanLyricSymbols((transLines != null && lyricRowIdx < transLines.Count) ? transLines[lyricRowIdx] : "");
                string roma = CleanLyricSymbols((romajiLines != null && lyricRowIdx < romajiLines.Count) ? romajiLines[lyricRowIdx] : "");
                lyricRowIdx++;

                if (string.IsNullOrWhiteSpace(lineStr)) continue;
                list.Add(new LyricLine
                {
                    Time = startSec,
                    Duration = durSec,
                    Text = lineStr,
                    Translation = trans,
                    Romaji = roma,
                    Words = words,
                    TotalWeight = accWeight
                });
            }

            var ordered = list.OrderBy(x => x.Time).ToList();
            return filterCredits ? FilterCreditLines(ordered) : ordered;
        }

        private static string CleanLyricSymbols(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            s = RxDirtySymbols.Replace(s, " ");
            return RxMultiSpace.Replace(s, " ").Trim();
        }

        private static List<LyricLine> FilterCreditLines(List<LyricLine> lines)
        {
            if (lines == null || lines.Count <= 4) return lines;
            var filtered = new List<LyricLine>();
            for (int i = 0; i < lines.Count; i++)
            {
                // Only filter credit lines in the opening 18 seconds
                if (lines[i].Time < 18.0 && RxCreditLine.IsMatch(lines[i].Text)) continue;
                filtered.Add(lines[i]);
            }
            return filtered.Count >= 3 ? filtered : lines;
        }

        private static void ParseKrcLanguageTracks(string krcText, out List<string> transLines, out List<string> romajiLines)
        {
            transLines = null;
            romajiLines = null;
            try
            {
                var m = RxKrcLang.Match(krcText);
                if (!m.Success) return;
                string json = Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value));
                var jss = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                var root = jss.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null || !root.ContainsKey("content")) return;
                var contentArr = root["content"] as object[];
                if (contentArr == null) return;

                foreach (var itemObj in contentArr)
                {
                    var item = itemObj as Dictionary<string, object>;
                    if (item == null || !item.ContainsKey("type") || !item.ContainsKey("lyricContent")) continue;
                    int tp = Convert.ToInt32(item["type"]);
                    var rows = item["lyricContent"] as object[];
                    if (rows == null) continue;

                    var parsedRows = new List<string>(rows.Length);
                    foreach (var rObj in rows)
                    {
                        var segs = rObj as object[];
                        if (segs == null || segs.Length == 0) { parsedRows.Add(""); continue; }
                        var parts = new List<string>(segs.Length);
                        foreach (var sg in segs)
                        {
                            string s = Convert.ToString(sg);
                            if (!string.IsNullOrEmpty(s)) parts.Add(s);
                        }
                        string joined = tp == 0 ? string.Join(" ", parts) : string.Join("", parts);
                        parsedRows.Add(RxMultiSpace.Replace(joined, " ").Trim());
                    }
                    if (tp == 1) transLines = parsedRows;
                    else if (tp == 0) romajiLines = parsedRows;
                }
            }
            catch { }
        }

        private static string FindNearestTrackText(List<LyricLine> sortedTrack, double targetTime, double maxDiffSec)
        {
            if (sortedTrack == null || sortedTrack.Count == 0) return "";
            int lo = 0, hi = sortedTrack.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sortedTrack[mid].Time < targetTime) lo = mid + 1;
                else hi = mid;
            }
            string bestText = "";
            double bestDist = maxDiffSec;
            for (int i = Math.Max(0, lo - 1); i <= Math.Min(sortedTrack.Count - 1, lo + 1); i++)
            {
                double d = Math.Abs(sortedTrack[i].Time - targetTime);
                if (d <= bestDist)
                {
                    bestDist = d;
                    bestText = sortedTrack[i].Text;
                }
            }
            return bestText;
        }

        private static List<LyricLine> ParseLrc(string lrcText, string translationLrc, string romajiLrc = "", bool filterCredits = true)
        {
            var list = new List<LyricLine>();
            if (string.IsNullOrWhiteSpace(lrcText)) return list;

            List<LyricLine> transTrack = string.IsNullOrWhiteSpace(translationLrc) ? null : ParseLrcRaw(translationLrc, false);
            List<LyricLine> romaTrack = string.IsNullOrWhiteSpace(romajiLrc) ? null : ParseLrcRaw(romajiLrc, false);

            foreach (var item in ParseLrcRaw(lrcText, filterCredits))
            {
                if (transTrack != null)
                {
                    string tr = FindNearestTrackText(transTrack, item.Time, 0.48);
                    if (!string.IsNullOrEmpty(tr)) item.Translation = tr;
                }
                if (romaTrack != null)
                {
                    string rm = FindNearestTrackText(romaTrack, item.Time, 0.48);
                    if (!string.IsNullOrEmpty(rm)) item.Romaji = rm;
                }
                list.Add(item);
            }
            return list;
        }

        private static List<LyricLine> ParseLrcRaw(string lrcText, bool filterCredits = true)
        {
            var list = new List<LyricLine>();
            double offsetSec = 0.0;
            var offM = RxOffsetTag.Match(lrcText);
            if (offM.Success) offsetSec = double.Parse(offM.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0;

            foreach (string raw in lrcText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var matches = RxLrcTimeTag.Matches(raw);
                if (matches.Count == 0) continue;
                string txt = CleanLyricSymbols(RxLrcTimeTag.Replace(raw, ""));
                if (string.IsNullOrWhiteSpace(txt)) continue;

                foreach (Match m in matches)
                {
                    int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    string msStr = m.Groups[3].Value;
                    int ms = 0;
                    if (msStr.Length == 2) ms = int.Parse(msStr, CultureInfo.InvariantCulture) * 10;
                    else if (msStr.Length == 3) ms = int.Parse(msStr, CultureInfo.InvariantCulture);
                    else if (msStr.Length == 1) ms = int.Parse(msStr, CultureInfo.InvariantCulture) * 100;

                    double t = Math.Max(0.0, min * 60 + sec + ms / 1000.0 - offsetSec);
                    list.Add(new LyricLine { Time = t, Text = txt });
                }
            }
            var ordered = list.OrderBy(x => x.Time).ToList();
            return filterCredits ? FilterCreditLines(ordered) : ordered;
        }

        private static string ExtractJsonField(string json, string field)
        {
            var m = Regex.Match(json, "\"" + field + "\"\\s*:\\s*\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : "";
        }

        private static string HttpGet(string url, string referer = null, CancellationToken ct = default(CancellationToken))
        {
            return HttpRequest("GET", url, referer, ct);
        }

        private static string HttpRequest(string method, string url, string referer = null, CancellationToken ct = default(CancellationToken))
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = method;
                    req.Timeout = 5000;
                    req.ReadWriteTimeout = 5000;
                    req.KeepAlive = (attempt == 0);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                    if (method == "POST") req.ContentLength = 0;
                    if (!string.IsNullOrEmpty(referer)) req.Referer = referer;
                    using (ct.Register(() => { try { req.Abort(); } catch { } }))
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        return sr.ReadToEnd();
                }
                catch
                {
                    if (ct.IsCancellationRequested || attempt == 1) throw;
                    if (ct.WaitHandle.WaitOne(150)) ct.ThrowIfCancellationRequested();
                }
            }
            return "";
        }

        private static string UnescapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return RxJsonEscape.Replace(s, m =>
            {
                string g = m.Groups[1].Value;
                if (g == "n") return "\n";
                if (g == "r") return "\r";
                if (g == "t") return "\t";
                if (g == "\"") return "\"";
                if (g == "\\") return "\\";
                if (g == "/") return "/";
                if (g == "b") return "\b";
                if (g == "f") return "\f";
                if (g.Length == 5 && g[0] == 'u')
                {
                    int code;
                    if (int.TryParse(g.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        return ((char)code).ToString();
                }
                return m.Value;
            });
        }

        private static void WriteJsonAtomic<T>(string targetPath, T data)
        {
            string dir = IOPath.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            var ser = new DataContractJsonSerializer(typeof(T));
            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, data);
                bytes = ms.ToArray();
            }
            lock (_ioSyncLock)
            {
                string tmpPath = targetPath + ".tmp";
                try
                {
                    using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(true);
                    }
                    if (File.Exists(targetPath))
                    {
                        try
                        {
                            File.Replace(tmpPath, targetPath, null, true);
                        }
                        catch
                        {
                            File.Copy(tmpPath, targetPath, true);
                            File.Delete(tmpPath);
                        }
                    }
                    else
                    {
                        File.Move(tmpPath, targetPath);
                    }
                }
                finally
                {
                    if (File.Exists(tmpPath))
                    {
                        try { File.Delete(tmpPath); } catch { }
                    }
                }
            }
        }

        private void LoadConfig()
        {
            _cfg = new AppConfig();
            if (File.Exists(_configPath))
            {
                byte[] raw = null;
                bool ioFailed = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        using (var fs = new FileStream(_configPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            raw = new byte[fs.Length];
                            int offset = 0;
                            while (offset < raw.Length)
                            {
                                int read = fs.Read(raw, offset, raw.Length - offset);
                                if (read <= 0) break;
                                offset += read;
                            }
                            if (offset != raw.Length) Array.Resize(ref raw, offset);
                        }
                        ioFailed = false;
                        break;
                    }
                    catch (IOException)
                    {
                        ioFailed = true;
                        Thread.Sleep(60);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        ioFailed = true;
                        break;
                    }
                }

                if (!ioFailed && raw != null)
                {
                    try
                    {
                        int start = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
                        bool allBlank = true;
                        for (int i = start; i < raw.Length; i++)
                        {
                            byte b = raw[i];
                            if (b != (byte)' ' && b != (byte)'\t' && b != (byte)'\r' && b != (byte)'\n')
                            {
                                allBlank = false;
                                break;
                            }
                        }
                        if (allBlank)
                            throw new SerializationException("Empty config file");

                        var ser = new DataContractJsonSerializer(typeof(AppConfig));
                        using (var ms = new MemoryStream(raw, start, raw.Length - start))
                        {
                            var loaded = (AppConfig)ser.ReadObject(ms);
                            if (loaded != null) _cfg = loaded;
                        }
                        _cfg.CustomCss = SanitizeCustomCss(_cfg.CustomCss);
                        if (!_cfg.Enable3dCastShadow.HasValue) _cfg.Enable3dCastShadow = true;
                        if (string.IsNullOrWhiteSpace(_cfg.Shadow3dStyle))
                            _cfg.Shadow3dStyle = (_cfg.Enable3dCastShadow == false) ? "Off" : "Float";
                        string norm3d = NormalizeShadow3dStyle(_cfg.Shadow3dStyle);
                        _cfg.Shadow3dStyle = norm3d;
                        _cfg.Enable3dCastShadow = !string.Equals(norm3d, "Off", StringComparison.OrdinalIgnoreCase);
                        if (_cfg.Shadow3dDepth < 0.15) _cfg.Shadow3dDepth = 1.0;
                        _cfg.ParticleStyle = NormalizeParticleStyle(_cfg.ParticleStyle);
                        if (_cfg.SubFontScale < 0.25) _cfg.SubFontScale = 0.48;
                        if (_cfg.LineGapScale < 0.30) _cfg.LineGapScale = 1.0;
                        if (string.IsNullOrWhiteSpace(_cfg.HotkeyToggleVisible)) _cfg.HotkeyToggleVisible = "Ctrl+Alt+L";
                        if (string.IsNullOrWhiteSpace(_cfg.HotkeyToggleLock)) _cfg.HotkeyToggleLock = "Ctrl+Alt+K";
                        if (string.IsNullOrWhiteSpace(_cfg.HotkeyOffsetMinus)) _cfg.HotkeyOffsetMinus = "Ctrl+Alt+Left";
                        if (string.IsNullOrWhiteSpace(_cfg.HotkeyOffsetPlus)) _cfg.HotkeyOffsetPlus = "Ctrl+Alt+Right";
                        if (string.IsNullOrWhiteSpace(_cfg.HotkeyAlignLine)) _cfg.HotkeyAlignLine = "Ctrl+Alt+Enter";
                    }
                    catch (Exception ex)
                    {
                        if (ex is SerializationException || ex is System.Xml.XmlException || ex is InvalidDataContractException)
                        {
                            try
                            {
                                string corruptBak = IOPath.Combine(_baseDir, "config.corrupt.bak");
                                File.Copy(_configPath, corruptBak, true);
                            }
                            catch { }
                        }
                        _cfg = new AppConfig();
                    }
                }
            }
            if (!string.IsNullOrEmpty(_cfg.CustomFontFile))
            {
                string fontPath = IOPath.Combine(FontsDir, _cfg.CustomFontFile);
                if (!File.Exists(fontPath))
                {
                    _cfg.CustomFontFile = "";
                    _cfg.FontFamily = "Noto Serif SC";
                }
            }
            EnsureStarterPresets();
        }

        private static string NormalizeParticleStyle(string style)
        {
            if (string.IsNullOrWhiteSpace(style)) return "Snow";
            switch (style.Trim().ToLowerInvariant())
            {
                case "snow": return "Snow";
                case "sunbeam": return "Sunbeam";
                case "firefly": return "Firefly";
                case "sakura": return "Sakura";
                default: return "Snow";
            }
        }

        private static string NormalizeShadow3dStyle(string style)
        {
            if (string.IsNullOrWhiteSpace(style)) return "Float";
            switch (style.Trim().ToLowerInvariant())
            {
                case "off": return "Off";
                case "float": return "Float";
                case "extrude": return "Extrude";
                case "floor": return "Floor";
                case "mirror": return "Mirror";
                case "chroma": return "Chroma";
                default: return "Float";
            }
        }

        private void SaveConfig()
        {
            try
            {
                WriteJsonAtomic(_configPath, _cfg);
            }
            catch { }
        }

        private static MediaColor ColorFromHex(string hex)
        {
            return (MediaColor)MediaColorConverter.ConvertFromString(hex);
        }

        private static MediaBrush BrushFromHex(string hex)
        {
            MediaBrush cached;
            if (_frozenBrushCache.TryGetValue(hex ?? "", out cached)) return cached;
            var b = new SolidColorBrush(ColorFromHex(hex));
            b.Freeze();
            _frozenBrushCache[hex ?? ""] = b;
            return b;
        }

        [STAThread]
        public static void Main(string[] args)
        {
            bool openSettings = args != null && args.Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase));
            bool captureSettings = args != null && args.Any(a => string.Equals(a, "--capture-settings", StringComparison.OrdinalIgnoreCase));
            bool silentStart = args != null && args.Any(a => string.Equals(a, "--silent-start", StringComparison.OrdinalIgnoreCase));
            bool cmdToggle = args != null && args.Any(a => string.Equals(a, "--toggle", StringComparison.OrdinalIgnoreCase));
            bool cmdShow = args != null && args.Any(a => string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase));
            bool cmdHide = args != null && args.Any(a => string.Equals(a, "--hide", StringComparison.OrdinalIgnoreCase));
            bool cmdQuit = args != null && args.Any(a => string.Equals(a, "--quit", StringComparison.OrdinalIgnoreCase));

            if (cmdToggle || cmdShow || cmdHide || cmdQuit)
            {
                uint msg = cmdQuit ? Win32Helper.WM_QUIT_APP
                    : cmdShow ? Win32Helper.WM_SHOW_LYRICS
                    : cmdHide ? Win32Helper.WM_HIDE_LYRICS
                    : Win32Helper.WM_TOGGLE_VISIBLE;
                Win32Helper.PostMessage(Win32Helper.HWND_BROADCAST, msg, IntPtr.Zero, IntPtr.Zero);
                return;
            }

            using (var mutex = new Mutex(false, "Global\\SnowLyrics_SingleInstance_Mutex"))
            {
                bool acquired = false;
                try
                {
                    acquired = mutex.WaitOne(0, false);
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }
                if (!acquired)
                {
                    if (silentStart)
                    {
                        return;
                    }
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting(WakeEventName))
                            ev.Set();
                    }
                    catch { }
                    Win32Helper.PostMessage(Win32Helper.HWND_BROADCAST, Win32Helper.WM_SHOW_SETTINGS, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                try
                {
                    var app = new Application();
                    app.Run(new SnowLyricsWindow(openSettings, captureSettings));
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }
    }
}
