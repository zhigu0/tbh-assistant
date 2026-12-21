using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Threading;

public static class Engine
{
    public static Tpl TplBag, TplWh, TplChest, TplWhBtn, TplBagTab, TplMenuWh;
    public static Tpl TplServerRetry, TplServerFail;
    public static Tpl[] TplWhPageOn = new Tpl[8];
    public static Tpl[] TplWhPageOff = new Tpl[8];
    public static volatile bool StopRequested;
    // F9 全部停止的强制标记：普通流程结束时的 ResetStop 不能清掉它，避免并行任务互相清标志；
    // 用户主动开始新流程时由对应入口调用 ClearHardStop。
    public static volatile bool HardStopRequested;
    // 主循环与独立裂隙检测共用：独立检测不能在主循环操作中途插进来。
    public static readonly object AutomationGate = new object();
    public static void ResetStop() { StopRequested = false; }
    public static void ClearHardStop() { HardStopRequested = false; }
    public static bool ShouldStop()
    {
        if (StopRequested) return true;
        if (HardStopRequested) return true;
        return (Native.GetAsyncKeyState(0x78) & 0x8000) != 0; // F9
    }
    public static bool TplLoaded;

    public static void LoadTemplates(string dir)
    {
        TemplateResolution.SetBaseDir(dir);
        try
        {
            TplBag = Tpl.Load(Path.Combine(dir, "bag.png"));
            TplWh = Tpl.Load(Path.Combine(dir, "warehouse.png"));
            TplChest = Tpl.Load(Path.Combine(dir, "chest.png"));
            TplWhBtn = Tpl.Load(Path.Combine(dir, "wh_button.png"));
            TplBagTab = Tpl.Load(Path.Combine(dir, "bag_tab.png"));
            TplMenuWh = Tpl.Load(Path.Combine(dir, "menu_wh.png"));
            try { TplServerRetry = Tpl.Load(Path.Combine(dir, "server_retry.png")); } catch { }
            try { TplServerFail = Tpl.Load(Path.Combine(dir, "server_connect_fail_block.png")); } catch { }
            for (int i = 1; i <= 7; i++)
            {
                try { TplWhPageOn[i] = Tpl.Load(Path.Combine(dir, "wh_page_" + i + "_on.png")); } catch { }
                try { TplWhPageOff[i] = Tpl.Load(Path.Combine(dir, "wh_page_" + i + "_off.png")); } catch { }
            }
            TplLoaded = true;
        }
        catch (Exception ex) { Log("模板加载失败: " + ex.Message); }
    }

    public static void Log(string s)
    {
        if (MainForm.Instance != null) MainForm.Instance.Log(s);
        try
        {
            File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app_log.txt"), DateTime.Now.ToString("HH:mm:ss") + " " + s + Environment.NewLine);
        }
        catch { }
    }

