using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public sealed class ColorImage
{
    public int W, H;
    public byte[] R, G, B;

    public static ColorImage FromBitmap(Bitmap bmp)
    {
        ColorImage gi = new ColorImage();
        gi.W = bmp.Width; gi.H = bmp.Height;
        int n = gi.W * gi.H;
        gi.R = new byte[n]; gi.G = new byte[n]; gi.B = new byte[n];
        BitmapData bd = bmp.LockBits(new Rectangle(0, 0, gi.W, gi.H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            byte[] row = new byte[bd.Stride];
            for (int y = 0; y < gi.H; y++)
            {
                Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), row, 0, bd.Stride);
                int o = y * gi.W;
                for (int x = 0; x < gi.W; x++)
                {
                    gi.B[o + x] = row[x * 3];
                    gi.G[o + x] = row[x * 3 + 1];
                    gi.R[o + x] = row[x * 3 + 2];
                }
            }
        }
        finally { bmp.UnlockBits(bd); }
        return gi;
    }
}

public sealed class Tpl
{
    public string Name;
    public int W, H;
    public byte[] R, G, B;
    public bool ResolutionNative;

    private readonly object _smoothLock = new object();
    private Dictionary<int, Tpl> _smoothCache;

    public static Tpl Load(string path)
    {
        string resolved = TemplateResolution.ResolvePath(path);
        using (Bitmap bmp = new Bitmap(resolved))
        {
            ColorImage ci = ColorImage.FromBitmap(bmp);
            Tpl t = new Tpl();
            t.Name = System.IO.Path.GetFileNameWithoutExtension(path);
            t.W = ci.W; t.H = ci.H; t.R = ci.R; t.G = ci.G; t.B = ci.B;
            t.ResolutionNative = !string.Equals(resolved, path, StringComparison.OrdinalIgnoreCase);
            return t;
        }
    }

    public Tpl Scaled(double s)
    {
        int nw = (int)Math.Round(W * s), nh = (int)Math.Round(H * s);
        if (nw < 4 || nh < 4) return null;
        Tpl t = new Tpl();
        t.Name = Name; t.W = nw; t.H = nh;
        int n = nw * nh;
        t.R = new byte[n]; t.G = new byte[n]; t.B = new byte[n];
        for (int y = 0; y < nh; y++)
        {
            int sy = Math.Min(H - 1, (int)(y / s));
            for (int x = 0; x < nw; x++)
            {
                int sx = Math.Min(W - 1, (int)(x / s));
                int si = sy * W + sx, di = y * nw + x;
                t.R[di] = R[si]; t.G[di] = G[si]; t.B[di] = B[si];
            }
        }
        return t;
    }

    // 没有对应分辨率模板集时的高质量兜底缩放；正常路径不会调用。
    public Tpl ScaledSmooth(double s)
    {
        if (Math.Abs(s - 1.0) < 0.0001) return this;
        int key = (int)Math.Round(s * 1000.0);
        lock (_smoothLock)
        {
            if (_smoothCache != null)
            {
                Tpl cached;
                if (_smoothCache.TryGetValue(key, out cached)) return cached;
            }
        }

        int nw = Math.Max(3, (int)Math.Round(W * s));
        int nh = Math.Max(3, (int)Math.Round(H * s));
        Tpl result = null;
        using (Bitmap src = ToBitmap())
        using (Bitmap dst = new Bitmap(nw, nh, PixelFormat.Format24bppRgb))
        using (Graphics g = Graphics.FromImage(dst))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, nw, nh));
            ColorImage ci = ColorImage.FromBitmap(dst);
            result = new Tpl();
            result.Name = Name;
            result.W = ci.W;
            result.H = ci.H;
            result.R = ci.R;
            result.G = ci.G;
            result.B = ci.B;
        }

        lock (_smoothLock)
        {
            if (_smoothCache == null) _smoothCache = new Dictionary<int, Tpl>();
            Tpl existing;
            if (_smoothCache.TryGetValue(key, out existing)) return existing;
            _smoothCache[key] = result;
        }
        return result;
    }

    private Bitmap ToBitmap()
    {
        Bitmap bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb);
        BitmapData bd = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int stride = bd.Stride;
            byte[] row = new byte[stride];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    row[x * 3] = B[i];
                    row[x * 3 + 1] = G[i];
                    row[x * 3 + 2] = R[i];
                }
                Marshal.Copy(row, 0, new IntPtr(bd.Scan0.ToInt64() + (long)y * stride), stride);
            }
        }
        finally { bmp.UnlockBits(bd); }
        return bmp;
    }
}

public struct MatchHit
{
    public double Score;
    public int X, Y, W, H;
    public double Scale;
}

public static class Matcher
{
    private sealed class Sampled
    {
        public List<int> ox = new List<int>(), oy = new List<int>();
        public List<byte> tr = new List<byte>(), tg = new List<byte>(), tb = new List<byte>();
        public double mr, mg, mb, vr, vg, vb;
    }

