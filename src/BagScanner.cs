using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public sealed class BagTile
{
    public int Row, Col;
    public int IconX, IconY;       // 图标左上角（客户区坐标）
    public string Sprite;
    public string Category;        // equipment / accessory / material / other
    public string ItemType;        // SWORD / AMULET / MATERIAL ...
    public string Grade;           // COM..COS (猜测)
    public double Score;
    public double GradeDistance;
    public int SampleCount;
    public bool Locked;            // 背包格是否显示锁图标
}

// 背包格子识别：锚点=背包页签；行由等级文字检出；图标匹配物品精灵；品质由格子底色中值判定
public sealed class WarehouseSlotInfo
{
    public int Row, Col;
    public int IconX, IconY;
    public string Sprite = "";
    public string Category = "";
    public string Grade = "";
    public double IconScore;
    public bool Locked;
}

public static class BagScanner
{
    private sealed class SpriteRef
    {
        public string Name;
        public string Category;
        public string ItemType;
        public byte[] R32, G32, B32, A32;   // 32x32
    }

    private static List<SpriteRef> _sprites;
    private static string _dataDir;
    private static string _tplDir;
    private static Tpl _lockTpl;
    private static bool _lockTplTried;

    private static readonly string[] GradeCodes = { "COM", "UNC", "RAR", "LEG", "IMM", "ARC", "BEY", "CEL", "DIV", "COS" };
    // 网站品质色（用于色相/饱和度分类）
    private static readonly double[][] GradeHsv =
    {
        new double[]{ 0, 0.00, 0.49 },   // COM  灰
        new double[]{ 97, 0.72, 0.40 },  // UNC  绿（实测）
        new double[]{212, 0.72, 0.45 },  // RAR  蓝（实测）
        new double[]{ 27, 0.97, 0.75 },  // LEG  橙（实测）
        new double[]{ 0, 0.61, 0.84 },   // IMM  红
        new double[]{267, 0.82, 0.84 },  // ARC  紫（实测）
        new double[]{340, 0.65, 0.92 },  // BEY  粉
        new double[]{192, 0.31, 0.92 },  // CEL  浅蓝
        new double[]{ 47, 0.21, 0.95 },  // DIV  浅金
        new double[]{196, 0.81, 0.75 },  // COS  青
    };

    public static void ResetTemplateCaches()
    {
        _lockTpl = null;
        _lockTplTried = false;
    }

    public static void Init(string baseDir, string tplDir)
    {
        _dataDir = Path.Combine(baseDir, "data");
        _tplDir = tplDir;
        TemplateResolution.SetBaseDir(tplDir);
        RecognitionFixes.Init(baseDir);
        if (_sprites != null) return;
        _sprites = new List<SpriteRef>();
        string iconDir = Path.Combine(_dataDir, "icons");
        if (!Directory.Exists(iconDir)) return;
        foreach (string f in Directory.GetFiles(iconDir, "*.png"))
        {
            string nm = Path.GetFileNameWithoutExtension(f);
            if (IsUiSprite(nm)) continue;
            try
            {
                using (Bitmap bmp = new Bitmap(f))
                {
                    int w = bmp.Width, h = bmp.Height;
                    BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    byte[] buf = new byte[bd.Stride * h];
                    Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                    bmp.UnlockBits(bd);
                    SpriteRef sr = new SpriteRef();
                    sr.Name = nm;
                    sr.A32 = new byte[32 * 32]; sr.R32 = new byte[32 * 32]; sr.G32 = new byte[32 * 32]; sr.B32 = new byte[32 * 32];
                    for (int y = 0; y < 32; y++)
                        for (int x = 0; x < 32; x++)
                        {
                            int sx = x * w / 32, sy = y * h / 32;
                            int i = sy * bd.Stride + sx * 4;
                            int o = y * 32 + x;
                            sr.B32[o] = buf[i]; sr.G32[o] = buf[i + 1]; sr.R32[o] = buf[i + 2]; sr.A32[o] = buf[i + 3];
                        }
                    sr.Category = CategoryOfSprite(nm);
                    sr.ItemType = TypeOfSprite(nm);
                    if (sr.Category != "other") _sprites.Add(sr);
                }
            }
            catch { }
        }
    }

    private static bool IsUiSprite(string nm)
    {
        string[] ui = { "Ui", "BG", "ItemSlot", "GradeBg", "DetailedStats", "DivideLine", "Tooltip", "Slot", "Button", "TextImage", "TradeShip", "Icon", "EnhanceSlot", "StashSorting", "TabButton", "Chaotic" };
        foreach (string p in ui) if (nm.StartsWith(p)) return true;
        return false;
    }

    private static string CategoryOfSprite(string nm)
    {
        if (nm.StartsWith("RELIQUARY_")) return "reliquary";
        if (nm.StartsWith("RELIC_")) return "relic";
        if (nm == "Item_161001" || nm == "Item_162001") return "contaminated"; // 被污染的圣物匣/圣物：按材料规则存放，但不进 DLC 绿色材料页
        if (nm.StartsWith("Item_")) return "material";
        string[] acc = { "AMULET", "RING", "EARING", "BRACER" };
        foreach (string a in acc) if (nm.StartsWith(a)) return "accessory";
        string[] gear = { "SWORD", "AXE", "SCEPTER", "BOW", "STAFF", "SHIELD", "ORB", "TOME", "HELMET", "ARMOR", "GLOVES", "BOOTS", "BOLT", "ARROW", "CROSSBOW", "HATCHET" };
        foreach (string g in gear) if (nm.StartsWith(g)) return "equipment";
        return "other";
    }

    private static string TypeOfSprite(string nm)
    {
        int i = nm.IndexOf('_');
        return i > 0 ? nm.Substring(0, i) : nm;
    }

