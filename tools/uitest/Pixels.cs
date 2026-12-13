using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace UiTest
{
    // Two captures of the same screen: how far apart they are and how sharp each is
    static class Pixels
    {
        // mean absolute difference per channel (0–255); sharpness as the mean luminance step between neighbouring pixels
        public static (double diff, double sharpA, double sharpB) Compare(string a, string b)
        {
            var la = Luma(a, out var ra); var lb = Luma(b, out var rb);
            int w = Math.Min(ra.Width, rb.Width), h = Math.Min(ra.Height, rb.Height);
            double diff = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    diff += Math.Abs(la[y * ra.Width + x] - lb[y * rb.Width + x]);
            return (diff / Math.Max(1, w * h), Sharpness(la, ra.Width, w, h), Sharpness(lb, rb.Width, w, h));
        }

        static double Sharpness(float[] l, int stride, int w, int h)
        {
            double s = 0;
            for (int y = 0; y < h - 1; y++)
                for (int x = 0; x < w - 1; x++)
                {
                    float c = l[y * stride + x];
                    s += Math.Abs(l[y * stride + x + 1] - c) + Math.Abs(l[(y + 1) * stride + x] - c);
                }
            return s / Math.Max(1, (w - 1) * (h - 1));
        }

        static float[] Luma(string file, out Size size)
        {
            using (var bmp = new Bitmap(file))
            {
                size = bmp.Size;
                var data = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var raw = new byte[data.Stride * bmp.Height];
                    Marshal.Copy(data.Scan0, raw, 0, raw.Length);
                    var l = new float[bmp.Width * bmp.Height];
                    for (int y = 0; y < bmp.Height; y++)
                        for (int x = 0; x < bmp.Width; x++)
                        {
                            int i = y * data.Stride + x * 4;
                            l[y * bmp.Width + x] = .0722f * raw[i] + .7152f * raw[i + 1] + .2126f * raw[i + 2];
                        }
                    return l;
                }
                finally { bmp.UnlockBits(data); }
            }
        }
    }
}
