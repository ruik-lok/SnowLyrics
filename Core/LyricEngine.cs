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
    public partial class SnowLyricsWindow
    {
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

        private static readonly Regex RxInstrumentalTitle = new Regex(
            @"(纯音乐|伴奏|钢琴版|钢琴曲|轻音乐|器乐版?|笛子版?|古筝版?|小?提琴版?|吉他版|八音盒|消音|Instrumental|Piano\s*Ver|Off\s*Vocal|No\s*Vocal|Karaoke|Backing\s*Track|Type\s*Beat|\bLo-?Fi\b)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static bool IsInstrumentalTitle(string title)
        {
            return !string.IsNullOrWhiteSpace(title) && RxInstrumentalTitle.IsMatch(title);
        }

        private static bool IsGenericArtist(string artist)
        {
            if (string.IsNullOrWhiteSpace(artist)) return true;
            string low = artist.Trim().ToLowerInvariant();
            return low == "unknown" || low == "unknown artist" || low == "未知" || low == "未知歌手"
                || low == "群星" || low == "various artists" || low == "va" || low == "佚名";
        }

        private static bool IsOfficialInstrumentalLyric(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return false;
            bool hasMarker = content.IndexOf("纯音乐，请欣赏", StringComparison.OrdinalIgnoreCase) >= 0
                || content.IndexOf("纯音乐,请欣赏", StringComparison.OrdinalIgnoreCase) >= 0
                || content.IndexOf("纯音乐，敬请欣赏", StringComparison.OrdinalIgnoreCase) >= 0
                || content.IndexOf("没有填词的纯音乐", StringComparison.OrdinalIgnoreCase) >= 0
                || content.IndexOf("此歌曲为没有填词", StringComparison.OrdinalIgnoreCase) >= 0
                || content.IndexOf("纯音乐无歌词", StringComparison.OrdinalIgnoreCase) >= 0
                || content.IndexOf("Pure Music", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!hasMarker) return false;
            int timeTags = RxLrcHasTime.Matches(content).Count + RxKrcHasLine.Matches(content).Count;
            return timeTags <= 3;
        }

        private static bool IsTitleCompatible(string candTitle, string targetExact, string targetClean)
        {
            string nc = NormalizeMatchKey(candTitle);
            string nt1 = NormalizeMatchKey(targetExact);
            string nt2 = NormalizeMatchKey(targetClean);
            if (string.IsNullOrEmpty(nc) || (string.IsNullOrEmpty(nt1) && string.IsNullOrEmpty(nt2))) return false;
            if (nc == nt1 || nc == nt2) return true;
            if (nt2.Length >= 2 && (nc.Contains(nt2) || nt2.Contains(nc)))
            {
                double lenRatio = (double)Math.Min(nc.Length, nt2.Length) / Math.Max(1, Math.Max(nc.Length, nt2.Length));
                if (lenRatio >= 0.55) return true;
            }
            if (nt1.Length >= 2 && (nc.Contains(nt1) || nt1.Contains(nc)))
            {
                double lenRatio = (double)Math.Min(nc.Length, nt1.Length) / Math.Max(1, Math.Max(nc.Length, nt1.Length));
                if (lenRatio >= 0.55) return true;
            }
            // Character-set overlap check for minor spelling / spacing / traditional-simplified differences
            string tgt = string.IsNullOrEmpty(nt2) ? nt1 : nt2;
            if (tgt.Length >= 3)
            {
                int shared = 0;
                foreach (char ch in tgt)
                    if (nc.IndexOf(ch) >= 0) shared++;
                if ((double)shared / tgt.Length >= 0.72 && (double)shared / Math.Max(1, nc.Length) >= 0.50)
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
            if (IsInstrumentalTitle(exactTitle))
                return new CachedLyrics { Source = "纯音乐", Format = "lrc", Content = "" };

            string strippedTitle = StripArtistPrefixFromTitle(exactTitle, artist);
            string cleanTitle = RxBracketSuffix.Replace(strippedTitle, "").Trim();
            if (string.IsNullOrEmpty(cleanTitle)) cleanTitle = strippedTitle;
            if (string.IsNullOrEmpty(cleanTitle)) cleanTitle = exactTitle;
            string cleanArtist = RxArtistPrimary.Replace(artist ?? "", "").Trim();
            bool hasKnownArtist = !IsGenericArtist(cleanArtist);

            var queries = new List<string>();
            Action<string> addQ = q =>
            {
                string qt = (q ?? "").Trim();
                if (!string.IsNullOrEmpty(qt) && !queries.Contains(qt)) queries.Add(qt);
            };
            if (hasKnownArtist)
            {
                addQ(strippedTitle + " " + cleanArtist);
                addQ(cleanTitle + " " + cleanArtist);
                addQ(exactTitle + " " + cleanArtist);
            }
            else
            {
                addQ(cleanTitle);
                addQ(strippedTitle);
                addQ(exactTitle);
            }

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
                    if (!hasKnownArtist) continue;
                    var r = TryFetchLrcLib(cleanTitle, cleanArtist, ct);
                    if (r != null) { best = r; break; }
                }
            }

            if (best != null && string.Equals(best.Source, "纯音乐", StringComparison.Ordinal))
                return best;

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
                        bool knownArtist = !IsGenericArtist(cleanArtist);
                        bool artistHit = IsArtistMatch(singer, cleanArtist);

                        // Never cross-match another artist's song when artist is known
                        if (knownArtist && !artistHit) continue;
                        if (!knownArtist && !exactTitleHit) continue;

                        int score = exactTitleHit ? 0 : 4;
                        if (knownArtist)
                            score += artistHit ? -10 : 12;

                        // Strict duration check against SMTC/Stage timeline when available
                        if (expectedDurSec > 15 && dur > 15)
                        {
                            double diff = Math.Abs(dur - expectedDurSec);
                            if (diff > 28) continue;
                            if (diff <= 6) score -= 5;
                            else if (diff > 16) score += 6;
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
                                if (!string.IsNullOrWhiteSpace(csong) && !IsTitleCompatible(csong, exactTitle, cleanTitle))
                                    return false;
                                string csinger = c.ContainsKey("singer") ? Convert.ToString(c["singer"]) : "";
                                if (!IsGenericArtist(cleanArtist) && !string.IsNullOrWhiteSpace(csinger)
                                    && !IsArtistMatch(csinger, cleanArtist) && !IsArtistMatch(csinger, it.Item3))
                                    return false;
                                if (expectedDurSec > 15 && c.ContainsKey("duration"))
                                {
                                    double cdur = Convert.ToDouble(c["duration"]) / 1000.0;
                                    if (cdur > 15 && Math.Abs(cdur - expectedDurSec) > 28) return false;
                                }
                                return true;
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
                                if (IsOfficialInstrumentalLyric(decoded))
                                    return new CachedLyrics { Source = "纯音乐", Format = "lrc", Content = "" };
                                if (!string.IsNullOrEmpty(decoded) && RxKrcHasLine.IsMatch(decoded))
                                {
                                    var cand = new CachedLyrics
                                    {
                                        Source = "酷狗逐字",
                                        Format = "krc",
                                        Content = decoded,
                                        Duration = it.Item4
                                    };
                                    var checkLines = ParseCachedLyricsReadOnly(cand, true);
                                    if (!IsLowQualityAiLyrics(cand, checkLines, exactTitle))
                                        return cand;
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
                                if (IsOfficialInstrumentalLyric(lrc))
                                    return new CachedLyrics { Source = "纯音乐", Format = "lrc", Content = "" };
                                if (RxLrcHasTime.IsMatch(lrc))
                                {
                                    var candLrc = new CachedLyrics
                                    {
                                        Source = "酷狗歌词",
                                        Format = "lrc",
                                        Content = lrc,
                                        Duration = it.Item4
                                    };
                                    var checkLines = ParseCachedLyricsReadOnly(candLrc, true);
                                    if (!IsLowQualityAiLyrics(candLrc, checkLines, exactTitle))
                                        return candLrc;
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
                    bool knownArtist = !IsGenericArtist(cleanArtist);
                    bool artistHit = IsArtistMatch(artistsJoined, cleanArtist);
                    if (knownArtist && !artistHit) continue;
                    if (!knownArtist && !exactHit) continue;

                    int sc = exactHit ? 0 : 4;
                    if (knownArtist)
                        sc += artistHit ? -10 : 12;

                    if (expectedDurSec > 15 && s.ContainsKey("dt"))
                    {
                        double durSec = Convert.ToDouble(s["dt"]) / 1000.0;
                        if (durSec > 15)
                        {
                            double diff = Math.Abs(durSec - expectedDurSec);
                            if (diff > 28) continue;
                            if (diff <= 6) sc -= 5;
                            else if (diff > 16) sc += 6;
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
                    if (lrcRoot.ContainsKey("nolyric") && lrcRoot["nolyric"] != null && Convert.ToBoolean(lrcRoot["nolyric"]))
                        return new CachedLyrics { Source = "纯音乐", Format = "lrc", Content = "" };
                    string lrc = "";
                    string tlrc = "";
                    string rlrc = "";
                    if (lrcRoot.ContainsKey("lrc") && lrcRoot["lrc"] is Dictionary<string, object>)
                    {
                        var ld = (Dictionary<string, object>)lrcRoot["lrc"];
                        if (ld.ContainsKey("lyric")) lrc = Convert.ToString(ld["lyric"]);
                    }
                    if (IsOfficialInstrumentalLyric(lrc))
                        return new CachedLyrics { Source = "纯音乐", Format = "lrc", Content = "" };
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
                    {
                        var candNe = new CachedLyrics { Source = "网易云歌词", Format = "lrc", Content = lrc, TranslationLrc = tlrc, RomajiLrc = rlrc, Duration = expectedDurSec };
                        var checkNe = ParseCachedLyricsReadOnly(candNe, true);
                        if (!IsLowQualityAiLyrics(candNe, checkNe, exactTitle))
                            return candNe;
                    }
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
                    if (!IsTitleCompatible(name, exactTitle, cleanTitle)) continue;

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
                    bool knownArtist = !IsGenericArtist(cleanArtist);
                    bool artistHit = IsArtistMatch(artistsJoined, cleanArtist);
                    if (knownArtist && !artistHit) continue;
                    if (!knownArtist && !exactHit) continue;

                    int sc = exactHit ? 0 : 4;
                    if (knownArtist)
                        sc += artistHit ? -10 : 12;

                    double durSec = s.ContainsKey("interval") ? Convert.ToDouble(s["interval"]) : 0.0;
                    if (expectedDurSec > 15 && durSec > 15)
                    {
                        double diff = Math.Abs(durSec - expectedDurSec);
                        if (diff > 28) continue;
                        if (diff <= 6) sc -= 5;
                        else if (diff > 16) sc += 6;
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
                    if (IsOfficialInstrumentalLyric(lrc))
                        return new CachedLyrics { Source = "纯音乐", Format = "lrc", Content = "" };
                    if (!string.IsNullOrWhiteSpace(lrc) && RxLrcHasTime.IsMatch(lrc))
                    {
                        var candQq = new CachedLyrics { Source = "QQ 音乐", Format = "lrc", Content = lrc, TranslationLrc = tlrc, Duration = entry.Item3 };
                        var checkQq = ParseCachedLyricsReadOnly(candQq, true);
                        if (!IsLowQualityAiLyrics(candQq, checkQq, exactTitle))
                            return candQq;
                    }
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
                if (!string.IsNullOrEmpty(lrclib) && Regex.IsMatch(lrclib, "\"instrumental\"\\s*:\\s*true", RegexOptions.IgnoreCase))
                    return new CachedLyrics { Source = "纯音乐", Format = "lrc", Content = "" };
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

        internal static bool IsLowQualityAiLyrics(CachedLyrics raw, List<LyricLine> parsed, string songTitle)
        {
            if (raw == null || string.IsNullOrWhiteSpace(raw.Content) || parsed == null || parsed.Count == 0)
                return false;

            string content = raw.Content;
            bool hasAiTag = content.IndexOf("天琴实验室", StringComparison.OrdinalIgnoreCase) >= 0
                || content.IndexOf("AI生成", StringComparison.OrdinalIgnoreCase) >= 0
                || content.IndexOf("AI识别", StringComparison.OrdinalIgnoreCase) >= 0;

            double maxDur = 0.0;
            int cjkLines = 0;
            for (int i = 0; i < parsed.Count; i++)
            {
                if (parsed[i].Duration > maxDur) maxDur = parsed[i].Duration;
                string lt = parsed[i].Text ?? "";
                for (int j = 0; j < lt.Length; j++)
                {
                    if (lt[j] >= '\u4e00' && lt[j] <= '\u9fff')
                    {
                        cjkLines++;
                        break;
                    }
                }
            }

            if (hasAiTag)
            {
                if (parsed.Count <= 6 && (raw.Duration >= 60.0 || raw.Duration <= 0.1))
                    return true;
                if (maxDur >= 22.0)
                    return true;
                bool titleHasCjk = false;
                string tt = songTitle ?? "";
                for (int k = 0; k < tt.Length; k++)
                {
                    if (tt[k] >= '\u4e00' && tt[k] <= '\u9fff')
                    {
                        titleHasCjk = true;
                        break;
                    }
                }
                if (titleHasCjk && parsed.Count <= 12 && cjkLines * 5 < parsed.Count)
                    return true;
            }

            if (raw.Duration >= 90.0 && parsed.Count <= 3 && maxDur >= 30.0)
                return true;

            return false;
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
    }
}
