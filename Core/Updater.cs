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
    public partial class SnowLyricsWindow : Window
    {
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
    }
}