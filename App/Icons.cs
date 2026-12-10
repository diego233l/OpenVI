using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace OpenVI
{
    // Iconos propios dibujados en tiempo de ejecución (sin recursos de terceros).
    public static class Icons
    {
        public static readonly string[] Kinds = { "folder", "archive", "texture", "model", "text", "audio", "map", "script", "file", "image", "root" };
        public static ImageList Small, Large;

        public static string KindOf(string ext, bool dir)
        {
            if (dir) return "folder";
            switch (ext)
            {
                case "rpf": return "archive";
                case "ytd": case "ztd": case "dds": case "ttpf": return "texture";
                case "png": case "jpg": case "jpeg": case "bmp": return "image";
                case "ydr": case "ydd": case "yft": case "zdr": case "zdd": case "zft": case "zbdr": case "zbdd": case "zbft": case "zvert": return "model";
                case "meta": case "xml": case "dat": case "txt": case "ini": case "cfg": case "lua": case "gxt2": case "rbf": return "text";
                case "awc": case "rel": case "riff": return "audio";
                case "ymap": case "ytyp": case "ybn": case "ynv": case "zmf": case "zbn": case "zbd": case "zpd": case "zbs": case "zsd": case "zmt": return "map";
                case "ysc": case "zsc": case "psin": case "zcs": return "script";
            }
            return "file";
        }

        public static void Init()
        {
            Small = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(16, 16) };
            Large = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(48, 48) };
            foreach (var k in Kinds) { Small.Images.Add(k, Draw(k, 16)); Large.Images.Add(k, Draw(k, 48)); }
        }

        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }

        static void Doc(Graphics g, float s, Color band)
        {
            var body = new RectangleF(s * 0.18f, s * 0.06f, s * 0.64f, s * 0.88f);
            using (var p = Round(body, s * 0.06f)) { g.FillPath(Brushes.White, p); using var pen = new Pen(Color.FromArgb(120, 120, 120), Math.Max(1, s / 24f)); g.DrawPath(pen, p); }
            using var b = new SolidBrush(band); g.FillRectangle(b, body.X, body.Bottom - s * 0.26f, body.Width, s * 0.2f);
        }

        public static Bitmap Draw(string kind, int s)
        {
            var bmp = new Bitmap(s, s);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float u = s / 16f;
            switch (kind)
            {
                case "folder":
                case "root":
                    {
                        using var back = new SolidBrush(Color.FromArgb(214, 160, 30)); using var front = new SolidBrush(Color.FromArgb(246, 196, 66));
                        using (var p = Round(new RectangleF(1 * u, 3 * u, 6 * u, 3 * u), u)) g.FillPath(back, p);
                        using (var p = Round(new RectangleF(1 * u, 4.5f * u, 14 * u, 9.5f * u), u)) g.FillPath(back, p);
                        using (var p = Round(new RectangleF(1 * u, 6 * u, 14 * u, 8 * u), u)) g.FillPath(front, p);
                        if (kind == "root") { using var b = new SolidBrush(Color.FromArgb(226, 69, 125)); g.FillEllipse(b, 9 * u, 8 * u, 5 * u, 5 * u); }
                        break;
                    }
                case "archive":
                    {
                        using var b = new SolidBrush(Color.FromArgb(32, 54, 92)); using var lid = new SolidBrush(Color.FromArgb(226, 69, 125));
                        using (var p = Round(new RectangleF(1.5f * u, 2 * u, 13 * u, 12 * u), 1.5f * u)) g.FillPath(b, p);
                        g.FillRectangle(lid, 1.5f * u, 5 * u, 13 * u, 2 * u);
                        if (s >= 32) using (var f = new Font("Segoe UI", 4.2f * u, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("RPF", f, Brushes.White, new RectangleF(1.5f * u, 7.5f * u, 13 * u, 6 * u), new StringFormat { Alignment = StringAlignment.Center });
                        else g.FillRectangle(Brushes.White, 6.5f * u, 9 * u, 3 * u, 3 * u);
                        break;
                    }
                case "texture":
                case "image":
                    {
                        var r = new RectangleF(1.5f * u, 2.5f * u, 13 * u, 11 * u);
                        using (var p = Round(r, 1.5f * u)) { using var lg = new LinearGradientBrush(r, Color.FromArgb(255, 140, 90), Color.FromArgb(226, 69, 125), 90f); g.FillPath(lg, p); }
                        using var sun = new SolidBrush(Color.FromArgb(255, 226, 140)); g.FillEllipse(sun, 9 * u, 4 * u, 3.5f * u, 3.5f * u);
                        using var hill = new SolidBrush(Color.FromArgb(40, 30, 70));
                        g.FillPolygon(hill, new[] { new PointF(1.5f * u, 13.5f * u), new PointF(6 * u, 7.5f * u), new PointF(9 * u, 11 * u), new PointF(11 * u, 9 * u), new PointF(14.5f * u, 13.5f * u) });
                        if (kind == "texture") { using var pen = new Pen(Color.White, Math.Max(1, u * 0.8f)); g.DrawRectangle(pen, 1.5f * u, 2.5f * u, 13 * u, 11 * u); }
                        break;
                    }
                case "model":
                    {
                        PointF P(float x, float y) => new PointF(x * u, y * u);
                        using var top = new SolidBrush(Color.FromArgb(120, 180, 240)); using var left = new SolidBrush(Color.FromArgb(50, 110, 190)); using var right = new SolidBrush(Color.FromArgb(30, 80, 150));
                        g.FillPolygon(top, new[] { P(8, 1.5f), P(14.5f, 4.8f), P(8, 8), P(1.5f, 4.8f) });
                        g.FillPolygon(left, new[] { P(1.5f, 4.8f), P(8, 8), P(8, 14.8f), P(1.5f, 11.5f) });
                        g.FillPolygon(right, new[] { P(8, 8), P(14.5f, 4.8f), P(14.5f, 11.5f), P(8, 14.8f) });
                        break;
                    }
                case "text":
                    {
                        Doc(g, s, Color.FromArgb(47, 143, 107));
                        using var pen = new Pen(Color.FromArgb(150, 150, 150), Math.Max(1, u * 0.7f));
                        for (int i = 0; i < 3; i++) g.DrawLine(pen, 5 * u, (4 + i * 2) * u, 11 * u, (4 + i * 2) * u);
                        break;
                    }
                case "audio":
                    {
                        Doc(g, s, Color.FromArgb(122, 90, 58));
                        using var b = new SolidBrush(Color.FromArgb(60, 60, 60));
                        g.FillEllipse(b, 5 * u, 7.5f * u, 3 * u, 2.5f * u); g.FillRectangle(b, 7.2f * u, 3 * u, 1 * u, 5.5f * u); g.FillRectangle(b, 7.2f * u, 3 * u, 3.5f * u, 1 * u);
                        break;
                    }
                case "map": Doc(g, s, Color.FromArgb(108, 79, 156)); break;
                case "script": Doc(g, s, Color.FromArgb(196, 106, 29)); break;
                default: Doc(g, s, Color.FromArgb(140, 146, 150)); break;
            }
            return bmp;
        }

        public static Icon AppIcon()
        {
            var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var lg = new LinearGradientBrush(new Rectangle(0, 0, 32, 32), Color.FromArgb(255, 140, 90), Color.FromArgb(226, 69, 125), 45f);
                using (var p = Round(new RectangleF(1, 1, 30, 30), 6)) g.FillPath(lg, p);
                using var f = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
                g.DrawString("VI", f, Brushes.White, new RectangleF(0, 4, 32, 26), new StringFormat { Alignment = StringAlignment.Center });
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
    }
}
