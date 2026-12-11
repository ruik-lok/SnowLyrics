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
}
