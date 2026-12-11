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
}