    private static Sampled Sample(Tpl ts, int samp)
    {
        Sampled s = new Sampled();
        for (int y = 0; y < ts.H; y += samp)
        {
            for (int x = 0; x < ts.W; x += samp)
            {
                int i = y * ts.W + x;
                s.ox.Add(x); s.oy.Add(y);
                s.tr.Add(ts.R[i]); s.tg.Add(ts.G[i]); s.tb.Add(ts.B[i]);
            }
        }
        int n = s.tr.Count;
        if (n == 0) return s;
        double sr = 0, sg = 0, sb = 0;
        for (int i = 0; i < n; i++) { sr += s.tr[i]; sg += s.tg[i]; sb += s.tb[i]; }
        s.mr = sr / n; s.mg = sg / n; s.mb = sb / n;
        for (int i = 0; i < n; i++)
        {
            double dr = s.tr[i] - s.mr, dg = s.tg[i] - s.mg, db = s.tb[i] - s.mb;
            s.vr += dr * dr; s.vg += dg * dg; s.vb += db * db;
        }
        return s;
    }

    private static double ScoreAt(ColorImage screen, Sampled s, int x, int y)
    {
        int n = s.ox.Count;
        double sr = 0, sg = 0, sb = 0, qr = 0, qg = 0, qb = 0, dr = 0, dg = 0, db = 0;
        for (int i = 0; i < n; i++)
        {
            int idx = (y + s.oy[i]) * screen.W + (x + s.ox[i]);
            int r = screen.R[idx], g = screen.G[idx], b = screen.B[idx];
            sr += r; sg += g; sb += b;
            qr += r * r; qg += g * g; qb += b * b;
            dr += r * s.tr[i]; dg += g * s.tg[i]; db += b * s.tb[i];
        }
        double mr = sr / n, mg = sg / n, mb = sb / n;
        double vr = qr - n * mr * mr, vg = qg - n * mg * mg, vb = qb - n * mb * mb;
        double cov = (dr - n * mr * s.mr) + (dg - n * mg * s.mg) + (db - n * mb * s.mb);
        double denom = Math.Sqrt((vr + vg + vb) * (s.vr + s.vg + s.vb));
        if (denom < 1e-6) return -1;
        return cov / denom;
    }

    public static MatchHit Find(ColorImage screen, Tpl tpl, Rectangle region, double[] scales, int coarseStep, int samp)
    {
        MatchHit best = new MatchHit();
        best.Score = -2;
        TemplateResolution.SyncIfNeeded();
        Rectangle reg = Rectangle.Intersect(region, new Rectangle(0, 0, screen.W, screen.H));
        if (reg.Width <= 0 || reg.Height <= 0) return best;
        double uiFactor = UiGeometry.Factor;
        bool adaptive = Math.Abs(uiFactor - 1.0) > 0.0001;

        foreach (double s in scales)
        {
            // 模板集按分辨率文件夹管理时，模板本身已是目标像素尺寸：按原基准尺度搜索，
            // 但返回值要乘上界面倍率供横向/纵向偏移使用。
            // 只有找不到对应模板集、回退到基准模板时，才在匹配前做平滑放大。
            bool scaleTemplateNow = adaptive && !tpl.ResolutionNative;
            double searchScale = scaleTemplateNow ? s * uiFactor : s;
            Tpl ts = scaleTemplateNow ? tpl.ScaledSmooth(searchScale) : tpl.Scaled(searchScale);
            if (ts == null) continue;
            if (ts.W > reg.Width || ts.H > reg.Height) continue;
            Sampled smp = Sample(ts, samp);
            if (smp.ox.Count < 8 || (smp.vr + smp.vg + smp.vb) < 1e-6) continue;

            int step = Math.Max(1, coarseStep);
            double bestScore = -2; int bx = 0, by = 0;
            for (int y = reg.Top; y <= reg.Bottom - ts.H; y += step)
            {
                for (int x = reg.Left; x <= reg.Right - ts.W; x += step)
                {
                    double sc = ScoreAt(screen, smp, x, y);
                    if (sc > bestScore) { bestScore = sc; bx = x; by = y; }
                }
            }
            // 局部细化
            if (bestScore > -1)
            {
                int x0 = Math.Max(reg.Left, bx - step), x1 = Math.Min(reg.Right - ts.W, bx + step);
                int y0 = Math.Max(reg.Top, by - step), y1 = Math.Min(reg.Bottom - ts.H, by + step);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        double sc = ScoreAt(screen, smp, x, y);
                        if (sc > bestScore) { bestScore = sc; bx = x; by = y; }
                    }
            }
            if (bestScore > best.Score)
            {
                best.Score = bestScore; best.X = bx; best.Y = by; best.W = ts.W; best.H = ts.H;
                best.Scale = adaptive ? s * uiFactor : s;
            }
        }
        return best;
    }

    public static MatchHit FindAt(ColorImage screen, Tpl tpl, Rectangle region, double scale, int coarseStep, int samp)
    {
        return Find(screen, tpl, region, new double[] { scale }, coarseStep, samp);
    }

    public static MatchHit FindBest(ColorImage screen, Tpl tpl, Rectangle region, double[] scales, int coarseStep, int samp, double minScore)
    {
        MatchHit h = Find(screen, tpl, region, scales, coarseStep, samp);
        return h;
    }
}
