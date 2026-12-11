using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace SnowLyricsApp
{
    public static class LyricCardExporter
    {
        private static System.Drawing.Color ParseHex(string hex, System.Drawing.Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            try
            {
                string s = hex.Trim().TrimStart('#');
                if (s.Length == 6)
                {
                    int r = Convert.ToInt32(s.Substring(0, 2), 16);
                    int g = Convert.ToInt32(s.Substring(2, 2), 16);
                    int b = Convert.ToInt32(s.Substring(4, 2), 16);
                    return System.Drawing.Color.FromArgb(255, r, g, b);
                }
                if (s.Length == 8)
                {
                    int a = Convert.ToInt32(s.Substring(0, 2), 16);
                    int r = Convert.ToInt32(s.Substring(2, 2), 16);
                    int g = Convert.ToInt32(s.Substring(4, 2), 16);
                    int b = Convert.ToInt32(s.Substring(6, 2), 16);
                    return System.Drawing.Color.FromArgb(a, r, g, b);
                }
            }
            catch { }
            return fallback;
        }

        private static System.Drawing.Color DarkMix(System.Drawing.Color c, double weight)
        {
            int r = (int)Math.Max(10, Math.Min(255, Math.Round(10 + c.R * weight)));
            int g = (int)Math.Max(14, Math.Min(255, Math.Round(14 + c.G * weight)));
            int b = (int)Math.Max(24, Math.Min(255, Math.Round(24 + c.B * weight)));
            return System.Drawing.Color.FromArgb(255, r, g, b);
        }

        private static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2f;
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Font TryCreateFont(string family, float size, FontStyle style)
        {
            string[] tries = new[]
            {
                string.IsNullOrWhiteSpace(family) ? "Microsoft YaHei UI" : family,
                "Microsoft YaHei UI",
                "Segoe UI"
            };
            for (int i = 0; i < tries.Length; i++)
            {
                try
                {
                    var f = new Font(tries[i], size, style, GraphicsUnit.Pixel);
                    if (f != null) return f;
                }
                catch { }
            }
            return new Font(FontFamily.GenericSansSerif, size, style, GraphicsUnit.Pixel);
        }

        public static string ExportQuoteCard(
            string baseDir,
            string mainLine,
            string translation,
            string title,
            string artist,
            byte[] coverBytes,
            string fontFamily,
            string accentHex,
            string endHex)
        {
            if (string.IsNullOrWhiteSpace(baseDir)) return "";
            string exportDir = Path.Combine(baseDir, "exports");
            Directory.CreateDirectory(exportDir);
            string outPath = Path.Combine(exportDir, "card_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");

            const int W = 1080;
            const int H = 560;
            var c1 = ParseHex(accentHex, System.Drawing.Color.FromArgb(110, 168, 255));
            var c2 = ParseHex(endHex, System.Drawing.Color.FromArgb(185, 147, 255));
            var bgTop = DarkMix(c1, 0.20);
            var bgBot = DarkMix(c2, 0.16);

            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(System.Drawing.Color.Transparent);

                var cardRect = new RectangleF(0, 0, W, H);
                using (var cardPath = CreateRoundedRectPath(cardRect, 34f))
                {
                    g.SetClip(cardPath);

                    using (var bgBrush = new LinearGradientBrush(new PointF(0, 0), new PointF(W, H), bgTop, bgBot))
                        g.FillRectangle(bgBrush, cardRect);

                    // Soft radial glow accent
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddEllipse(-120, -140, 680, 520);
                        using (var pgb = new PathGradientBrush(gp))
                        {
                            pgb.CenterColor = System.Drawing.Color.FromArgb(62, c1.R, c1.G, c1.B);
                            pgb.SurroundColors = new[] { System.Drawing.Color.FromArgb(0, c1.R, c1.G, c1.B) };
                            g.FillEllipse(pgb, -120, -140, 680, 520);
                        }
                    }

                    using (var gp2 = new GraphicsPath())
                    {
                        gp2.AddEllipse(W - 560, H - 380, 680, 480);
                        using (var pgb2 = new PathGradientBrush(gp2))
                        {
                            pgb2.CenterColor = System.Drawing.Color.FromArgb(52, c2.R, c2.G, c2.B);
                            pgb2.SurroundColors = new[] { System.Drawing.Color.FromArgb(0, c2.R, c2.G, c2.B) };
                            g.FillEllipse(pgb2, W - 560, H - 380, 680, 480);
                        }
                    }

                    Image coverImg = null;
                    if (coverBytes != null && coverBytes.Length > 0)
                    {
                        try
                        {
                            using (var ms = new MemoryStream(coverBytes))
                                coverImg = Image.FromStream(ms);
                        }
                        catch { coverImg = null; }
                    }

                    if (coverImg != null)
                    {
                        // Subtle large faded cover ambience on the right
                        var cm = new ColorMatrix();
                        cm.Matrix33 = 0.16f;
                        using (var ia = new ImageAttributes())
                        {
                            ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                            g.DrawImage(coverImg, new Rectangle(W - 460, 40, 460, 460), 0, 0, coverImg.Width, coverImg.Height, GraphicsUnit.Pixel, ia);
                        }
                        using (var fadeCover = new LinearGradientBrush(new PointF(W - 480, 0), new PointF(W - 120, 0),
                            System.Drawing.Color.FromArgb(245, bgBot.R, bgBot.G, bgBot.B),
                            System.Drawing.Color.FromArgb(0, bgBot.R, bgBot.G, bgBot.B)))
                        {
                            g.FillRectangle(fadeCover, W - 480, 0, 380, H);
                        }
                    }

                    float leftPad = 68f;
                    float topY = 58f;

                    // Top row: cover badge + song meta
                    float metaX = leftPad;
                    if (coverImg != null)
                    {
                        var covRect = new RectangleF(leftPad, topY, 84f, 84f);
                        using (var covPath = CreateRoundedRectPath(covRect, 16f))
                        {
                            var oldClip = g.Clip;
                            g.SetClip(covPath, CombineMode.Intersect);
                            g.DrawImage(coverImg, covRect);
                            g.Clip = oldClip;
                            using (var covBorder = new Pen(System.Drawing.Color.FromArgb(95, 255, 255, 255), 1.5f))
                                g.DrawPath(covBorder, covPath);
                        }
                        metaX = leftPad + 106f;
                    }

                    string songTitle = string.IsNullOrWhiteSpace(title) ? "SnowLyrics 桌面歌词" : title.Trim();
                    string songArtist = (artist ?? "").Trim();

                    using (var fTitle = TryCreateFont("Microsoft YaHei UI", 22f, FontStyle.Bold))
                    using (var fArtist = TryCreateFont("Microsoft YaHei UI", 17f, FontStyle.Regular))
                    using (var bTitle = new SolidBrush(System.Drawing.Color.FromArgb(236, 245, 255, 255)))
                    using (var bArtist = new SolidBrush(System.Drawing.Color.FromArgb(180, 210, 228, 252)))
                    {
                        float ty = coverImg != null ? (topY + 14f) : topY;
                        var sfMeta = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
                        g.DrawString(songTitle, fTitle, bTitle, new RectangleF(metaX, ty, W - metaX - 68f, 32f), sfMeta);
                        if (!string.IsNullOrEmpty(songArtist))
                            g.DrawString(songArtist, fArtist, bArtist, new RectangleF(metaX, ty + 34f, W - metaX - 68f, 26f), sfMeta);
                    }

                    // Quote decoration mark
                    using (var fQuote = TryCreateFont("Georgia", 72f, FontStyle.Bold))
                    using (var bQuote = new SolidBrush(System.Drawing.Color.FromArgb(46, c1.R, c1.G, c1.B)))
                        g.DrawString("“", fQuote, bQuote, leftPad - 8f, 162f);

                    // Main lyric text (adaptive font size by length)
                    string lyricMain = string.IsNullOrWhiteSpace(mainLine) ? "等待播放音乐..." : mainLine.Trim();
                    float mainPx = lyricMain.Length <= 14 ? 46f : (lyricMain.Length <= 26 ? 38f : 31f);
                    float contentY = 202f;
                    float contentW = W - leftPad * 2f;

                    var sfMain = new StringFormat
                    {
                        Alignment = StringAlignment.Near,
                        LineAlignment = StringAlignment.Near,
                        Trimming = StringTrimming.EllipsisWord
                    };

                    using (var fMain = TryCreateFont(fontFamily, mainPx, FontStyle.Bold))
                    using (var bShadow = new SolidBrush(System.Drawing.Color.FromArgb(90, 4, 8, 18)))
                    using (var bMain = new LinearGradientBrush(new PointF(leftPad, contentY), new PointF(leftPad + contentW, contentY + 140f),
                        System.Drawing.Color.FromArgb(255, 248, 252, 255),
                        System.Drawing.Color.FromArgb(255, Math.Min(255, c1.R + 90), Math.Min(255, c1.G + 90), Math.Min(255, c1.B + 90))))
                    {
                        var mainRect = new RectangleF(leftPad, contentY, contentW, 185f);
                        var shadowRect = new RectangleF(leftPad + 2f, contentY + 3f, contentW, 185f);
                        g.DrawString(lyricMain, fMain, bShadow, shadowRect, sfMain);
                        g.DrawString(lyricMain, fMain, bMain, mainRect, sfMain);

                        SizeF measured = g.MeasureString(lyricMain, fMain, (int)contentW, sfMain);
                        if (!string.IsNullOrWhiteSpace(translation))
                        {
                            float transY = Math.Min(410f, contentY + measured.Height + 18f);
                            using (var fTrans = TryCreateFont("Microsoft YaHei UI", 22f, FontStyle.Regular))
                            using (var bTrans = new SolidBrush(System.Drawing.Color.FromArgb(196, 224, 238, 255)))
                                g.DrawString(translation.Trim(), fTrans, bTrans, new RectangleF(leftPad, transY, contentW, 74f), sfMain);
                        }
                    }

                    // Bottom bar: hairline accent + watermark
                    using (var linePen = new Pen(System.Drawing.Color.FromArgb(55, 255, 255, 255), 1f))
                        g.DrawLine(linePen, leftPad, H - 68f, W - leftPad, H - 68f);

                    using (var accentDot = new SolidBrush(c1))
                        g.FillEllipse(accentDot, leftPad, H - 46f, 8f, 8f);

                    using (var fFoot = TryCreateFont("Microsoft YaHei UI", 14f, FontStyle.Regular))
                    using (var bFoot = new SolidBrush(System.Drawing.Color.FromArgb(145, 220, 235, 255)))
                    {
                        g.DrawString(DateTime.Now.ToString("yyyy.MM.dd"), fFoot, bFoot, leftPad + 18f, H - 51f);
                        var sfRight = new StringFormat { Alignment = StringAlignment.Far };
                        g.DrawString("SnowLyrics v" + SnowLyricsWindow.AppVersion, fFoot, bFoot, new RectangleF(leftPad, H - 51f, contentW, 24f), sfRight);
                    }

                    if (coverImg != null) coverImg.Dispose();

                    g.ResetClip();
                    using (var outerBorder = new Pen(System.Drawing.Color.FromArgb(56, 255, 255, 255), 1.5f))
                        g.DrawPath(outerBorder, cardPath);
                }

                bmp.Save(outPath, ImageFormat.Png);
            }
            return outPath;
        }
    }
}