    private static void RgbToHsv(int r, int g, int b, out double h, out double s, out double v)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
        v = max;
        double d = max - min;
        s = max <= 0 ? 0 : d / max;
        if (d < 1e-9) { h = 0; return; }
        if (max == rf) h = 60 * (((gf - bf) / d) % 6);
        else if (max == gf) h = 60 * ((bf - rf) / d + 2);
        else h = 60 * ((rf - gf) / d + 4);
        if (h < 0) h += 360;
    }

    public static string ClassifyGrade(int r, int g, int b)
    {
        double h, s, v;
        RgbToHsv(r, g, b, out h, out s, out v);
        string best = "COM"; double bestD = 1e9;
        for (int i = 0; i < 10; i++)
        {
            double dh = Math.Abs(h - GradeHsv[i][0]);
            if (dh > 180) dh = 360 - dh;
            double ds = Math.Abs(s - GradeHsv[i][1]);
            double dist = (s < 0.12 && GradeHsv[i][1] < 0.05) ? ds * 40 : dh + ds * 200;
            if (i == 0 && s < 0.15) dist = Math.Min(dist, 5 + ds * 100); // 灰色品质
            if (dist < bestD) { bestD = dist; best = GradeCodes[i]; }
        }
        return best;
    }

    // 魔方格颜色比仓库格暗、饱和度高，按色相优先分类，避免暗红被判成传奇
    private static string ClassifyGradeCube(int r, int g, int b)
    {
        double h, s, v;
        RgbToHsv(r, g, b, out h, out s, out v);
        if (s < 0.12) return "COM";
        string best = "COM"; double bestD = 1e9;
        for (int i = 0; i < 10; i++)
        {
            double dh = Math.Abs(h - GradeHsv[i][0]);
            if (dh > 180) dh = 360 - dh;
            double ds = Math.Abs(s - GradeHsv[i][1]);
            double dist = dh + ds * 60.0;
            if (dist < bestD) { bestD = dist; best = GradeCodes[i]; }
        }
        return best;
    }

    private static string ClassifyCellGrade(int r, int g, int b, bool cubeQuality)
    {
        return cubeQuality ? ClassifyGradeCube(r, g, b) : ClassifyGrade(r, g, b);
    }

    private static int Median(byte[] values, int count)
    {
        byte[] tmp = new byte[count];
        Array.Copy(values, tmp, count);
        Array.Sort(tmp);
        return tmp[count / 2];
    }

    public static List<BagTile> Scan(ColorImage img, out string diag, out double tabScale, out int tabX, out int tabY)
    {
        diag = ""; tabScale = 1; tabX = 0; tabY = 0;
        if (_sprites == null || _sprites.Count == 0) { diag = "sprites not loaded"; return null; }
        RecognitionFixes.Refresh();
        List<SpriteRef> fixedTargets = new List<SpriteRef>();
        List<string> fixedNames = RecognitionFixes.CategoryFixedSprites();
        if (fixedNames.Count > 0)
        {
            foreach (SpriteRef sp in _sprites)
            {
                if (sp != null && fixedNames.Contains(sp.Name)) fixedTargets.Add(sp);
            }
        }
        Tpl tab = Tpl.Load(Path.Combine(_tplDir, "bag_tab.png"));
        Rectangle reg = new Rectangle(0, (int)(img.H * 0.25), (int)(img.W * 0.8), (int)(img.H * 0.75));
        MatchHit m = Matcher.Find(img, tab, reg, new double[] { 1.0 }, 3, 2);
        if (m.Score < 0.7) m = Matcher.Find(img, tab, reg, new double[] { 0.5, 2.0 }, 3, 2);
        if (m.Score < 0.7) { diag = "bag_tab not found (score=" + m.Score.ToString("0.00") + ")"; return null; }
        double s = m.Scale;
        tabScale = s; tabX = m.X; tabY = m.Y;

        int x0 = m.X + (int)Math.Round(12 * s);
        int span = (int)Math.Round(280 * s);
        // 只检测背包格：背包页签上方 135px 以内。再往上是英雄装备栏，绝不能当作背包扫描/右键存放
        int yLo = (int)(m.Y - 135 * s), yHi = (int)(m.Y - 12 * s);

        // 行检测：等级文字（白色）下带
        List<KeyValuePair<double, int>> cand = new List<KeyValuePair<double, int>>();
        for (int y = Math.Max(0, yLo); y <= Math.Min(img.H - 1, yHi); y++)
        {
            int bt = y + (int)Math.Round(21 * s), bb = y + (int)Math.Round(27 * s);
            int xs = m.X, xe = Math.Min(img.W, m.X + span);
            if (bt < 0 || bb > img.H || xe <= xs) continue;
            int white = 0, total = 0;
            for (int yy = bt; yy < bb; yy++)
                for (int xx = xs; xx < xe; xx++)
                {
                    int idx = yy * img.W + xx;
                    total++;
                    if (img.R[idx] > 190 && img.G[idx] > 190 && img.B[idx] > 190) white++;
                }
            if (total > 0) cand.Add(new KeyValuePair<double, int>((double)white / total, y));
        }
        cand.Sort(delegate (KeyValuePair<double, int> a, KeyValuePair<double, int> b) { return b.Key.CompareTo(a.Key); });
        List<int> rows = new List<int>();
        foreach (KeyValuePair<double, int> kv in cand)
        {
            if (kv.Key < 0.055) break;
            bool ok = true;
            foreach (int r in rows) if (Math.Abs(r - kv.Value) < 24 * s) { ok = false; break; }
            // 只保留在该 y 附近是局部极大的
            if (ok && rows.Count < 4) rows.Add(kv.Value);
        }
        rows.Sort();
        if (rows.Count == 0) { diag = "no bag rows found"; return null; }
        // 只保留从最下一行起、间距约 40*s 的连续链（排除上方装备栏）
        int bottom = rows[rows.Count - 1];
        List<int> chain = new List<int>();
        chain.Add(bottom);
        for (int k = 1; k < 4; k++)
        {
            int want = bottom - (int)Math.Round(40 * s * k);
            int bestR = int.MinValue, bestD = int.MaxValue;
            foreach (int r in rows) { int dd = Math.Abs(r - want); if (dd < bestD) { bestD = dd; bestR = r; } }
            if (bestD > (int)Math.Round(8 * s)) break;
            chain.Add(bestR);
        }
        chain.Sort();
        rows = chain;
        // 稀疏行保护：某一行只有少量物品时，整行白色 Lv 文字总量可能低于阈值而被漏掉；
        // 背包网格固定三行，这里补回缺失的固定行位置，保证稀疏行也能被扫描。
        int[] fixedOffsets = { -123, -83, -44 };
        foreach (int off in fixedOffsets)
        {
            int yy = m.Y + (int)Math.Round(off * s);
            if (yy < yLo || yy > yHi) continue;
            bool known = false;
            foreach (int rr in rows) if (Math.Abs(rr - yy) <= 8) { known = true; break; }
            if (!known) rows.Add(yy);
        }
        rows.Sort();

        List<BagTile> tiles = new List<BagTile>();
        int rowIndex = -1;
        foreach (int ry in rows)
        {
            rowIndex++;
            for (int c = 0; c < 7; c++)
            {
                int ix = x0 + (int)Math.Round(40 * s * c);
                int iy = ry;
                if (ix < 0 || iy < 0 || ix + 32 * s > img.W || iy + 32 * s > img.H) continue;
                int top = 19; // 图标精灵固定 32×32；高倍率下仍只采样基准上半区，避免采到等级文字 // 忽略等级文字覆盖的底部
                bool hasLv = HasBagLevelLabel(img, ix, iy, s);
                // 估计格子底色：上部像素按 8 级色阶取众数
                int[] binCnt = new int[1331], binSr = new int[1331], binSg = new int[1331], binSb = new int[1331];
                for (int yy = 0; yy < top; yy++)
                    for (int xx = 0; xx < 32; xx++)
                    {
                        int sx = ix + (int)Math.Round(xx * s), sy = iy + (int)Math.Round(yy * s);
                        if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                        int idx = sy * img.W + sx;
                        int r = img.R[idx], g = img.G[idx], b = img.B[idx];
                        int bin = ((r / 24) * 11 + (g / 24)) * 11 + (b / 24);
                        binCnt[bin]++; binSr[bin] += r; binSg[bin] += g; binSb[bin] += b;
                    }
                int bestBin = 0;
                for (int bi = 1; bi < 1331; bi++) if (binCnt[bi] > binCnt[bestBin]) bestBin = bi;
                int bgR = 0, bgG = 0, bgB = 0;
                if (binCnt[bestBin] > 0) { bgR = binSr[bestBin] / binCnt[bestBin]; bgG = binSg[bestBin] / binCnt[bestBin]; bgB = binSb[bestBin] / binCnt[bestBin]; }
                // 全像素比对：图标按 alpha 叠加在估计底色上，透明区域也参与比较（形状判别的关键）
                SpriteRef best = null; double bestScore = -1; int bestCount = 0;
                foreach (SpriteRef sp in _sprites)
                {
                    // 材料没有等级标记：带 Lv 文字的格子不能匹配成材料或污染材料
                    if (hasLv && (sp.Category == "material" || sp.Category == "contaminated")) continue;
                    double diff = 0; int count = 0;
                    for (int yy = 0; yy < top; yy++)
                        for (int xx = 0; xx < 32; xx++)
                        {
                            int sx = ix + (int)Math.Round(xx * s), sy = iy + (int)Math.Round(yy * s);
                            if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                            int idx = sy * img.W + sx;
                            int off = yy * 32 + xx;
                            int a = sp.A32[off];
                            int rr = (sp.R32[off] * a + bgR * (255 - a)) / 255;
                            int gg = (sp.G32[off] * a + bgG * (255 - a)) / 255;
                            int bb = (sp.B32[off] * a + bgB * (255 - a)) / 255;
                            int dr = img.R[idx] - rr, dg = img.G[idx] - gg, db = img.B[idx] - bb;
                            diff += dr * dr + dg * dg + db * db;
                            count++;
                        }
                    if (count < 60) continue;
                    double sc = 1.0 - diff / (count * 255.0 * 255.0 * 3.0);
                    if (sc > bestScore) { bestScore = sc; best = sp; bestCount = count; }
                }
                if (best == null || bestScore < 0.72) continue;
                int qualityY = iy;
                // 仅针对 Shadow Bow / Shadow Blade 的背包误判做一次 1 像素回归复算：
                // 当前背包行采样会让 Lv80 的 BOW_310017 与 SWORD_300018 分数只差约 0.001，
                // 同一格上移 1 像素后 BOW_310017 明确胜出。只在“当前最佳是低分 SWORD_300018”
                // 且上移复算后 BOW_310017 明确胜出、分数达到 0.94 时切换候选。
                // 其它正常匹配（包括高置信度的真正 SWORD_300018）完全不受影响。
                if (best.Name == "SWORD_300018" && bestScore < 0.95 && iy > 0)
                {
                    SpriteRef bowTarget = null;
                    foreach (SpriteRef sp in _sprites) if (sp.Name == "BOW_310017") { bowTarget = sp; break; }
                    if (bowTarget != null)
                    {
                        int bowCnt = 0, swordCnt = 0;
                        double bowShift = ScoreSpriteAt(img, bowTarget, ix, iy - 1, s, out bowCnt);
                        double swordShift = ScoreSpriteAt(img, best, ix, iy - 1, s, out swordCnt);
                        if (bowShift >= 0.94 && bowShift > swordShift + 0.005 && bowShift > bestScore)
                        {
                            best = bowTarget;
                            bestScore = bowShift;
                            bestCount = bowCnt;
                        }
                    }
                }
                // 专用容错：ARC 次元之剑的背包图标在当前行坐标下会被读成 RING_620001/饰品。
                // 仅在“当前最佳正好是低分 RING_620001/饰品”时，用 SWORD_300017 上移 1px 复算；
                // 必须明显胜出才切换。其他物品和真正高置信度的 RING 不进入这条分支。
                if (best.Name == "RING_620001" && best.Category == "accessory" && bestScore < 0.93 && iy > 0)
                {
                    SpriteRef swordTarget = null;
                    foreach (SpriteRef sp in _sprites) if (sp.Name == "SWORD_300017") { swordTarget = sp; break; }
                    if (swordTarget != null)
                    {
                        int swordCnt = 0;
                        double swordShift = ScoreSpriteAt(img, swordTarget, ix, iy - 1, s, out swordCnt);
                        if (swordShift >= 0.94 && swordShift > bestScore + 0.02)
                        {
                            best = swordTarget;
                            bestScore = swordShift;
                            bestCount = swordCnt;
                        }
                    }
                }
                // v100 低置信度专用：仅在图鉴里设置了类型纠正的图标，才作为候选。
                // 当前背包最佳分数低于 0.93 时，把这些已纠正图标在 y-1 复算；
                // 候选需 >= 0.93 且比当前最佳高至少 0.01 才切换，并按 y-1 采样品质。
                // 未设置纠正的图标完全不参与候选，避免再次出现全局优先/头盔联动误判。
                if (fixedTargets.Count > 0 && bestScore < 0.93 && iy > 0)
                {
                    SpriteRef fixBest = null; double fixBestScore = -1; int fixCnt = 0;
                    foreach (SpriteRef sp in fixedTargets)
                    {
                        if (hasLv && (sp.Category == "material" || sp.Category == "contaminated")) continue;
                        int cnt = 0;
                        double sc = ScoreSpriteAt(img, sp, ix, iy - 1, s, out cnt);
                        if (sc > fixBestScore)
                        {
                            fixBestScore = sc; fixBest = sp; fixCnt = cnt;
                        }
                    }
                    if (fixBest != null && fixBestScore >= 0.93 && fixBestScore > bestScore + 0.01)
                    {
                        best = fixBest;
                        bestScore = fixBestScore;
                        bestCount = fixCnt;
                        qualityY = iy - 1;
                    }
                }
                // 品质：对 4 个采样块分别判色后投票（忽略近黑块；平票取更靠前的块）
                int T = (int)Math.Round(32 * s);
                int blk = Math.Max(2, (int)Math.Round(5 * s));
                int[] oxs = { 0, T - blk, 0, T - blk };
                int[] oys = { 0, 0, T / 2 - blk / 2, T / 2 - blk / 2 };
                string[] bg = new string[4];
                for (int k = 0; k < 4; k++)
                {
                    List<int> rs = new List<int>(), gs = new List<int>(), bs = new List<int>();
                    for (int yy = 0; yy < blk; yy++)
                        for (int xx = 0; xx < blk; xx++)
                        {
                            int gx = ix + oxs[k] + xx, gy = qualityY + oys[k] + yy;
                            if (gx < 0 || gy < 0 || gx >= img.W || gy >= img.H) continue;
                            int idx = gy * img.W + gx;
                            rs.Add(img.R[idx]); gs.Add(img.G[idx]); bs.Add(img.B[idx]);
                        }
                    if (rs.Count < 8) { bg[k] = null; continue; }
                    int[] ra2 = rs.ToArray(), ga2 = gs.ToArray(), ba2 = bs.ToArray();
                    Array.Sort(ra2); Array.Sort(ga2); Array.Sort(ba2);
                    int mr = ra2[ra2.Length / 2], mg = ga2[ga2.Length / 2], mb = ba2[ba2.Length / 2];
                    if (Math.Max(mr, Math.Max(mg, mb)) < 30) { bg[k] = null; continue; }
                    bg[k] = ClassifyGradeCube(mr, mg, mb);
                }
                string grade = "";
                int vBestCount = 0, vBestFirst = 99;
                foreach (string code in GradeCodes)
                {
                    int cnt = 0, first = 99;
                    for (int k = 0; k < 4; k++) if (bg[k] == code) { cnt++; if (first == 99) first = k; }
                    if (cnt > 0 && (cnt > vBestCount || (cnt == vBestCount && first < vBestFirst)))
                    { grade = code; vBestCount = cnt; vBestFirst = first; }
                }


                // 外观（图标轮廓）辅助：用匹配精灵的 alpha 排除图标像素后再取底色中值
                int T2 = (int)Math.Round(32 * s);
                List<int> mrs = new List<int>(), mgs = new List<int>(), mbs = new List<int>();
                for (int yy = 0; yy < T2; yy++)
                    for (int xx = 0; xx < T2; xx++)
                    {
                        int sx2 = (int)(xx * 32.0 / T2), sy2 = (int)(yy * 32.0 / T2);
                        if (sx2 >= 0 && sx2 < 32 && sy2 >= 0 && sy2 < 32 && best.A32[sy2 * 32 + sx2] >= 128) continue;
                        int lx2 = (int)(xx / s), ly2 = (int)(yy / s);
                        if (ly2 >= 18 && lx2 >= 4) continue;
                        int gx = ix + xx, gy = qualityY + yy;
                        if (gx < 0 || gy < 0 || gx >= img.W || gy >= img.H) continue;
                        int idx = gy * img.W + gx;
                        mrs.Add(img.R[idx]); mgs.Add(img.G[idx]); mbs.Add(img.B[idx]);
                    }
                if (mrs.Count >= 30)
                {
                    int[] mra = mrs.ToArray(), mga = mgs.ToArray(), mba = mbs.ToArray();
                    Array.Sort(mra); Array.Sort(mga); Array.Sort(mba);
                    string mg = ClassifyGradeCube(mra[mra.Length / 2], mga[mga.Length / 2], mba[mba.Length / 2]);
                    bool qualityBgAccepted = best != null && (bestScore >= 0.90 || (best.Name == "HELMET_500019" && bestScore >= 0.85));
                    if (qualityBgAccepted) grade = mg;
                }

                string matchedCategory = best.Category;
                string fixedCategory;
                if (RecognitionFixes.TryGetCategory(best.Name, out fixedCategory)) matchedCategory = fixedCategory;
                BagTile t = new BagTile();
                t.Row = rowIndex; t.Col = c; t.IconX = ix; t.IconY = iy;
                t.Sprite = best.Name; t.Category = matchedCategory; t.ItemType = best.ItemType;
                t.Score = bestScore; t.Grade = grade; t.SampleCount = bestCount;
                if (!_lockTplTried)
                {
                    _lockTplTried = true;
                    try { _lockTpl = Tpl.Load(Path.Combine(_tplDir, "ui_lock.png")); } catch { _lockTpl = null; }
                }
                if (_lockTpl != null)
                {
                    Rectangle lr = new Rectangle(ix + (int)Math.Round(8 * s), iy - (int)Math.Round(4 * s), (int)Math.Round(30 * s), (int)Math.Round(28 * s));
                    MatchHit lh = Matcher.Find(img, _lockTpl, lr, new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 }, 1, 1);
                    t.Locked = lh.Score >= 0.7;
                }
                tiles.Add(t);
            }
        }
        diag = "rows=" + rows.Count + " (" + string.Join(",", rows.ConvertAll(delegate (int r) { return r.ToString(); }).ToArray()) + ") tiles=" + tiles.Count;
        return tiles;
    }
    // 只供上述 Shadow Bow 特例使用：按当前匹配算法给指定精灵在指定格位重新打分。
    private static double ScoreSpriteAt(ColorImage img, SpriteRef sp, int ix, int iy, double s, out int count)
    {
        count = 0;
        if (img == null || sp == null) return -1;
        if (s < 0.1) s = 1.0;
        int top = 19; // 图标精灵固定 32×32；高倍率下仍只采样基准上半区，避免采到等级文字
        int[] binCnt = new int[1331], binSr = new int[1331], binSg = new int[1331], binSb = new int[1331];
        for (int yy = 0; yy < top; yy++)
            for (int xx = 0; xx < 32; xx++)
            {
                int sx = ix + (int)Math.Round(xx * s), sy = iy + (int)Math.Round(yy * s);
                if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                int idx = sy * img.W + sx;
                int r = img.R[idx], g = img.G[idx], b = img.B[idx];
                int bin = ((r / 24) * 11 + (g / 24)) * 11 + (b / 24);
                binCnt[bin]++; binSr[bin] += r; binSg[bin] += g; binSb[bin] += b;
            }
        int bestBin = 0;
        for (int bi = 1; bi < 1331; bi++) if (binCnt[bi] > binCnt[bestBin]) bestBin = bi;
        int bgR = 0, bgG = 0, bgB = 0;
        if (binCnt[bestBin] > 0) { bgR = binSr[bestBin] / binCnt[bestBin]; bgG = binSg[bestBin] / binCnt[bestBin]; bgB = binSb[bestBin] / binCnt[bestBin]; }
        double diff = 0;
        int cnt = 0;
        for (int yy = 0; yy < top; yy++)
            for (int xx = 0; xx < 32; xx++)
            {
                int sx = ix + (int)Math.Round(xx * s), sy = iy + (int)Math.Round(yy * s);
                if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                int idx = sy * img.W + sx;
                int off = yy * 32 + xx;
                int a = sp.A32[off];
                int rr = (sp.R32[off] * a + bgR * (255 - a)) / 255;
                int gg = (sp.G32[off] * a + bgG * (255 - a)) / 255;
                int bb = (sp.B32[off] * a + bgB * (255 - a)) / 255;
                int dr = img.R[idx] - rr, dg = img.G[idx] - gg, db = img.B[idx] - bb;
                diff += dr * dr + dg * dg + db * db;
                cnt++;
            }
        count = cnt;
        if (cnt < 60) return -1;
        return 1.0 - diff / (cnt * 255.0 * 255.0 * 3.0);
    }

    public sealed class CubeSlotInfo
    {
        public string Sprite = "";
        public string Category = "";
        public string ItemType = "";
        public double IconScore = -1;
        public string Grade = "";
        public string BorderGrade = "";
        public string BackgroundGrade = "";
        public string IconExcludedGrade = "";
        public string Diag = "";
    }

    // 32x32 物品格里 Lv.XX 标签的稳定笔画位置：装备/饰品/圣物有，材料没有
    private static readonly int[][] LvLabelPoints = new int[][]
    {
        new int[]{6,23}, new int[]{6,24}, new int[]{6,25}, new int[]{6,26}, new int[]{6,27}, new int[]{6,28}, new int[]{6,29},
        new int[]{7,29}, new int[]{8,29}, new int[]{9,29},
        new int[]{10,25}, new int[]{11,25}, new int[]{11,26}, new int[]{11,27}, new int[]{11,28}, new int[]{12,28}, new int[]{12,29}
    };

    private static bool HasLevelLabel(ColorImage img, int ix, int iy, double s)
    {
        if (s < 0.1) s = 1.0;
        int hits = 0;
        foreach (int[] pt in LvLabelPoints)
        {
            int sx = ix + (int)Math.Round(pt[0] * s), sy = iy + (int)Math.Round(pt[1] * s);
            if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) return false;
            int idx = sy * img.W + sx;
            if (Math.Min(img.R[idx], Math.Min(img.G[idx], img.B[idx])) > 145) hits++;
        }
        return hits >= 14;
    }

    // 背包里的 Lv 标签是居中排版，等级位数不同会让 "Lv." 的起始 x 偏移；
    // 用带水平搜索的 "Lv." 字形笔画检测，只用于背包格子。
    private static bool HasBagLevelLabel(ColorImage img, int ix, int iy, double s)
    {
        if (s <= 0.1) s = 1.0;
        int maxDx = Math.Max(3, (int)Math.Round(5 * s));
        for (int dx = 0; dx <= maxDx; dx++)
        {
            int vert = 0, bottom26 = 0, bottom27 = 0, varea = 0;
            for (int y = 18; y <= 28; y++)
            {
                int sx = ix + dx + (int)Math.Round(4 * s);
                int sy = iy + (int)Math.Round(y * s);
                if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                int idx = sy * img.W + sx;
                if (Math.Min(img.R[idx], Math.Min(img.G[idx], img.B[idx])) > 145) vert++;
            }
            for (int x = 4; x <= 7; x++)
            {
                int sx = ix + dx + (int)Math.Round(x * s);
                for (int y = 26; y <= 27; y++)
                {
                    int sy = iy + (int)Math.Round(y * s);
                    if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                    int idx = sy * img.W + sx;
                    if (Math.Min(img.R[idx], Math.Min(img.G[idx], img.B[idx])) > 145)
                    {
                        if (y == 26) bottom26++; else bottom27++;
                    }
                }
            }
            for (int y = 20; y <= 26; y++)
                for (int x = 8; x <= 14; x++)
                {
                    int sx = ix + dx + (int)Math.Round(x * s);
                    int sy = iy + (int)Math.Round(y * s);
                    if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                    int idx = sy * img.W + sx;
                    if (Math.Min(img.R[idx], Math.Min(img.G[idx], img.B[idx])) > 145) varea++;
                }
            if (vert >= 6 && Math.Max(bottom26, bottom27) >= 3 && varea >= 4) return true;
        }
        return false;
    }

    // 魔方单格：1) 图标样子识别 2) 背景色 3) 边框色；三路分别取候选，至少两路一致才给出品质
    public static CubeSlotInfo AnalyzeCubeSlot(ColorImage img, int ix, int iy, double s)
    {
        return AnalyzeCubeSlot(img, ix, iy, s, true, false);
    }

    public static CubeSlotInfo AnalyzeCubeSlotCube(ColorImage img, int ix, int iy, double s)
    {
        return AnalyzeCubeSlot(img, ix, iy, s, true, true);
    }

    public static CubeSlotInfo AnalyzeCubeSlot(ColorImage img, int ix, int iy, double s, bool useLevelLabel)
    {
        return AnalyzeCubeSlot(img, ix, iy, s, useLevelLabel, false);
    }

    public static CubeSlotInfo AnalyzeCubeSlot(ColorImage img, int ix, int iy, double s, bool useLevelLabel, bool cubeQuality)
    {
        CubeSlotInfo res = new CubeSlotInfo();
        if (_sprites == null || _sprites.Count == 0) { res.Diag = "sprites not loaded"; return res; }
        RecognitionFixes.Refresh();
        if (s < 0.1) s = 1.0;
        int top = 19; // 图标精灵固定 32×32；高倍率下仍只采样基准上半区，避免采到等级文字
        bool hasLv = useLevelLabel && HasLevelLabel(img, ix, iy, s);

        // 估计图标匹配用的底色：全顶部众数 + 边缘众数，两个都试，取匹配更好的
        int[] binCntTop = new int[1331], binSrTop = new int[1331], binSgTop = new int[1331], binSbTop = new int[1331];
        int[] binCntFr = new int[1331], binSrFr = new int[1331], binSgFr = new int[1331], binSbFr = new int[1331];
        for (int yy = 0; yy < top; yy++)
            for (int xx = 0; xx < 32; xx++)
            {
                int sx = ix + (int)Math.Round(xx * s), sy = iy + (int)Math.Round(yy * s);
                if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                int idx = sy * img.W + sx;
                int r = img.R[idx], g = img.G[idx], b = img.B[idx];
                int bin = ((r / 24) * 11 + (g / 24)) * 11 + (b / 24);
                binCntTop[bin]++; binSrTop[bin] += r; binSgTop[bin] += g; binSbTop[bin] += b;
                if (yy < 4 || xx < 3 || xx >= 29)
                {
                    binCntFr[bin]++; binSrFr[bin] += r; binSgFr[bin] += g; binSbFr[bin] += b;
                }
            }
        int bestBinTop = 0;
        for (int bi = 1; bi < 1331; bi++) if (binCntTop[bi] > binCntTop[bestBinTop]) bestBinTop = bi;
        int bestBinFr = 0;
        for (int bi = 1; bi < 1331; bi++) if (binCntFr[bi] > binCntFr[bestBinFr]) bestBinFr = bi;
        int bgTopR = 0, bgTopG = 0, bgTopB = 0, bgFrR = 0, bgFrG = 0, bgFrB = 0;
        if (binCntTop[bestBinTop] > 0) { bgTopR = binSrTop[bestBinTop] / binCntTop[bestBinTop]; bgTopG = binSgTop[bestBinTop] / binCntTop[bestBinTop]; bgTopB = binSbTop[bestBinTop] / binCntTop[bestBinTop]; }
        if (binCntFr[bestBinFr] > 0) { bgFrR = binSrFr[bestBinFr] / binCntFr[bestBinFr]; bgFrG = binSgFr[bestBinFr] / binCntFr[bestBinFr]; bgFrB = binSbFr[bestBinFr] / binCntFr[bestBinFr]; }

        // 1) 装备样子识别（图标精灵匹配）
        SpriteRef best = null; double bestScore = -1; int bestCount = 0;
        foreach (SpriteRef sp in _sprites)
        {
            if (hasLv && sp.Category == "material") continue;
            double spBest = -1; int spCount = 0;
            for (int bi = 0; bi < 2; bi++)
            {
                int bgR = bi == 0 ? bgTopR : bgFrR;
                int bgG = bi == 0 ? bgTopG : bgFrG;
                int bgB = bi == 0 ? bgTopB : bgFrB;
                double diff = 0; int count = 0;
                for (int yy = 0; yy < top; yy++)
                    for (int xx = 0; xx < 32; xx++)
                    {
                        int sx = ix + (int)Math.Round(xx * s), sy = iy + (int)Math.Round(yy * s);
                        if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                        int idx = sy * img.W + sx;
                        int off = yy * 32 + xx;
                        int a = sp.A32[off];
                        int rr = (sp.R32[off] * a + bgR * (255 - a)) / 255;
                        int gg = (sp.G32[off] * a + bgG * (255 - a)) / 255;
                        int bb = (sp.B32[off] * a + bgB * (255 - a)) / 255;
                        int dr = img.R[idx] - rr, dg = img.G[idx] - gg, db = img.B[idx] - bb;
                        diff += dr * dr + dg * dg + db * db;
                        count++;
                    }
                if (count < 60) continue;
                double sc = 1.0 - diff / (count * 255.0 * 255.0 * 3.0);
                if (sc > spBest) { spBest = sc; spCount = count; }
            }
            if (spBest > bestScore) { bestScore = spBest; best = sp; bestCount = spCount; }
        }
        res.IconScore = bestScore;
        if (best != null && bestScore >= 0.72)
        {
            string matchedCategory = best.Category;
            string fixedCategory;
            if (RecognitionFixes.TryGetCategory(best.Name, out fixedCategory)) matchedCategory = fixedCategory;
            res.Sprite = best.Name; res.Category = matchedCategory; res.ItemType = best.ItemType;
        }
        // 上锁图标会拉低图标匹配分（实测 CEL 材料未锁约 0.87、上锁后约 0.81）。
        // 若遮罩门槛仍是 0.85，锁定材料会没有遮罩，品质三路颜色投票失败，整格被扫描器丢弃。
        // 降到 0.80 后，锁定材料也能按正常品质识别，同时图标分类门槛仍保持 0.72。
        SpriteRef mask = (best != null && bestScore >= 0.80) ? best : null;

        // 2) 背景色：四个角块，排除图标像素
        int blk = 5;
        int[] oxs = { 0, 27, 0, 27 };
        int[] oys = { 0, 0, 14, 14 };
        string[] bg = new string[4];
        int bgValid = 0;
        for (int k = 0; k < 4; k++)
        {
            List<int> rs = new List<int>(), gs = new List<int>(), bs = new List<int>();
            for (int yy = oys[k]; yy < oys[k] + blk; yy++)
                for (int xx = oxs[k]; xx < oxs[k] + blk; xx++)
                {
                    if (yy >= top || xx >= 32) continue;
                    if (mask != null && mask.A32[yy * 32 + xx] >= 128) continue;
                    int sx = ix + (int)Math.Round(xx * s), sy = iy + (int)Math.Round(yy * s);
                    if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                    int idx = sy * img.W + sx;
                    int r = img.R[idx], g = img.G[idx], b = img.B[idx];
                    if (Math.Max(r, Math.Max(g, b)) < 30) continue;
                    rs.Add(r); gs.Add(g); bs.Add(b);
                }
            if (rs.Count < 8) { bg[k] = null; continue; }
            int[] ra = rs.ToArray(), ga = gs.ToArray(), ba = bs.ToArray();
            Array.Sort(ra); Array.Sort(ga); Array.Sort(ba);
            bg[k] = ClassifyCellGrade(ra[ra.Length / 2], ga[ga.Length / 2], ba[ba.Length / 2], cubeQuality);
            bgValid++;
        }
        string bgBest = ""; int bgBestCnt = 0;
        foreach (string code in GradeCodes)
        {
            int cnt = 0;
            for (int k = 0; k < 4; k++) if (bg[k] == code) cnt++;
            if (cnt > bgBestCnt) { bgBestCnt = cnt; bgBest = code; }
        }
        res.BackgroundGrade = bgBest;
        bool bgCand = bgValid >= 2 && bgBestCnt >= 2 && bgBestCnt * 2 > bgValid;

        // 3) 边框色 + 去图标背景色
        int[] bcnt = new int[GradeCodes.Length]; int btotal = 0;
        int[] ecnt = new int[GradeCodes.Length]; int etotal = 0;
        for (int yy = 0; yy < 19; yy++)
            for (int xx = 0; xx < 32; xx++)
            {
                if (mask != null && mask.A32[yy * 32 + xx] >= 128) continue;
                int sx = ix + (int)Math.Round(xx * s), sy = iy + (int)Math.Round(yy * s);
                if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
                int idx = sy * img.W + sx;
                int r = img.R[idx], g = img.G[idx], b = img.B[idx];
                bool frame = yy < 4 || xx < 3 || xx >= 29;
                if (frame && Math.Max(r, Math.Max(g, b)) >= 35)
                {
                    string gg = ClassifyCellGrade(r, g, b, cubeQuality);
                    for (int k = 0; k < GradeCodes.Length; k++) if (GradeCodes[k] == gg) { bcnt[k]++; btotal++; break; }
                }
                if (Math.Max(r, Math.Max(g, b)) >= 30)
                {
                    string ge = ClassifyCellGrade(r, g, b, cubeQuality);
                    for (int k = 0; k < GradeCodes.Length; k++) if (GradeCodes[k] == ge) { ecnt[k]++; etotal++; break; }
                }
            }
        string bgrade = ""; int b1 = 0, b2 = 0, b1i = -1;
        for (int k = 0; k < bcnt.Length; k++)
        {
            if (bcnt[k] > b1) { b2 = b1; b1 = bcnt[k]; b1i = k; }
            else if (bcnt[k] > b2) b2 = bcnt[k];
        }
        if (b1i >= 0) bgrade = GradeCodes[b1i];
        res.BorderGrade = bgrade;
        bool borderCand = b1i >= 0 && btotal >= 40 && b1 >= 25 && (b2 == 0 || b1 >= b2 * 1.5) && b1 * 20 >= btotal * 11;

        string egrade = ""; int e1 = 0, e2 = 0, e1i = -1;
        for (int k = 0; k < ecnt.Length; k++)
        {
            if (ecnt[k] > e1) { e2 = e1; e1 = ecnt[k]; e1i = k; }
            else if (ecnt[k] > e2) e2 = ecnt[k];
        }
        if (e1i >= 0) egrade = GradeCodes[e1i];
        res.IconExcludedGrade = egrade;
        bool exclCand = mask != null && e1i >= 0 && etotal >= 40 && e1 >= 25 && (e2 == 0 || e1 >= e2 * 1.4) && e1 * 20 >= etotal * 11;

        // 三路投票：背景、边框、去图标背景；至少两路一致才通过
        string final = ""; int finalVotes = 0;
        string[] cand = new string[3];
        cand[0] = borderCand ? bgrade : null;
        cand[1] = bgCand ? bgBest : null;
        cand[2] = exclCand ? egrade : null;
        foreach (string code in GradeCodes)
        {
            int v = 0;
            for (int k = 0; k < 3; k++) if (cand[k] == code) v++;
            if (v > finalVotes) { finalVotes = v; final = code; }
        }
        if (finalVotes < 2) final = "";
        res.Grade = final;
        res.Diag = "bg=" + (bgCand ? bgBest : (bgBest == "" ? "?" : bgBest + "?"))
            + " border=" + (borderCand ? bgrade : (bgrade == "" ? "?" : bgrade + "?")) + "(" + b1 + "/" + btotal + ")"
            + " excl=" + (exclCand ? egrade : (egrade == "" ? "?" : egrade + "?")) + "(" + e1 + "/" + etotal + ")"
            + (final == "" ? " 三路不一致" : "");
        return res;
    }

    // 扫描当前仓库页物品格（7列×7行，锚点=仓库按钮）。只做识别，不点击。
    public static List<WarehouseSlotInfo> ScanWarehouse(ColorImage img, MatchHit wh)
    {
        if (img == null || _sprites == null || _sprites.Count == 0) return null;
        if (wh.Score < 0.5) return null;
        double ws = wh.Scale; if (ws < 0.1) ws = 0.5;
        double cs = ws * 2.0;
        int x0 = wh.X - (int)Math.Round(256 * ws);
        // wh 模板匹配结果常比物品格顶部高约 1px（实测 wh.Y=638 时），向下校正一格
        int y0 = wh.Y - (int)Math.Round(598 * ws) + 1;
        int pitch = (int)Math.Round(80 * ws);
        int size = (int)Math.Round(36 * cs);
        // 仓库格是 36*cs 的格子，真正 32*cs 的物品图标在格内向右/向下各内缩 2*cs。
        // 之前直接按格子左上角采样，2px 偏移会把新版图鉴图标错认成低等级旧物品（尤其误判成饰品）。
        int iconInset = (int)Math.Round(2 * cs);
        int minOcc = (int)Math.Round(150 * cs * cs);
        List<WarehouseSlotInfo> list = new List<WarehouseSlotInfo>();
        for (int r = 0; r < 7; r++)
            for (int c = 0; c < 7; c++)
            {
                int ix = x0 + pitch * c, iy = y0 + pitch * r;
                if (ix < 0 || iy < 0 || ix + size > img.W || iy + size > img.H) continue;
                int occ = 0;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int idx = (iy + y) * img.W + (ix + x);
                        int R = img.R[idx], G = img.G[idx], B = img.B[idx];
                        int mx = Math.Max(R, Math.Max(G, B)), mn = Math.Min(R, Math.Min(G, B));
                        if (mx > 70 && mx - mn > 30) occ++;
                    }
                if (occ < minOcc) continue;
                // 仓库格和背包/魔方一样会出现高饱和深红卡片；用按色相优先的分类器，
                // 避免把不朽(IMM)红卡判成传奇(LEG)导致自动合成找不到素材。
                CubeSlotInfo ci = AnalyzeCubeSlot(img, ix + iconInset, iy + iconInset, cs, true, true);
                if (string.IsNullOrEmpty(ci.Grade) || string.IsNullOrEmpty(ci.Category)) continue;
                WarehouseSlotInfo s = new WarehouseSlotInfo();
                s.Row = r; s.Col = c; s.IconX = ix; s.IconY = iy;
                s.Sprite = ci.Sprite; s.Category = ci.Category; s.Grade = ci.Grade; s.IconScore = ci.IconScore;
                if (!_lockTplTried)
                {
                    _lockTplTried = true;
                    try { _lockTpl = Tpl.Load(Path.Combine(_tplDir, "ui_lock.png")); } catch { _lockTpl = null; }
                }
                if (_lockTpl != null)
                {
                    Rectangle lr = new Rectangle(ix + (int)Math.Round(8 * cs), iy - (int)Math.Round(4 * cs), (int)Math.Round(30 * cs), (int)Math.Round(28 * cs));
                    MatchHit lh = Matcher.Find(img, _lockTpl, lr, new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 }, 1, 1);
                    s.Locked = lh.Score >= 0.7;
                }
                list.Add(s);
            }
        return list;
    }

}








