using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace ServiceChecker
{
    partial class MainForm
    {
        string Ms(double? v)
        {
            return v.HasValue ? ((int)Math.Round(v.Value)).ToString(CultureInfo.InvariantCulture) + " мс" : "—";
        }

        // ------------------------------------------------------------------
        // Брендовые иконки сервисов
        // ------------------------------------------------------------------

        void DrawBrandIcon(Graphics g, string id, RectangleF r)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            Color bg;
            switch (id)
            {
                case "youtube": case "ytimg": bg = Color.FromArgb(255, 59, 48); break;
                case "discord": case "discord-api": bg = Color.FromArgb(88, 101, 242); break;
                case "facebook": bg = Color.FromArgb(24, 119, 242); break;
                case "x": bg = Color.FromArgb(24, 26, 32); break;
                case "linkedin": bg = Color.FromArgb(10, 102, 194); break;
                case "signal": bg = Color.FromArgb(58, 118, 240); break;
                case "telegram": bg = Color.FromArgb(42, 171, 238); break;
                case "whatsapp": bg = Color.FromArgb(37, 211, 102); break;
                case "viber": bg = Color.FromArgb(115, 96, 242); break;
                case "soundcloud": bg = Color.FromArgb(255, 85, 0); break;
                case "twitch": bg = Color.FromArgb(145, 70, 255); break;
                case "roblox": bg = Color.FromArgb(42, 46, 57); break;
                case "proton": bg = Color.FromArgb(109, 74, 255); break;
                case "google": bg = Color.FromArgb(42, 46, 58); break;
                case "example": bg = Color.FromArgb(42, 46, 58); break;
                default:
                    Color[] palette = {
                        Color.FromArgb(58, 118, 240), Color.FromArgb(88, 101, 242),
                        Color.FromArgb(255, 85, 0), Color.FromArgb(37, 180, 120),
                        Color.FromArgb(193, 53, 132), Color.FromArgb(109, 74, 255)
                    };
                    int h = 0;
                    foreach (char ch in id.ToLowerInvariant()) h = (h * 31 + ch) & 0x7FFFFFFF;
                    bg = palette[h % palette.Length];
                    break;
            }

            // Иконка сервиса — скруглённый квадрат (радиус пропорционален размеру).
            float iconRadius = r.Width * 0.3f;
            if (id == "instagram")
            {
                RectangleF ib = new RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4);
                using (var lgb = new LinearGradientBrush(ib, Color.FromArgb(254, 218, 117), Color.FromArgb(98, 40, 215), 55f))
                {
                    var blend = new ColorBlend();
                    blend.Colors = new Color[] { Color.FromArgb(254, 218, 117), Color.FromArgb(214, 41, 118), Color.FromArgb(98, 40, 215) };
                    blend.Positions = new float[] { 0f, 0.5f, 1f };
                    lgb.InterpolationColors = blend;
                    using (GraphicsPath path = RoundRect(r, iconRadius)) g.FillPath(lgb, path);
                }
            }
            else
            {
                using (var b = new SolidBrush(bg))
                using (GraphicsPath path = RoundRect(r, iconRadius)) g.FillPath(b, path);
            }
            if (id == "x")
            {
                using (var p = new Pen(Color.FromArgb(62, 68, 84), 1f))
                using (GraphicsPath path = RoundRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), iconRadius - 0.5f))
                    g.DrawPath(p, path);
            }

            Color w = Color.White;
            switch (id)
            {
                case "youtube":
                case "ytimg":
                    using (GraphicsPath path = RoundRect(new RectangleF(cx - 9, cy - 6.5f, 18, 13), 3.5f))
                    using (var b = new SolidBrush(w)) g.FillPath(b, path);
                    using (var b = new SolidBrush(bg))
                    {
                        PointF[] tri = { new PointF(cx - 2.6f, cy - 3.3f), new PointF(cx + 4.1f, cy), new PointF(cx - 2.6f, cy + 3.3f) };
                        g.FillPolygon(b, tri);
                    }
                    break;

                case "discord":
                case "discord-api":
                    using (GraphicsPath path = RoundRect(new RectangleF(cx - 9, cy - 6.5f, 18, 12.5f), 4.6f))
                    using (var b = new SolidBrush(w)) g.FillPath(b, path);
                    using (var b = new SolidBrush(w))
                    {
                        g.FillPolygon(b, new[] { new PointF(cx - 9.4f, cy + 1.5f), new PointF(cx - 5.2f, cy + 1.5f), new PointF(cx - 7.4f, cy + 6.4f) });
                        g.FillPolygon(b, new[] { new PointF(cx + 9.4f, cy + 1.5f), new PointF(cx + 5.2f, cy + 1.5f), new PointF(cx + 7.4f, cy + 6.4f) });
                    }
                    using (var b = new SolidBrush(bg))
                    {
                        g.FillEllipse(b, cx - 5.3f, cy - 3.3f, 3.4f, 3.4f);
                        g.FillEllipse(b, cx + 1.9f, cy - 3.3f, 3.4f, 3.4f);
                    }
                    break;

                case "instagram":
                    using (var p = new Pen(w, 1.8f))
                    {
                        using (GraphicsPath path = RoundRect(new RectangleF(cx - 7.5f, cy - 7.5f, 15, 15), 4.4f)) g.DrawPath(p, path);
                        g.DrawEllipse(p, cx - 3.6f, cy - 3.6f, 7.2f, 7.2f);
                    }
                    using (var b = new SolidBrush(w)) g.FillEllipse(b, cx + 3.2f, cy - 6.3f, 2.2f, 2.2f);
                    break;

                case "facebook":
                    DrawStr(g, "f", F(24, false, true), w, new RectangleF(cx - 12, cy - 13, 24, 26), StringAlignment.Center, StringAlignment.Center);
                    break;

                case "x":
                    using (var p = new Pen(w, 2.3f))
                    {
                        p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                        g.DrawLine(p, cx - 5.4f, cy - 5.6f, cx + 5.4f, cy + 5.6f);
                        g.DrawLine(p, cx + 5.4f, cy - 5.6f, cx - 5.4f, cy + 5.6f);
                    }
                    break;

                case "linkedin":
                    DrawStr(g, "in", F(15.5f, false, true), w, r, StringAlignment.Center, StringAlignment.Center);
                    break;

                case "signal":
                    using (var p = new Pen(w, 1.9f))
                    {
                        using (GraphicsPath path = RoundRect(new RectangleF(cx - 8, cy - 7.6f, 16, 12.4f), 4.6f)) g.DrawPath(p, path);
                    }
                    using (var b = new SolidBrush(w))
                        g.FillPolygon(b, new[] { new PointF(cx - 5.6f, cy + 3.6f), new PointF(cx - 5.6f, cy + 8.2f), new PointF(cx - 1.2f, cy + 4.4f) });
                    break;

                case "telegram":
                    using (var b = new SolidBrush(w))
                        g.FillPolygon(b, new[] {
                            new PointF(cx - 8.6f, cy - 0.4f), new PointF(cx + 8.8f, cy - 6.7f),
                            new PointF(cx + 3.4f, cy + 7.2f), new PointF(cx - 0.6f, cy + 2.1f)
                        });
                    using (var p = new Pen(bg, 1.5f)) g.DrawLine(p, cx - 0.4f, cy + 2.2f, cx + 3.2f, cy - 1.8f);
                    break;

                case "whatsapp":
                    using (var p = new Pen(w, 1.9f))
                    {
                        using (GraphicsPath path = RoundRect(new RectangleF(cx - 8, cy - 8, 16, 13), 5f)) g.DrawPath(p, path);
                    }
                    using (var b = new SolidBrush(w))
                        g.FillPolygon(b, new[] { new PointF(cx - 5.6f, cy + 4.2f), new PointF(cx - 5.6f, cy + 8.6f), new PointF(cx - 1.2f, cy + 4.6f) });
                    DrawStr(g, "\uE717", IconFont(8.5f), w, new RectangleF(cx - 9, cy - 8, 18, 14), StringAlignment.Center, StringAlignment.Center);
                    break;

                case "viber":
                    DrawStr(g, "\uE717", IconFont(13), w, r, StringAlignment.Center, StringAlignment.Center);
                    break;

                case "soundcloud":
                    using (var b = new SolidBrush(w))
                    {
                        g.FillEllipse(b, cx - 9.2f, cy - 0.5f, 8.4f, 8.4f);
                        g.FillEllipse(b, cx - 5.2f, cy - 4.4f, 10.5f, 12f);
                        g.FillEllipse(b, cx - 0.4f, cy - 6.8f, 9.8f, 14.4f);
                        g.FillRectangle(b, cx - 6.2f, cy + 3.6f, 14.2f, 4.4f);
                    }
                    using (var b = new SolidBrush(bg)) g.FillRectangle(b, cx - 8.6f, cy + 3.6f, 2.2f, 4.4f);
                    break;

                case "twitch":
                    using (var b = new SolidBrush(w))
                        g.FillPolygon(b, new[] {
                            new PointF(cx - 8f, cy - 8f), new PointF(cx + 8f, cy - 8f), new PointF(cx + 8f, cy + 2.4f),
                            new PointF(cx + 3.2f, cy + 2.4f), new PointF(cx - 0.4f, cy + 6.6f), new PointF(cx - 0.4f, cy + 2.8f),
                            new PointF(cx - 8f, cy + 2.8f)
                        });
                    using (var p = new Pen(bg, 1.8f))
                    {
                        g.DrawLine(p, cx - 2.5f, cy - 4.4f, cx - 2.5f, cy - 0.2f);
                        g.DrawLine(p, cx + 2.5f, cy - 4.4f, cx + 2.5f, cy - 0.2f);
                    }
                    break;

                case "roblox":
                    {
                        GraphicsState gs = g.Save();
                        g.TranslateTransform(cx, cy);
                        g.RotateTransform(-12f);
                        using (GraphicsPath path = RoundRect(new RectangleF(-7.5f, -7.5f, 15, 15), 2f))
                        using (var b = new SolidBrush(w)) g.FillPath(b, path);
                        using (var b = new SolidBrush(bg)) g.FillRectangle(b, -2.6f, -2.6f, 5.2f, 5.2f);
                        g.Restore(gs);
                    }
                    break;

                case "proton":
                    using (var b = new SolidBrush(w))
                        g.FillPolygon(b, new[] {
                            new PointF(cx, cy - 8f), new PointF(cx + 7.4f, cy - 4.6f), new PointF(cx + 7.4f, cy + 1.4f),
                            new PointF(cx, cy + 8.4f), new PointF(cx - 7.4f, cy + 1.4f), new PointF(cx - 7.4f, cy - 4.6f)
                        });
                    using (var p = new Pen(bg, 1.8f)) g.DrawLine(p, cx, cy - 4.4f, cx, cy + 4.4f);
                    break;

                default:
                    string letter = "?";
                    if (!string.IsNullOrEmpty(id)) letter = id.Substring(0, 1).ToUpperInvariant();
                    DrawStr(g, letter, F(17, false, true), Color.FromArgb(223, 228, 238), r, StringAlignment.Center, StringAlignment.Center);
                    break;
            }
        }
    }
}