    public static bool IsServerLinkFailure(ColorImage img)
    {
        if (img == null) return false;
        Rectangle full = new Rectangle(0, 0, img.W, img.H);
        double[] sc = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 };
        try
        {
            if (TplServerRetry != null)
            {
                MatchHit h = Matcher.Find(img, TplServerRetry, full, sc, 3, 2);
                if (h.Score >= 0.8) return true;
            }
            if (TplServerFail != null)
            {
                MatchHit h2 = Matcher.Find(img, TplServerFail, full, sc, 3, 2);
                if (h2.Score >= 0.8) return true;
            }
        }
        catch { }
        return false;
    }

    public static bool CloseGameForRestart()
    {
        try
        {
            Process[] ps = Process.GetProcessesByName("TaskBarHero");
            if (ps.Length == 0) return true;
            foreach (Process p in ps) { try { p.CloseMainWindow(); } catch { } }
            for (int i = 0; i < 20; i++)
            {
                Thread.Sleep(500);
                if (Process.GetProcessesByName("TaskBarHero").Length == 0) return true;
            }
            foreach (Process p in Process.GetProcessesByName("TaskBarHero")) { try { p.Kill(); } catch { } }
            Thread.Sleep(800);
            return Process.GetProcessesByName("TaskBarHero").Length == 0;
        }
        catch { return false; }
    }

    public static bool StartGameForRestart()
    {
        try
        {
            Process.Start(new ProcessStartInfo("steam://rungameid/3678970") { UseShellExecute = true });
            return true;
        }
        catch { }
        try
        {
            string exe = @"F:\Steam\steamapps\common\TaskbarHero\TaskBarHero.exe";
            if (File.Exists(exe)) { Process.Start(exe); return true; }
        }
        catch { }
        return false;
    }

    // 关闭并重启一次游戏，等待窗口出现并确认已经能打开英雄/背包面板；失败返回 false
    public static bool RestartGameAndWait(out string detail)
    {
        detail = "";
        try
        {
            CloseGameForRestart();
            Thread.Sleep(1500);
            if (!StartGameForRestart()) { detail = "launch failed"; return false; }
            IntPtr h = IntPtr.Zero;
            for (int i = 0; i < 120; i++)
            {
                h = FindGame();
                if (h != IntPtr.Zero) break;
                Thread.Sleep(500);
            }
            if (h == IntPtr.Zero) { detail = "no game window"; return false; }
            for (int i = 0; i < 50; i++)
            {
                h = FindGame();
                if (h == IntPtr.Zero) { detail = "game exited"; return false; }
                Rectangle client = Native.ClientOnScreen(h);
                ColorImage img;
                using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
                if (IsServerLinkFailure(img)) { detail = "server warning"; return false; }
                if (i >= 4)
                {
                    InputSession sess = new InputSession(h);
                    try
                    {
                        if (sess.Focus())
                        {
                            ColorImage im = img;
                            if (EnsureMenuOpen(sess, client, ref im))
                            {
                                detail = "connected";
                                return true;
                            }
                        }
                    }
                    finally { sess.Dispose(); }
                }
                Thread.Sleep(1200);
            }
            detail = "connect timeout";
            return false;
        }
        catch (Exception ex) { detail = "err: " + ex.Message; return false; }
    }

    public static IntPtr FindGame()
    {
        return Native.FindWindowByTitle("TaskBarHero");
    }

    private static double[] Scales(double cached)
    {
        if (cached > 0.1) return new double[] { cached };
        return new double[] { 0.35, 0.4, 0.45, 0.5, 0.55, 0.6, 0.65, 0.7, 0.75, 0.8, 0.85, 0.9, 0.95, 1.0, 1.05, 1.1, 1.15, 1.2 };
    }

    private static ColorImage Capture(Rectangle client, out IntPtr h, out InputSession sess)
    {
        h = FindGame();
        sess = null;
        if (h == IntPtr.Zero) { Log("未找到游戏窗口（TaskBarHero）。"); return null; }
        sess = new InputSession(h);
        if (!sess.Focus()) { Log("无法把游戏窗口切到前台。"); sess.Dispose(); sess = null; return null; }
        Thread.Sleep(350);
        using (Bitmap bmp = Native.Capture(client))
        {
            return ColorImage.FromBitmap(bmp);
        }
    }

    private static MatchHit FindWhButton(ColorImage img, Rectangle client, double cached)
    {
        Rectangle reg = new Rectangle(0, (int)(client.Height * 0.25), (int)(client.Width * 0.72), (int)(client.Height * 0.75));
        MatchHit h = Matcher.Find(img, TplWhBtn, reg, Scales(cached), 4, 2);
        if (h.Score < 0.6 && cached > 0.1)
            h = Matcher.Find(img, TplWhBtn, reg, Scales(0), 4, 2);
        return h;
    }

    // 打开仓库/英雄面板（通过右键底部图标），返回 wh_button 的匹配
    // 通过菜单打开仓库：Tab 打开菜单（英雄面板），再点菜单底部左侧的“仓库”圆形按钮
    public static bool EnsureMenuOpen(InputSession sess, Rectangle client, ref ColorImage img)
    {
        Rectangle reg = new Rectangle((int)(client.Width * 0.2), (int)(client.Height * 0.15), (int)(client.Width * 0.6), (int)(client.Height * 0.75));
        double[] sc = new double[] { 1.0, 0.5, 2.0 };
        MatchHit bt = Matcher.Find(img, TplBagTab, reg, sc, 3, 2);
        for (int k = 0; k < 2 && bt.Score < 0.8; k++)
        {
            sess.Focus();
            Native.KeyTap(0x09); // Tab
            Thread.Sleep(550);
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            bt = Matcher.Find(img, TplBagTab, reg, sc, 3, 2);
        }
        return bt.Score >= 0.8;
    }

    public static MatchHit EnsureWarehouseViaMenu(InputSession sess, Rectangle client, ref ColorImage img)
    {
        double cached = AppSettings.I.UiScale;
        MatchHit wh = FindWhButton(img, client, cached);
        if (wh.Score >= 0.6) return wh;
        EnsureMenuOpen(sess, client, ref img);
        Native.MoveTo(client.X + 20, client.Y + 20);
        Thread.Sleep(250);
        using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
        Rectangle hero = new Rectangle((int)(client.Width * 0.2), (int)(client.Height * 0.35), (int)(client.Width * 0.55), (int)(client.Height * 0.65));
        double[] sc = new double[] { 1.0, 0.5, 2.0, 1.05, 0.95 };
        for (int attempt = 0; attempt < 2 && wh.Score < 0.6; attempt++)
        {
            MatchHit mb = Matcher.Find(img, TplMenuWh, hero, sc, 3, 2);
            if (mb.Score < 0.7) { Log("未找到菜单中的仓库按钮（" + mb.Score.ToString("0.00") + "）。"); break; }
            sess.Click(client.X + mb.X + mb.W / 2, client.Y + mb.Y + mb.H / 2, false);
            Thread.Sleep(700);
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            wh = FindWhButton(img, client, cached);
        }
        if (wh.Score >= 0.6)
        {
            AppSettings.I.UiScale = UiGeometry.ToBaseScale(wh.Scale);
            AppSettings.Save(System.Windows.Forms.Application.StartupPath);
        }
        return wh;
    }

    private static MatchHit EnsureWarehouse(InputSession sess, Rectangle client, ref ColorImage img)
    {
        MatchHit wh = FindWhButton(img, client, AppSettings.I.UiScale);
        if (wh.Score < 0.6) wh = EnsureWarehouseViaMenu(sess, client, ref img);
        return wh;
    }

    // ---------------- 自动开箱 ----------------
    // 主循环默认使用：不检测宝箱，直接按空格开箱（定时足够长，保证有箱子）。
    public static bool OpenChestsDirect()
    {
        IntPtr game = FindGame();
        if (game == IntPtr.Zero) { Log("未找到游戏窗口（TaskBarHero）。"); return false; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { Log("无法把游戏窗口切到前台（直接按空格开箱）。"); sess.Dispose(); return false; }
        try
        {
            sess.SpaceKey();
            Thread.Sleep(700);
            Log("主循环：已直接按空格开箱（不检测宝箱）。");
            return true;
        }
        finally { sess.Dispose(); }
    }

    // 旧版自动开箱：先检测到未开宝箱再按空格；移至设置页，默认不启用。
    public static bool OpenChests()
    {
        if (!TplLoaded || TplChest == null) return false;
        IntPtr h; InputSession sess;
        IntPtr game = FindGame();
        if (game == IntPtr.Zero) { Log("未找到游戏窗口（TaskBarHero）。"); return false; }
        Rectangle client = Native.ClientOnScreen(game);
        ColorImage img = Capture(client, out h, out sess);
        if (img == null) return false;
        try
        {
            Rectangle reg = new Rectangle((int)(client.Width * 0.25), (int)(client.Height * 0.55), (int)(client.Width * 0.5), (int)(client.Height * 0.45));
            double[] sc = new double[] { 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.1, 1.2 };
            MatchHit hc = Matcher.Find(img, TplChest, reg, sc, 3, 2);
            if (hc.Score >= 0.7)
            {
                sess.SpaceKey();
                Thread.Sleep(700);
                Log("检测到未开宝箱（置信度 " + hc.Score.ToString("0.00") + "），已按空格全部开启。");
                return true;
            }
            Log("未检测到未开宝箱（最高置信度 " + hc.Score.ToString("0.00") + "）。");
            return false;
        }
        finally { sess.Dispose(); }
    }

    // ---------------- DLC 材料仓自动存 ----------------
    // 统计当前可见背包区域内的材料件数；-1 表示无法读取背包（常用于确认 DLC 材料页转移是否完成）
    public static int CountVisibleBagMaterials(out string diag)
    {
        diag = "";
        IntPtr game = FindGame();
        if (game == IntPtr.Zero) { diag = "no game"; return -1; }
        Rectangle client = Native.ClientOnScreen(game);
        try
        {
            string tdir = Path.Combine(System.Windows.Forms.Application.StartupPath, "templates");
            BagScanner.Init(System.Windows.Forms.Application.StartupPath, tdir);
            ColorImage img;
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            double ts; int tx, ty;
            List<BagTile> tiles = BagScanner.Scan(img, out diag, out ts, out tx, out ty);
            if (tiles == null) return -1;
            int top = ty - (int)Math.Round(135 * ts);
            int n = 0;
            foreach (BagTile t in tiles)
                if (t.Category == "material" && t.IconY >= top) n++;
            return n;
        }
        catch (Exception ex) { diag = ex.Message; return -1; }
    }

    // 绿色材料页 + 仓库<背包>：移动后扫描可见背包确认；有残留则重试一次并报告
    // 绿色 DLC 材料页安全校验：当前可用的所有普通仓库页（1~PageCount，最多7页）都必须未被选中，否则不能点击「仓库<背包」
    public static bool IsDlcMaterialPageSelected(ColorImage img, MatchHit wh, out string diag)
    {
        diag = "";
        if (img == null || wh.Score < 0.5) { diag = "no warehouse"; return false; }
        for (int i = 1; i <= AppSettings.I.PageCount; i++)
        {
            MatchHit h; bool selected;
            if (!FindWarehousePageDigit(img, wh, i, out h, out selected)) { diag = "page " + i + " tab not found"; return false; }
            if (selected) { diag = "page " + i + " still selected"; return false; }
        }
        return true;
    }

    public static bool MoveDlcMaterials(InputSession sess, Rectangle client, MatchHit wh)
    {
        double s = wh.Scale;
        int tries = 0;
        while (true)
        {
            int gx = client.X + wh.X + (int)Math.Round(-242.0 * s);
            int gy = client.Y + wh.Y + (int)Math.Round(-658.0 * s);
            sess.Click(gx, gy, false);
            Thread.Sleep(350);
            // 必须在确认绿色材料页已选中后才允许点击「仓库<背包」，否则整包物品可能被存进普通页
            ColorImage chk;
            using (Bitmap bmp = Native.Capture(client)) chk = ColorImage.FromBitmap(bmp);
            string gdiag;
            if (!IsDlcMaterialPageSelected(chk, wh, out gdiag))
            {
                Log("DLC 材料仓：当前未确认选中绿色材料页（" + gdiag + "），已中止，不点击「仓库 < 背包」。");
                return false;
            }
            sess.Click(client.X + wh.X + wh.W / 2, client.Y + wh.Y + wh.H / 2, false);
            Thread.Sleep(800);
            string vd;
            int left = CountVisibleBagMaterials(out vd);
            if (left == 0)
            {
                Log("DLC 材料仓：已点击绿色材料页并执行「仓库 < 背包」，确认可见背包中已无材料。");
                return true;
            }
            if (left < 0)
            {
                Log("DLC 材料仓：已执行「仓库 < 背包」，但无法确认可见背包材料（" + vd + "）。");
                return false;
            }
            if (tries >= 1)
            {
                Log("DLC 材料仓：重试后可见背包中仍有 " + left + " 件材料未移入（材料页可能已满，或该材料不能进绿色材料页）。");
                return false;
            }
            Log("DLC 材料仓：第一次转移后可见背包中仍有 " + left + " 件材料，等待后重试。");
            tries++;
            Thread.Sleep(500);
        }
    }

    // 识别仓库页签上的数字：page=1..7；selected=true 表示该页当前处于选中状态
    public static bool FindWarehousePageDigit(ColorImage img, MatchHit wh, int page, out MatchHit hit, out bool selected)
    {
        hit = new MatchHit();
        selected = false;
        if (img == null || page < 1 || page > 7 || wh.Score < 0.5) return false;
        Tpl on = TplWhPageOn[page], off = TplWhPageOff[page];
        if (on == null || off == null) return false;
        double ws = wh.Scale;
        if (ws < 0.1) ws = 0.5;
        int rx = wh.X - (int)Math.Round(300 * ws);
        int ry = wh.Y - (int)Math.Round(700 * ws);
        // 7 页时页签排到右侧第 7 个，搜索区域必须覆盖整排页签（用于回退）。
        int rw = (int)Math.Round(640 * ws);
        int rh = (int)Math.Round(100 * ws);
        Rectangle regWide = new Rectangle(rx, ry, rw, rh);
        // 先按基准确认每页页签的固定位置，只在对应页签附近匹配，避免选中高亮把相邻页误判成自己。
        // 基准 970x892 下页签中心从 x=73 开始、间距 36；仓库锚点 wh.X=153、wh.Scale=0.5。
        double geomF = ws / 0.5;
        double expectedCenter = wh.X + (-80.0 + 36.0 * (page - 1)) * geomF;
        int half = (int)Math.Round(28 * geomF);
        int narrowX = (int)Math.Round(expectedCenter) - half;
        Rectangle reg = new Rectangle(narrowX, ry, half * 2, rh);
        double[] sc = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 };
        MatchHit hon = Matcher.Find(img, on, reg, sc, 1, 1);
        MatchHit hoff = Matcher.Find(img, off, reg, sc, 1, 1);
        if (Math.Max(hon.Score, hoff.Score) < 0.85)
        {
            // 未知倍率/布局变化时保留原来的整排搜索作为回退。
            hon = Matcher.Find(img, on, regWide, sc, 1, 1);
            hoff = Matcher.Find(img, off, regWide, sc, 1, 1);
        }
        if (Math.Max(hon.Score, hoff.Score) < 0.85) return false;
        if (hon.Score >= hoff.Score) { hit = hon; selected = true; }
        else { hit = hoff; selected = false; }
        return true;
    }

    // 通过识别页签数字来切换仓库页；切换后复查选中状态
    public static bool SelectWarehousePage(InputSession sess, Rectangle client, MatchHit wh, int page, out string diag)
    {
        diag = "";
        if (page < 1 || page > 7) { diag = "invalid page"; return false; }
        if (page > AppSettings.I.PageCount)
        {
            diag = "第" + page + "页需要仓库DLC（当前仅" + AppSettings.I.PageCount + "页，DLC" + (AppSettings.I.WarehouseDlcBought ? "已勾选" : "未勾选") + "）";
            return false;
        }
        ColorImage img;
        using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
        MatchHit hit; bool selected;
        if (!FindWarehousePageDigit(img, wh, page, out hit, out selected)) { diag = "page digit not found"; return false; }
        if (selected) { diag = "already selected"; return true; }
        int x = client.X + hit.X + hit.W / 2;
        int y = client.Y + wh.Y - (int)Math.Round(642 * wh.Scale);
        sess.Click(x, y, false);
        Thread.Sleep(350);
        using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
        if (!FindWarehousePageDigit(img, wh, page, out hit, out selected)) { diag = "digit lost after click"; return false; }
        if (!selected) { diag = "not selected after click"; return false; }
        diag = "selected";
        return true;
    }

    // 点击仓库面板右下角「仓库<背包」右侧的排序按钮，让同品质物品排在一起
    public static bool ClickWarehouseSort(InputSession sess, Rectangle client, MatchHit wh)
    {
        if (wh.Score < 0.5) return false;
        double ws = wh.Scale; if (ws < 0.1) ws = 0.5;
        int sx = client.X + wh.X + (int)Math.Round(264 * ws);
        int sy = client.Y + wh.Y + (int)Math.Round(24 * ws);
        sess.Click(sx, sy, false);
        Thread.Sleep(1200);
        return true;
    }

    public static bool DlcMaterialStore()
    {
        if (!TplLoaded || TplWhBtn == null) return false;
        IntPtr game = FindGame();
        if (game == IntPtr.Zero) { Log("未找到游戏窗口（TaskBarHero）。"); return false; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { Log("无法把游戏窗口切到前台。"); sess.Dispose(); return false; }
        try
        {
            Thread.Sleep(350);
            ColorImage img;
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            MatchHit wh = EnsureWarehouse(sess, client, ref img);
            if (wh.Score < 0.6)
            {
                Log("未找到仓库面板（仓库<背包 按钮），跳过材料存放。若背包已满，游戏会用 INVENTORY FULL 遮住底部仓库图标，请先腾出一个背包格。");
                return false;
            }
            // 绿色材料页签：相对 仓库<背包 按钮的归一化偏移（来自参考截图）
            return MoveDlcMaterials(sess, client, wh);
        }
        catch (Exception ex) { Log("材料仓操作异常: " + ex.Message); return false; }
        finally { sess.Dispose(); }
    }

    public static void RunCycleOnce()
    {
        lock (AutomationGate)
        {
            RunCycleOnceCore();
        }
    }

    private static void RunCycleOnceCore()
    {
        ResetStop();
        if (!ShouldStop())
        {
            if (AppSettings.I.ChestDetectEnabled) OpenChests();
            else OpenChestsDirect();
        }
        if (AppSettings.I.DlcBought && AppSettings.I.DlcMaterialAutoStore && !ShouldStop()) DlcMaterialStore();
        bool anyRule = false;
        for (int i = 0; i < AppSettings.I.PageCount; i++)
            if (!AppSettings.I.Pages[i].IsEmpty) anyRule = true;
        if (AppSettings.I.StoreInMainLoop && (anyRule || AppSettings.I.DlcBought) && !ShouldStop()) WarehouseSorter.Run();
        if ((anyRule || AppSettings.I.DlcBought) && AppSettings.I.ProcessAfterStore && !ShouldStop())
        {
            string pr = Processor.RunConfiguredDestroy();
            Engine.Log("仓库存放后处理：" + pr + "；" + Processor.LastDiag);
        }
        bool anyAuto = false;
        foreach (Plan pl in PlanStore.Plans) if (pl.Enabled) anyAuto = true;
        if (anyAuto && !ShouldStop())
        {
            int ar = Processor.RunAutoSynth();
            Engine.Log("自动合成：" + ar + " 次；" + Processor.LastDiag);
        }
        // 主循环最后一步：若启用“纳入主循环”，只做一次裂隙检测/点击，不进入独立检测时长。
        if (AppSettings.I.RiftInMainLoop && !ShouldStop())
        {
            RiftDetector.MainLoopStep();
        }
    }
}

