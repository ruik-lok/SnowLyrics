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
}
