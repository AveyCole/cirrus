using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Cirrus
{
    public static class WeatherIcons
    {
        public static void DrawWeatherGlyph(Graphics g, int wmo, bool isDay, RectangleF rect, float opacity = 0.92f)
        {
            var oldSmooth = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float cx = rect.X + rect.Width * 0.5f;
            float cy = rect.Y + rect.Height * 0.5f;
            float s = Math.Min(rect.Width, rect.Height);
            float stroke = Math.Max(1.2f, s * 0.075f);
            int a = (int)(opacity * 255);

            Color white = Color.FromArgb(a, 255, 255, 255);
            Color warmSun = Color.FromArgb(a, 255, 224, 138);
            Color rainBlue = Color.FromArgb(a, 152, 214, 255);
            Color boltGold = Color.FromArgb(a, 255, 226, 128);

            WeatherSceneKind kind = WeatherCodeHelper.ToSceneKind(wmo, wmo == 2 ? 50 : (wmo == 3 ? 95 : 10));

            using (var pen = new Pen(white, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var sunPen = new Pen(warmSun, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var rainPen = new Pen(rainBlue, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var boltPen = new Pen(boltGold, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (kind == WeatherSceneKind.Clear)
                {
                    if (isDay)
                        DrawSun(g, sunPen, cx, cy, s * 0.23f, s * 0.38f);
                    else
                        DrawCrescentMoon(g, pen, cx, cy, s * 0.30f);
                }
                else if (kind == WeatherSceneKind.PartlyCloudy)
                {
                    if (isDay)
                        DrawSun(g, sunPen, cx - s * 0.14f, cy - s * 0.14f, s * 0.14f, s * 0.25f);
                    else
                        DrawCrescentMoon(g, pen, cx - s * 0.16f, cy - s * 0.14f, s * 0.19f);
                    DrawCloud(g, pen, cx + s * 0.05f, cy + s * 0.10f, s * 0.62f);
                }
                else if (kind == WeatherSceneKind.Cloudy || kind == WeatherSceneKind.Overcast)
                {
                    DrawCloud(g, pen, cx, cy + s * 0.04f, s * 0.72f);
                }
                else if (kind == WeatherSceneKind.Fog)
                {
                    DrawCloud(g, pen, cx, cy - s * 0.08f, s * 0.64f);
                    float y1 = cy + s * 0.22f;
                    float y2 = cy + s * 0.35f;
                    g.DrawLine(pen, cx - s * 0.28f, y1, cx + s * 0.28f, y1);
                    g.DrawLine(pen, cx - s * 0.20f, y2, cx + s * 0.22f, y2);
                }
                else if (kind == WeatherSceneKind.Drizzle || kind == WeatherSceneKind.Rain || kind == WeatherSceneKind.HeavyRain)
                {
                    DrawCloud(g, pen, cx, cy - s * 0.11f, s * 0.66f);
                    int drops = kind == WeatherSceneKind.Drizzle ? 2 : (kind == WeatherSceneKind.HeavyRain ? 4 : 3);
                    float span = s * 0.38f;
                    for (int i = 0; i < drops; i++)
                    {
                        float t = drops == 1 ? 0.5f : (float)i / (drops - 1);
                        float dx = cx - span * 0.5f + t * span;
                        float dy = cy + s * 0.18f + (i % 2) * s * 0.05f;
                        g.DrawLine(rainPen, dx, dy, dx - s * 0.06f, dy + s * 0.16f);
                    }
                }
                else if (kind == WeatherSceneKind.Snow || kind == WeatherSceneKind.HeavySnow)
                {
                    DrawCloud(g, pen, cx, cy - s * 0.11f, s * 0.66f);
                    using (var snowBr = new SolidBrush(Color.FromArgb(a, 232, 245, 255)))
                    {
                        float r = Math.Max(1.3f, s * 0.058f);
                        g.FillEllipse(snowBr, cx - s * 0.18f - r, cy + s * 0.24f - r, r * 2, r * 2);
                        g.FillEllipse(snowBr, cx - r, cy + s * 0.32f - r, r * 2, r * 2);
                        g.FillEllipse(snowBr, cx + s * 0.18f - r, cy + s * 0.24f - r, r * 2, r * 2);
                    }
                }
                else if (kind == WeatherSceneKind.Thunderstorm)
                {
                    DrawCloud(g, pen, cx, cy - s * 0.13f, s * 0.68f);
                    var bolt = new[]
                    {
                        new PointF(cx + s * 0.04f, cy + s * 0.10f),
                        new PointF(cx - s * 0.08f, cy + s * 0.25f),
                        new PointF(cx + s * 0.02f, cy + s * 0.25f),
                        new PointF(cx - s * 0.07f, cy + s * 0.42f)
                    };
                    g.DrawLines(boltPen, bolt);
                }
            }

            g.SmoothingMode = oldSmooth;
        }

        private static void DrawSun(Graphics g, Pen pen, float cx, float cy, float r, float rayOut)
        {
            g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
            float rayIn = r * 1.38f;
            for (int i = 0; i < 8; i++)
            {
                double ang = i * Math.PI / 4.0;
                float cos = (float)Math.Cos(ang);
                float sin = (float)Math.Sin(ang);
                g.DrawLine(pen, cx + cos * rayIn, cy + sin * rayIn, cx + cos * rayOut, cy + sin * rayOut);
            }
        }

        private static void DrawCrescentMoon(Graphics g, Pen pen, float cx, float cy, float r)
        {
            using (var path = new GraphicsPath())
            {
                path.AddArc(cx - r, cy - r, r * 2, r * 2, 42, 238);
                path.AddArc(cx - r * 0.55f, cy - r * 1.05f, r * 1.65f, r * 1.65f, 225, -150);
                g.DrawPath(pen, path);
            }
        }

        private static void DrawCloud(Graphics g, Pen pen, float cx, float cy, float w)
        {
            float h = w * 0.54f;
            float left = cx - w * 0.5f;
            float bottom = cy + h * 0.42f;

            using (var path = new GraphicsPath())
            {
                float rLeft = h * 0.38f;
                float rTop = h * 0.50f;
                float rRight = h * 0.34f;

                path.AddArc(left, bottom - rLeft * 2, rLeft * 2, rLeft * 2, 90, 175);
                path.AddArc(left + w * 0.20f, bottom - rTop * 2.15f, rTop * 2, rTop * 2, 195, 165);
                path.AddArc(left + w - rRight * 2, bottom - rRight * 2, rRight * 2, rRight * 2, 275, 175);
                path.CloseFigure();
                g.DrawPath(pen, path);
            }
        }

        public static void DrawPinIcon(Graphics g, float x, float y, float s, Color color)
        {
            using (var pen = new Pen(color, 1.4f) { LineJoin = LineJoin.Round })
            using (var path = new GraphicsPath())
            {
                float r = s * 0.34f;
                float cx = x + s * 0.5f;
                float cy = y + s * 0.38f;
                path.AddArc(cx - r, cy - r, r * 2, r * 2, 150, 240);
                path.AddLine(cx + r * 0.86f, cy + r * 0.5f, cx, y + s * 0.94f);
                path.AddLine(cx, y + s * 0.94f, cx - r * 0.86f, cy + r * 0.5f);
                g.DrawPath(pen, path);
                g.DrawEllipse(pen, cx - r * 0.35f, cy - r * 0.35f, r * 0.7f, r * 0.7f);
            }
        }

        public static void DrawLocateIcon(Graphics g, float x, float y, float s, Color color)
        {
            float cx = x + s * 0.5f;
            float cy = y + s * 0.5f;
            float r = s * 0.27f;
            using (var pen = new Pen(color, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                g.DrawLine(pen, cx, y + 1, cx, cy - r - 1.5f);
                g.DrawLine(pen, cx, cy + r + 1.5f, cx, y + s - 1);
                g.DrawLine(pen, x + 1, cy, cx - r - 1.5f, cy);
                g.DrawLine(pen, cx + r + 1.5f, cy, x + s - 1, cy);
            }
        }

        public static void DrawCompassArrow(Graphics g, float cx, float cy, float size, int deg, Color color)
        {
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(deg + 180f);
            using (var pen = new Pen(color, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLine(pen, 0, size * 0.45f, 0, -size * 0.45f);
                g.DrawLine(pen, -size * 0.28f, -size * 0.14f, 0, -size * 0.45f);
                g.DrawLine(pen, size * 0.28f, -size * 0.14f, 0, -size * 0.45f);
            }
            g.Restore(st);
        }
    }
}
