using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class MakeIcon
{
    private static void Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "Cirrus.ico";
        int[] sizes = { 16, 32, 48, 64, 128, 256 };
        byte[][] pngs = new byte[sizes.Length][];

        for (int i = 0; i < sizes.Length; i++)
        {
            using (var bmp = RenderIcon(sizes[i]))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                pngs[i] = ms.ToArray();
            }
        }

        using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)sizes.Length);

            int offset = 6 + sizes.Length * 16;
            for (int i = 0; i < sizes.Length; i++)
            {
                bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);
                bw.Write((ushort)32);
                bw.Write(pngs[i].Length);
                bw.Write(offset);
                offset += pngs[i].Length;
            }
            for (int i = 0; i < sizes.Length; i++)
                bw.Write(pngs[i]);
        }
    }

    private static Bitmap RenderIcon(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            float pad = size * 0.06f;
            float r = size * 0.24f;
            var rc = new RectangleF(pad, pad, size - pad * 2, size - pad * 2);

            using (var bgPath = Rounded(rc, r))
            using (var skyGrad = new LinearGradientBrush(rc, Color.FromArgb(255, 24, 92, 182), Color.FromArgb(255, 118, 178, 228), LinearGradientMode.Vertical))
            {
                g.FillPath(skyGrad, bgPath);
            }

            float sunR = size * 0.19f;
            float sunX = size * 0.58f;
            float sunY = size * 0.36f;
            using (var sunPath = new GraphicsPath())
            {
                sunPath.AddEllipse(sunX - sunR * 1.6f, sunY - sunR * 1.6f, sunR * 3.2f, sunR * 3.2f);
                using (var pgb = new PathGradientBrush(sunPath))
                {
                    pgb.CenterColor = Color.FromArgb(230, 255, 226, 138);
                    pgb.SurroundColors = new[] { Color.FromArgb(0, 255, 210, 110) };
                    g.FillPath(pgb, sunPath);
                }
            }
            using (var sunBr = new SolidBrush(Color.FromArgb(255, 255, 226, 128)))
                g.FillEllipse(sunBr, sunX - sunR, sunY - sunR, sunR * 2, sunR * 2);

            using (var cBr = new SolidBrush(Color.FromArgb(245, 252, 254, 255)))
            {
                float cy = size * 0.58f;
                g.FillEllipse(cBr, size * 0.18f, cy - size * 0.08f, size * 0.28f, size * 0.28f);
                g.FillEllipse(cBr, size * 0.31f, cy - size * 0.18f, size * 0.36f, size * 0.36f);
                g.FillEllipse(cBr, size * 0.54f, cy - size * 0.06f, size * 0.26f, size * 0.26f);
                g.FillRectangle(cBr, size * 0.30f, cy + size * 0.04f, size * 0.38f, size * 0.16f);
            }
        }
        return bmp;
    }

    private static GraphicsPath Rounded(RectangleF rc, float r)
    {
        float d = r * 2f;
        var p = new GraphicsPath();
        p.AddArc(rc.X, rc.Y, d, d, 180, 90);
        p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
        p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90);
        p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
