using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;

// 魔方操控：模式切换（合成/炼金术/腐蚀）、校验「包含仓库物品」未勾选
public static class Processor
{
    public static string LastDiag = "";
    public static bool Run(string modeZh) { return Run(modeZh, false); }
    public static bool Run(string modeZh, bool dryRun) { return Run(modeZh, dryRun, false); }

    private static Tpl L(string name)
    {
        return Tpl.Load(Path.Combine(Path.Combine(System.Windows.Forms.Application.StartupPath, "templates"), name));
    }

    // 魔方顶部功能顺序：合成/炼金术/腐蚀/制作/装饰/雕刻/铭文/移除/供奉/调谐。
    private static readonly string[] ModeNames = { "合成", "炼金术", "腐蚀", "制作", "装饰", "雕刻", "铭文", "移除", "供奉", "调谐" };
    private static readonly string[] ModeButtonFiles = {
        "mode_synth_live.png", "mode_alchemy_live.png", "mode_corrode_live.png", "mode_craft_live.png",
        "mode_decor_live.png", "mode_carve_live.png", "mode_inscribe_live.png", "mode_remove_live.png",
        "mode_offer_live.png", "mode_tune_live.png" };

    private static string DetectModeByButton(ColorImage img, Rectangle cube, out MatchHit best)
    {
        double[] sc = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 };
        best = new MatchHit(); best.Score = -2;
        string cur = null;
        for (int i = 0; i < ModeButtonFiles.Length; i++)
        {
            MatchHit mh = Matcher.Find(img, L(ModeButtonFiles[i]), cube, sc, 4, 2);
            if (mh.Score > best.Score) { best = mh; cur = ModeNames[i]; }
        }
        return cur;
    }

    private static string DetectMode(ColorImage img, Rectangle cube, out MatchHit best)
    {
        // 先用顶部功能按钮左侧小图标识别；10项都有独立图标，可避免“制作”等新按钮被完整模板误判成合成。
        MatchHit iconBest; double iconScale; int iconCx, iconCy;
        string iconMode = DetectModeByIcon(img, cube, out iconBest, out iconScale, out iconCx, out iconCy);
        MatchHit btnBest;
        string btnMode = DetectModeByButton(img, cube, out btnBest);
        if (iconMode != null)
        {
            if (iconMode == btnMode)
            {
                // 图标和完整按钮（含文字）指向同一模式时取较高分。
                best = (btnBest.Score > iconBest.Score) ? btnBest : iconBest;
                return iconMode;
            }
            // 两路不一致：保留图标名称，但把置信度降到低档，迫使调用方打开模式列表，
            // 用选中勾再做一次复核；不能仅凭其中一路直接跳过切换。
            best = iconBest;
            if (iconBest.Score >= 0.60 && btnBest.Score >= 0.60) best.Score = 0.5;
            return iconMode;
        }
        // 图标模板不可用时，退回原完整按钮模板识别。
        best = btnBest;
        return btnMode;
    }

    private static bool IsListOpen(ColorImage img, Rectangle cube, out MatchHit hit)
    {
        hit = Matcher.Find(img, L("list_tail.png"), cube, new double[] { 0.95, 1.0, 1.05 }, 4, 2);
        if (hit.Score >= 0.65) return true;
        // 选中项在列表下部时，选中行的橙色高亮会覆盖 list_tail 模板，tail 分会降到约0.50。
        // 绿色勾只在展开列表的选中行出现，用它作为第二信号，避免把已展开的列表误判为关闭。
        double s; int boxCx, boxCy;
        MatchHit mt;
        if (!TitleToBoxCenter(img, cube, out s, out boxCx, out boxCy, out mt)) return false;
        Rectangle reg = new Rectangle(
            boxCx - (int)Math.Round(80 * s),
            boxCy + (int)Math.Round(12 * s),
            (int)Math.Round(60 * s),
            (int)Math.Round(270 * s));
        MatchHit chk = Matcher.Find(img, L("mode_check.png"), reg, new double[] { 1.0 }, 1, 1);
        if (chk.Score >= 0.75) { hit = chk; return true; }
        return false;
    }

    // 用「魔方」标题定位模式框中心
    private static bool TitleToBoxCenter(ColorImage img, Rectangle cube, out double s, out int boxCx, out int boxCy, out MatchHit mt)
    {
        double[] sc = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 };
        mt = Matcher.Find(img, L("cube_title2.png"), cube, sc, 4, 2);
        s = 1; boxCx = 0; boxCy = 0;
        if (mt.Score < 0.7) return false;
        s = mt.Scale;
        boxCx = mt.X + mt.W / 2 + (int)Math.Round(-50.5 * s);
        boxCy = mt.Y + mt.H / 2 + (int)Math.Round(49 * s);
        return true;
    }

    // 识别顶部模式按钮左侧的小图标；图标模板为 26×26（1×），按当前模式框定位小范围搜索。
    private static string DetectModeByIcon(ColorImage img, Rectangle cube, out MatchHit best, out double s, out int boxCx, out int boxCy)
    {
        best = new MatchHit();
        best.Score = -2;
        s = 1; boxCx = 0; boxCy = 0;
        MatchHit mt;
        if (!TitleToBoxCenter(img, cube, out s, out boxCx, out boxCy, out mt)) return null;
        Rectangle reg = new Rectangle(
            boxCx - (int)Math.Round(85 * s),
            boxCy - (int)Math.Round(25 * s),
            (int)Math.Round(70 * s),
            (int)Math.Round(50 * s));
        double[] sc = new double[] { 1.0 };
        string cur = null;
        for (int i = 0; i < ModeNames.Length; i++)
        {
            MatchHit mh = Matcher.Find(img, L("mode_icon_" + i + ".png"), reg, sc, 1, 1);
            if (mh.Score > best.Score) { best = mh; cur = ModeNames[i]; }
        }
        if (cur == null || best.Score < 0.60) return null;
        // 后续点选的是模式框中心和下拉行，不是图标中心；这里换成模式框中心的几何信息。
        best.X = boxCx; best.Y = boxCy; best.W = 0; best.H = 0; best.Scale = s;
        return cur;
    }

    private static int ModeIndex(string zh)
    {
        if (zh == "合成") return 0;
        if (zh == "炼金术") return 1;
        if (zh == "腐蚀") return 2;
        if (zh == "制作") return 3;
        return -1;
    }

    // 在已展开的列表中找到高亮（当前选中）行
    private static int HighlightedRow(ColorImage img, int boxCx, int boxCy, double s)
    {
        int best = -1; double bestBright = -1;
        for (int i = 0; i < 10; i++)
        {
            int cy = boxCy + (int)Math.Round((28 + 26 * i) * s);
            int x0 = boxCx - (int)Math.Round(60 * s), x1 = boxCx + (int)Math.Round(50 * s);
            int y0 = cy - (int)Math.Round(7 * s), y1 = cy + (int)Math.Round(7 * s);
            if (x0 < 0 || y0 < 0 || x1 >= img.W || y1 >= img.H) continue;
            double sum = 0; int n = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int idx = y * img.W + x;
                    sum += img.R[idx] + img.G[idx] + img.B[idx];
                    n++;
                }
            double b = n > 0 ? sum / n : 0;
            if (b > bestBright) { bestBright = b; best = i; }
        }
        return best;
    }

    // 在已展开的列表里用选中行左侧的绿色勾确定当前项。勾会替换选中项图标；找不到时由亮度法兜底。
    private static int CheckedRow(ColorImage img, int boxCx, int boxCy, double s, out MatchHit hit)
    {
        hit = new MatchHit(); hit.Score = -2;
        Rectangle reg = new Rectangle(
            boxCx - (int)Math.Round(80 * s),
            boxCy + (int)Math.Round(12 * s),
            (int)Math.Round(60 * s),
            (int)Math.Round(270 * s));
        hit = Matcher.Find(img, L("mode_check.png"), reg, new double[] { 1.0 }, 1, 1);
        if (hit.Score < 0.75) return -1;
        double cy = (hit.Y + hit.H / 2.0 - boxCy) / s;
        int idx = (int)Math.Round((cy - 28) / 26.0);
        if (idx < 0 || idx > 9) return -1;
        return idx;
    }

    public static bool SwitchMode(InputSession sess, Rectangle client, string targetZh)
    {
        int tidx = ModeIndex(targetZh);
        if (tidx < 0) return false;
        Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
        ColorImage img;
        img = CaptureNeutral(client);
        MatchHit listHit;
        bool listOpen = IsListOpen(img, cube, out listHit);
        double s; int boxCx, boxCy;
        int curIdx = -1;

        if (listOpen)
        {
            LastDiag = "list=open";
            MatchHit mt;
            if (!TitleToBoxCenter(img, cube, out s, out boxCx, out boxCy, out mt)) { LastDiag += "; no title"; return false; }
            curIdx = HighlightedRow(img, boxCx, boxCy, s);
            MatchHit checkHit;
            int checkIdx = CheckedRow(img, boxCx, boxCy, s, out checkHit);
            LastDiag += "; currentIdx=" + curIdx + " checkIdx=" + checkIdx + "(" + checkHit.Score.ToString("0.00") + ") title=" + mt.Score.ToString("0.00");
            if (checkIdx >= 0) curIdx = checkIdx;
            if (curIdx == tidx)
            {
                // 已经是目标模式：点标题关闭列表
                sess.Click(client.X + mt.X + mt.W / 2, client.Y + mt.Y + mt.H / 2, false);
                Thread.Sleep(450);
                return true;
            }
        }
        else
        {
            MatchHit best;
            string cur = DetectMode(img, cube, out best);
            // “制作”等非目标功能按钮和合成模板外框相似（制作约0.84）；旧阈值0.75会误判成合成并跳过切换。
            // 目标模式本身应接近1.0，因此只有高置信度才允许直接跳过切换。
            if (best.Score >= 0.90 && cur == targetZh)
            {
                LastDiag = "mode=" + cur + " (already)";
                return true;
            }
            if (best.Score >= 0.75)
            {
                s = best.Scale; boxCx = best.X + best.W / 2; boxCy = best.Y + best.H / 2;
                LastDiag = "beforeSwitch=" + cur + "(" + best.Score.ToString("0.00") + ")";
            }
            else
            {
                MatchHit mt;
                if (!TitleToBoxCenter(img, cube, out s, out boxCx, out boxCy, out mt)) { LastDiag = "mode unknown & no title"; return false; }
                LastDiag = "beforeSwitch=other title=" + mt.Score.ToString("0.00");
            }
            sess.Click(client.X + boxCx, client.Y + boxCy, false);
            Thread.Sleep(450);
            img = CaptureNeutral(client);
            if (!IsListOpen(img, cube, out listHit))
            {
                LastDiag += "; list did not open (" + listHit.Score.ToString("0.00") + ")";
                return false;
            }
        }

        int ox = client.X + boxCx + (int)Math.Round(5 * s);
        int oy = client.Y + boxCy + (int)Math.Round((28 + 26 * tidx) * s);
        sess.Click(ox, oy, false);
        Thread.Sleep(600);
        img = CaptureNeutral(client);
        MatchHit listAfter;
        if (IsListOpen(img, cube, out listAfter))
        {
            // 点中本来就选中的模式时，列表不会自动收起（1.25×下常见），会挡住公文包控件。
            // 点标题关闭列表后再验证，保证后续公文包/处理步骤能正常读取。
            MatchHit mtClose;
            if (TitleToBoxCenter(img, cube, out s, out boxCx, out boxCy, out mtClose))
            {
                sess.Click(client.X + mtClose.X + mtClose.W / 2, client.Y + mtClose.Y + mtClose.H / 2, false);
                Thread.Sleep(450);
                img = CaptureNeutral(client);
            }
        }

        // 验证
        img = CaptureNeutral(client);
        MatchHit vb;
        string cur2 = DetectMode(img, cube, out vb);
        LastDiag += "; afterSwitch=" + cur2 + "(" + vb.Score.ToString("0.00") + ")";
        if (vb.Score < 0.75 || cur2 != targetZh)
        {
            Engine.Log("模式切换复查失败：期望 " + targetZh + "，识别为 " + cur2 + "（" + vb.Score.ToString("0.00") + "）。");
            return false;
        }
        Engine.Log("已切换魔方模式为：" + targetZh + "。");
        return true;
    }

    public static bool Run(string modeZh, bool dryRun, bool unused)
    {
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) { Engine.Log("未找到游戏窗口（TaskBarHero）。"); return false; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { Engine.Log("无法把游戏窗口切到前台。"); sess.Dispose(); return false; }
        try
        {
            Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
            ColorImage img;
            img = CaptureNeutral(client);
            MatchHit listHit;
            bool listOpen = IsListOpen(img, cube, out listHit);
            MatchHit best = new MatchHit();
            string cur = listOpen ? "" : DetectMode(img, cube, out best);
            bool ok = false;
            if (!listOpen && cur == modeZh && best.Score >= 0.90) ok = true;
            if (!ok) ok = SwitchMode(sess, client, modeZh);
            if (!ok) return false;

            img = CaptureNeutral(client);
            string incName = modeZh == "合成" ? "include_synth_live.png" : modeZh == "炼金术" ? "include_alchemy.png" : "include_corrode.png";
            MatchHit inc = Matcher.Find(img, L(incName), cube, new double[] { 0.95, 1.0, 1.05 }, 4, 2);
            LastDiag += "; anchor=" + inc.Score.ToString("0.00");
            if (inc.Score < 0.7)
            {
                Engine.Log("剩余物品处理：未找到魔方按钮区（" + inc.Score.ToString("0.00") + "），已中止。");
                return false;
            }
            if (!ConfirmIncludeUnchecked(sess, client, cube))
            {
                LastDiag += "; include not confirmed";
                return false;
            }
            if (dryRun)
            {
                Engine.Log("（干跑）模式=" + modeZh + "，包含仓库物品未勾选已确认。");
                return true;
            }
            Engine.Log("炼金术/腐蚀 需要按品质逐件识别并从背包右键放入魔方，该流程尚未启用；已中止，不会用自动填充误消耗物品。");
            return false;
        }
        catch (Exception ex) { Engine.Log("剩余物品处理异常: " + ex.Message); return false; }
        finally { sess.Dispose(); }
    }

    // 尝试打开魔方（英雄面板底部第 4 个圆形按钮）
    public static bool EnsureCubeOpen(InputSession sess, Rectangle client)
    {
        Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
        double[] sc = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 };
        for (int attempt = 0; attempt < 3; attempt++)
        {
            ColorImage img;
            img = CaptureNeutral(client);
            MatchHit mt = Matcher.Find(img, L("cube_title2.png"), cube, sc, 3, 2);
            if (mt.Score >= 0.7) return true;
            Rectangle hero = new Rectangle((int)(client.Width * 0.2), (int)(client.Height * 0.35), (int)(client.Width * 0.55), (int)(client.Height * 0.65));
            MatchHit mo = Matcher.Find(img, L("cube_open.png"), hero, new double[] { 1.0, 0.5, 2.0 }, 3, 2);
            if (mo.Score < 0.7)
            {
                if (Engine.EnsureMenuOpen(sess, client, ref img))
                    mo = Matcher.Find(img, L("cube_open.png"), hero, new double[] { 1.0, 0.5, 2.0 }, 3, 2);
            }
            if (mo.Score < 0.7) { LastDiag = "cube closed & no cube button (" + mo.Score.ToString("0.00") + ")"; return false; }
            sess.Click(client.X + mo.X + mo.W / 2, client.Y + mo.Y + mo.H / 2, false);
            Thread.Sleep(800);
        }
        return false;
    }

    // 贸易船、方块互斥：打开贸易船前先检查方块是否打开；已打开就点标题栏 X 关闭并复核。
    public static bool EnsureCubeClosed(InputSession sess, Rectangle client, out bool wasOpen, out string diag)
    {
        wasOpen = false; diag = "";
        Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
        double[] sc = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 };
        for (int attempt = 0; attempt < 3; attempt++)
        {
            ColorImage img = CaptureNeutral(client);
            MatchHit mt = Matcher.Find(img, L("cube_title2.png"), cube, sc, 3, 2);
            if (mt.Score < 0.7) return true;
            wasOpen = true;
            sess.Click(client.X + mt.X + (int)Math.Round(198 * mt.Scale), client.Y + mt.Y + (int)Math.Round(34 * mt.Scale), false);
            Thread.Sleep(650);
        }
        ColorImage check = CaptureNeutral(client);
        MatchHit rem = Matcher.Find(check, L("cube_title2.png"), cube, sc, 3, 2);
        if (rem.Score < 0.7) return true;
        diag = "方块窗口未能关闭（title=" + rem.Score.ToString("0.00") + "）";
        return false;
    }

    // 功能三：炼金术/腐蚀（只处理背包，按类别+品质逐件右键放入魔方，再执行）
    private static int _busyProc;
    public static bool BusyProc { get { return _busyProc != 0; } }
    public static bool ServerLinkLost;

    private static ColorImage CaptureNeutral(Rectangle client)
    {
        Native.MoveTo(client.X + 20, client.Y + 20);
        Thread.Sleep(300);
        using (Bitmap bmp = Native.Capture(client)) return ColorImage.FromBitmap(bmp);
    }

    // 等待结果时使用：只截图，不移动鼠标，避免反复抢鼠标/收起游戏提示。
    private static ColorImage CaptureNoMove(Rectangle client)
    {
        using (Bitmap bmp = Native.Capture(client)) return ColorImage.FromBitmap(bmp);
    }

    // 按设置分别执行腐蚀/炼金（同一模式可同时处理装备和饰品）
    // 合成魔方的等级段下拉检测：当前选中行有明显橙色高亮，且 9 行文字都在
    private static bool DetectLevelMenu(ColorImage img, MatchHit title, out int selectedRow, out int brightRows)
    {
        selectedRow = -1; brightRows = 0;
        double sc = title.Scale;
        int maxOrange = 0;
        for (int i = 0; i < 9; i++)
        {
            int cy = title.Y + (int)Math.Round((95 + 26.5 * i) * sc);
            int x0 = title.X + (int)Math.Round(112 * sc), x1 = title.X + (int)Math.Round(202 * sc);
            int y0 = cy - (int)Math.Round(7 * sc), y1 = cy + (int)Math.Round(7 * sc);
            int bright = 0;
            for (int yy = Math.Max(0, y0); yy <= Math.Min(img.H - 1, y1); yy++)
                for (int xx = Math.Max(0, x0); xx <= Math.Min(img.W - 1, x1); xx++)
                {
                    int idx = yy * img.W + xx;
                    if (Math.Max(img.R[idx], Math.Max(img.G[idx], img.B[idx])) > 110) bright++;
                }
            if (bright >= 40) brightRows++;
            int ox0 = title.X + (int)Math.Round(103 * sc), ox1 = title.X + (int)Math.Round(211 * sc);
            int oy0 = cy - (int)Math.Round(12 * sc), oy1 = cy + (int)Math.Round(12 * sc);
            int orange = 0;
            for (int yy = Math.Max(0, oy0); yy <= Math.Min(img.H - 1, oy1); yy++)
                for (int xx = Math.Max(0, ox0); xx <= Math.Min(img.W - 1, ox1); xx++)
                {
                    int idx = yy * img.W + xx;
                    int r = img.R[idx], g = img.G[idx], b = img.B[idx];
                    if (r > 120 && g > 55 && r > b + 30) orange++;
                }
            if (orange > maxOrange) { maxOrange = orange; selectedRow = i; }
        }
        if (brightRows < 7 || maxOrange < 250) { selectedRow = -1; return false; }
        return true;
    }

    // 关闭等级段下拉并确认已关闭（等级切换后若菜单还开着，自动填充点击会只关菜单）
    private static bool CloseLevelMenuIfOpen(InputSession sess, Rectangle client, MatchHit title)
    {
        double sc = title.Scale;
        int bx = client.X + title.X + (int)Math.Round(155 * sc);
        int by = client.Y + title.Y + (int)Math.Round(71 * sc);
        int tx = client.X + title.X + (int)Math.Round(70 * sc);
        int ty = client.Y + title.Y + (int)Math.Round(8 * sc);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            ColorImage img = CaptureNeutral(client);
            int sel, brows;
            if (!DetectLevelMenu(img, title, out sel, out brows)) return true;
            if (attempt < 2) sess.Click(bx, by, false);
            else sess.Click(tx, ty, false);
            Thread.Sleep(350);
        }
        ColorImage last = CaptureNeutral(client);
        int s2, b2;
        return !DetectLevelMenu(last, title, out s2, out b2);
    }

    // 合成前按「装备」设置切换等级段；饰品不参与合成
    private static bool SetSynthLevelSegment(InputSession sess, Rectangle client, MatchHit title, int tier)
    {
        if (tier < 1) tier = 1;
        if (tier > 9) tier = 9;
        double sc = title.Scale;
        int bx = client.X + title.X + (int)Math.Round(155 * sc);
        int by = client.Y + title.Y + (int)Math.Round(71 * sc);
        int rx = client.X + title.X + (int)Math.Round(154 * sc);
        int row1y = client.Y + title.Y + (int)Math.Round(95 * sc);
        double step = 26.5 * sc;
        ColorImage img = CaptureNeutral(client);
        int sel, brows;
        bool open = DetectLevelMenu(img, title, out sel, out brows);
        if (!open)
        {
            sess.Click(bx, by, false);
            Thread.Sleep(350);
            img = CaptureNeutral(client);
            open = DetectLevelMenu(img, title, out sel, out brows);
            if (!open) { Engine.Log("合成：等级段下拉没有打开，已中止，避免用错等级段。"); return false; }
        }
        if (sel == tier - 1)
        {
            // 已经选中目标段；再点同一行游戏不会关闭下拉，直接关菜单
            if (!CloseLevelMenuIfOpen(sess, client, title))
            {
                Engine.Log("合成：等级段下拉未能关闭，已中止，避免影响自动填充。");
                return false;
            }
            Thread.Sleep(300);
            Engine.Log("合成：等级段已是 " + AppData.TierNames[tier - 1] + "，无需切换。");
            return true;
        }
        int ty = row1y + (int)Math.Round((tier - 1) * step);
        sess.Click(rx, ty, false);
        Thread.Sleep(450);
        img = CaptureNeutral(client);
        int selAfter, brAfter;
        if (DetectLevelMenu(img, title, out selAfter, out brAfter))
        {
            // 没选中（菜单还开着），再点一次目标行
            sess.Click(rx, ty, false);
            Thread.Sleep(450);
        }
        // 重新打开复查当前高亮行
        sess.Click(bx, by, false);
        Thread.Sleep(350);
        img = CaptureNeutral(client);
        int sel2, br2;
        bool open2 = DetectLevelMenu(img, title, out sel2, out br2);
        if (!open2)
        {
            Engine.Log("合成：设置等级段后无法复查下拉，已中止，避免用错等级段。");
            return false;
        }
        if (sel2 != tier - 1)
        {
            CloseLevelMenuIfOpen(sess, client, title);
            Engine.Log("合成：等级段切换失败（期望第 " + tier + " 段，检测到第 " + (sel2 + 1) + " 段）。");
            return false;
        }
        if (!CloseLevelMenuIfOpen(sess, client, title))
        {
            Engine.Log("合成：等级段下拉未能关闭，已中止，避免影响自动填充。");
            return false;
        }
        Thread.Sleep(300);
        Engine.Log("合成：已按装备设置切换等级段为 " + AppData.TierNames[tier - 1] + "。");
        return true;
    }

    // 合成开始/恢复准备：确保魔方打开、合成模式、包含框未勾选、等级段正确。
    // 不读取背包、不清空魔方、不点“退回”；魔方中已有的不足9件保留并等待自动填充补齐。
    private static bool PrepareSynthesis(InputSession sess, Rectangle client, out MatchHit title, out MatchHit anchor, out int afx, out int afy, out int ex, out int ey)
    {
        title = new MatchHit();
        anchor = new MatchHit();
        afx = afy = ex = ey = 0;
        if (!EnsureCubeOpen(sess, client))
        {
            ColorImage chk = CaptureNeutral(client);
            if (Engine.IsServerLinkFailure(chk)) { ServerLinkLost = true; Engine.Log("合成：准备阶段检测到服务器连接警告。"); }
            LastDiag = "cube open failed";
            return false;
        }
        if (!SwitchMode(sess, client, "合成")) { LastDiag = "switch failed: " + LastDiag; return false; }
        Thread.Sleep(300);
        Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
        if (!ConfirmIncludeUnchecked(sess, client, cube)) { LastDiag += "; include not confirmed"; return false; }
        ColorImage img = CaptureNeutral(client);
        MatchHit t = Matcher.Find(img, L("cube_title2.png"), cube, new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 }, 3, 2);
        if (t.Score < 0.7) { LastDiag = "no cube title"; return false; }
        MatchHit a = new MatchHit();
        a.Scale = t.Scale;
        a.X = t.X - (int)Math.Round(12 * t.Scale);
        a.Y = t.Y + (int)Math.Round(284 * t.Scale);
        a.Score = t.Score;
        int gearTier = Math.Max(1, Math.Min(9, AppSettings.I.GearProcess.Tier));
        if (!SetSynthLevelSegment(sess, client, t, gearTier)) { LastDiag += "; level segment failed"; return false; }
        Thread.Sleep(700);
        title = t;
        anchor = a;
        afx = client.X + t.X + (int)Math.Round(2 * t.Scale);
        afy = client.Y + t.Y + (int)Math.Round(288 * t.Scale);
        ex = client.X + t.X + (int)Math.Round(143 * t.Scale);
        ey = client.Y + t.Y + (int)Math.Round(290 * t.Scale);
        return true;
    }

    private static bool CubeSlotFilled(ColorImage img, MatchHit anchor, int col, int row)
    {
        double sc = anchor.Scale;
        int size = (int)Math.Round(32 * sc);
        int ix = anchor.X + (int)Math.Round((18 + 40 * col) * sc);
        int iy = anchor.Y + (int)Math.Round((-147 + 40 * row) * sc);
        int bright = 0;
        for (int yy = 0; yy < size; yy++)
            for (int xx = 0; xx < size; xx++)
            {
                int gx = ix + xx, gy = iy + yy;
                if (gx < 0 || gy < 0 || gx >= img.W || gy >= img.H) continue;
                int idx = gy * img.W + gx;
                int mx = Math.Max(img.R[idx], Math.Max(img.G[idx], img.B[idx]));
                if (mx > 100) bright++;
            }
        return bright >= 50 * sc * sc;
    }

    private static bool AnalyzeProductSlot(ColorImage img, MatchHit anchor, int col, int row, out string grade, out string category, out string sprite, out string detail)
    {
        double sc = anchor.Scale;
        int ix = anchor.X + (int)Math.Round((18 + 3 + 40 * col) * sc);
        int iy = anchor.Y + (int)Math.Round((-147 + 1 + 40 * row) * sc);
        BagScanner.CubeSlotInfo ci = BagScanner.AnalyzeCubeSlotCube(img, ix, iy, sc);
        grade = ci.Grade;
        category = ci.Category;
        sprite = ci.Sprite;
        detail = (ci.Sprite == "" ? "图标未识别" : ci.Sprite + "/" + ci.Category)
            + " 图标=" + ci.IconScore.ToString("0.00") + " " + ci.Diag;
        return !string.IsNullOrEmpty(grade) && !string.IsNullOrEmpty(category);
    }

    private static readonly string[] CubeTypeNames = { "装备", "材料", "饰品", "圣物匣", "圣物" };
    private static readonly int[] CubeTypeRowOffsets = { 325, 351, 376, 402, 428 };

    private static int DetectTypeMenuSelected(ColorImage img, MatchHit title)
    {
        int best = -1, bestCount = 0;
        double s = title.Scale;
        int x0 = title.X - (int)Math.Round(50 * s), x1 = title.X - (int)Math.Round(22 * s);
        for (int i = 0; i < CubeTypeRowOffsets.Length; i++)
        {
            int cy = title.Y + (int)Math.Round(CubeTypeRowOffsets[i] * s);
            int y0 = cy - (int)Math.Round(8 * s), y1 = cy + (int)Math.Round(8 * s);
            int cnt = 0;
            for (int yy = Math.Max(0, y0); yy <= Math.Min(img.H - 1, y1); yy++)
                for (int xx = Math.Max(0, x0); xx <= Math.Min(img.W - 1, x1); xx++)
                {
                    int idx = yy * img.W + xx;
                    int r = img.R[idx], g = img.G[idx], b = img.B[idx];
                    if (g > 150 && g > r + 25 && g > b + 25) cnt++;
                }
            if (cnt > bestCount) { bestCount = cnt; best = i; }
        }
        return bestCount >= 5 ? best : -1;
    }

    // 关闭类别菜单并确认已关闭；已实测点击魔方标题可以收起菜单。
    private static bool CloseCubeTypeMenu(InputSession sess, Rectangle client, MatchHit title)
    {
        for (int i = 0; i < 3; i++)
        {
            ColorImage img = CaptureNeutral(client);
            if (DetectTypeMenuSelected(img, title) < 0) return true;
            sess.Click(client.X + title.X + title.W / 2, client.Y + title.Y + title.H / 2, false);
            Thread.Sleep(250);
        }
        ColorImage last = CaptureNeutral(client);
        return DetectTypeMenuSelected(last, title) < 0;
    }

    // 小三角类别切换：装备 / 材料 / 饰品 / 圣物匣 / 圣物；选中后用菜单里的绿色对勾复核。
    private static bool SelectCubeType(InputSession sess, Rectangle client, MatchHit title, string typeZh, out string diag)
    {
        diag = "";
        int target = Array.IndexOf(CubeTypeNames, typeZh);
        if (target < 0) { diag = "invalid type " + typeZh; return false; }
        double s = title.Scale;
        int tx = client.X + title.X + title.W / 2;
        int ty = client.Y + title.Y + title.H / 2;
        int ax = client.X + title.X + (int)Math.Round(64 * s);
        int ay = client.Y + title.Y + (int)Math.Round(292 * s);
        string last = "";
        for (int attempt = 0; attempt < 4; attempt++)
        {
            // 先关掉任何已展开的菜单，再点小三角打开类别菜单
            sess.Click(tx, ty, false);
            Thread.Sleep(220);
            sess.Click(ax, ay, false);
            Thread.Sleep(320);
            ColorImage img = CaptureNeutral(client);
            int cur = DetectTypeMenuSelected(img, title);
            if (cur < 0) { last = "menu not open"; continue; }
            if (cur == target)
            {
                if (!CloseCubeTypeMenu(sess, client, title)) { diag = "type menu close failed"; return false; }
                diag = "type=" + typeZh + " (already)";
                return true;
            }
            int rx = client.X + title.X + (int)Math.Round(18 * s);
            int ry = client.Y + title.Y + (int)Math.Round(CubeTypeRowOffsets[target] * s);
            sess.Click(rx, ry, false);
            Thread.Sleep(320);
            img = CaptureNeutral(client);
            int after = DetectTypeMenuSelected(img, title);
            if (after == target)
            {
                if (!CloseCubeTypeMenu(sess, client, title)) { diag = "type menu close failed"; return false; }
                diag = "type=" + typeZh + " selected";
                return true;
            }
            if (after < 0)
            {
                // 选中后菜单自动关闭：重新打开复核
                sess.Click(ax, ay, false);
                Thread.Sleep(300);
                img = CaptureNeutral(client);
                int check = DetectTypeMenuSelected(img, title);
                if (check == target)
                {
                    if (!CloseCubeTypeMenu(sess, client, title)) { diag = "type menu close failed"; return false; }
                    diag = "type=" + typeZh + " verified";
                    return true;
                }
                last = "verify got " + check;
                sess.Click(tx, ty, false);
                Thread.Sleep(220);
                continue;
            }
            last = "menu still selected " + after;
            sess.Click(tx, ty, false);
            Thread.Sleep(220);
        }
        diag = "type select failed: " + last;
        Engine.Log("魔方类别切换失败：" + diag + "。");
        return false;
    }

    // 发现上次遗留的合成结果弹窗时先确认收起，避免结果页遮挡模式切换和公文包控件。
    private static bool TryDismissExistingResult(InputSession sess, Rectangle client)
    {
        ColorImage img = CaptureNeutral(client);
        double[] dsc = new double[] { 0.95, 1.0, 1.05 };
        MatchHit res = Matcher.Find(img, L("cube_result_buttons.png"), new Rectangle(0, 0, img.W, img.H), dsc, 4, 2);
        if (res.Score < 0.8) return false;
        sess.Click(client.X + res.X + (int)Math.Round(145 * res.Scale), client.Y + res.Y + (int)Math.Round(27 * res.Scale), false);
        Thread.Sleep(700);
        return true;
    }

    // 1.4.0 新版连续合成：游戏内齿轮自动填充设置决定品质/类别，助手只负责切连续、设等级段、点执行、处理结果。
    private static int RunSynthesisProcessingContinuous(int maxRounds, string typeZh, bool useLevel, int tier)
    {
        LastDiag = "";
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) { LastDiag = "no game"; return 0; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { LastDiag = "focus failed"; sess.Dispose(); return 0; }
        try
        {
            if (TryDismissExistingResult(sess, client)) Engine.Log("剩余物品处理（合成）：发现上次遗留的结果弹窗，先点击确认。");
            if (!EnsureCubeOpen(sess, client)) { Engine.Log("剩余物品处理（" + typeZh + "）：无法打开魔方（" + LastDiag + "）。"); return 0; }
            if (!SwitchMode(sess, client, "合成")) { Engine.Log("剩余物品处理（" + typeZh + "）：模式切换失败（" + LastDiag + "）。"); return 0; }
            Thread.Sleep(300);
            Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
            string d;
            if (!EnsureBriefcaseState(sess, client, cube, false, out d)) { Engine.Log("剩余物品处理（" + typeZh + "）：无法确认公文包为只背包（" + d + "），已中止。"); LastDiag = d; return 0; }
            ColorImage img = CaptureNeutral(client);
            double[] tsc = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 };
            MatchHit title = Matcher.Find(img, L("cube_title2.png"), cube, tsc, 3, 2);
            if (title.Score < 0.7) { LastDiag = "no cube title"; Engine.Log("剩余物品处理（" + typeZh + "）：未找到魔方标题，已中止。"); return 0; }
            if (!SelectCubeType(sess, client, title, typeZh, out d)) { LastDiag = d; return 0; }
            if (useLevel)
            {
                if (!EnsureLevelUnlocked(sess, client, cube, out d)) { Engine.Log("剩余物品处理（" + typeZh + "）：等级锁未能解除（" + d + "），已中止。"); LastDiag = d; return 0; }
                img = CaptureNeutral(client);
                title = Matcher.Find(img, L("cube_title2.png"), cube, tsc, 3, 2);
                if (title.Score < 0.7) { LastDiag = "no cube title"; return 0; }
                if (!SetSynthLevelSegment(sess, client, title, tier)) { LastDiag = "level segment failed"; Engine.Log("剩余物品处理（" + typeZh + "）：等级段设置失败，已中止。"); return 0; }
            }
            if (!EnsureContinuousQualityMode(sess, client, cube, out d)) { Engine.Log("剩余物品处理（" + typeZh + "）：无法切换到连续模式（" + d + "），已中止。"); LastDiag = d; return 0; }
            img = CaptureNeutral(client);
            title = Matcher.Find(img, L("cube_title2.png"), cube, tsc, 3, 2);
            if (title.Score < 0.7) { LastDiag = "no cube title after level"; Engine.Log("剩余物品处理（" + typeZh + "）：设置后未找到魔方标题，已中止。"); return 0; }
            int execX = client.X + title.X + (int)Math.Round(142 * title.Scale);
            int execY = client.Y + title.Y + (int)Math.Round(291 * title.Scale);
            sess.Click(execX, execY, false);
            Engine.Log("剩余物品处理（" + typeZh + "合成）：已切换类别/连续并点击执行" + (useLevel ? "（等级段 " + AppData.TierNames[Math.Max(0, Math.Min(8, tier - 1))] + "）" : "（材料无等级段）") + "；等待结果弹窗。");
            double[] dsc = new double[] { 0.95, 1.0, 1.05 };
            bool resultHandled = false, noBatch = false, sawProcessing = false;
            int guard = 0, startedTick = Environment.TickCount;
            int noProcGraceMs = UiGeometry.Factor > 1.05 ? 20000 : 6000;
            while (guard++ < 2400)
            {
                if (Engine.ShouldStop()) { Engine.Log("剩余物品处理：收到 F9，停止等待（若仍在处理，请在游戏内点停止）。"); break; }
                Thread.Sleep(250);
                img = CaptureNoMove(client);
                MatchHit resHit = Matcher.Find(img, L("cube_result_buttons.png"), new Rectangle(0, 0, img.W, img.H), dsc, 4, 2);
                MatchHit nbHit = Matcher.Find(img, L("cube_no_batch.png"), new Rectangle(0, 0, img.W, img.H), dsc, 4, 2);
                MatchHit stopHit = Matcher.Find(img, L("cube_processing_stop.png"), cube, dsc, 4, 2);
                if (stopHit.Score >= 0.85) sawProcessing = true;
                if (nbHit.Score >= 0.8)
                {
                    Engine.Log("剩余物品处理（合成）：游戏提示“没有可批量处理的材料”，停止本次连续合成。");
                    noBatch = true;
                    break;
                }
                if (resHit.Score >= 0.8)
                {
                    sess.Click(client.X + resHit.X + (int)Math.Round(145 * resHit.Scale), client.Y + resHit.Y + (int)Math.Round(27 * resHit.Scale), false);
                    Engine.Log("剩余物品处理（合成）：已确认结果弹窗。");
                    resultHandled = true;
                    break;
                }
                // 没有可处理材料时游戏停在原页面，不弹结果；给一个短暂宽限，未进入连续处理就按无材料结束并继续后续类别。
                if (!sawProcessing && Environment.TickCount - startedTick > noProcGraceMs)
                {
                    Engine.Log("剩余物品处理（" + typeZh + "合成）：点击执行后未检测到连续处理状态或结果，按没有可批量处理的材料处理，继续下一步。");
                    noBatch = true;
                    LastDiag = "no batch (no processing)";
                    break;
                }
            }
            if (!resultHandled && !noBatch)
            {
                LastDiag = "timed out waiting synthesis result/no-batch";
                Engine.Log("剩余物品处理（合成）：等待结果/无材料提示超时，尚未完成，请检查游戏画面。");
                return 0;
            }
            Thread.Sleep(700);
            CloseCube(sess, client);
            if (resultHandled)
            {
                // 与旧版一致：连续合成产物直接进背包，关闭魔方后排序、按当前仓库存放规则识别并入库。
                try
                {
                    int stored = WarehouseSorter.Run();
                    Engine.Log("剩余物品处理（合成）：连续合成后已完成背包排序与仓库存放，移动 " + stored + " 件；" + WarehouseSorter.LastDiag);
                }
                catch (Exception ex) { Engine.Log("剩余物品处理（合成）：连续合成后仓库存放异常 " + ex.Message); }
            }
            LastDiag = "continuous synthesis " + (resultHandled ? "completed" : "no batch");
            return resultHandled ? 1 : 0;
        }
        catch (Exception ex) { LastDiag = "err: " + ex.Message; Engine.Log("连续合成异常: " + ex.Message); return 0; }
        finally { sess.Dispose(); }
    }

    public static int RunSynthesisProcessing(int maxRounds = 80)
    {
        if (AppSettings.I.GearProcess.Mode == "合成")
            return RunSynthesisProcessingContinuous(maxRounds, "装备", true, Math.Max(1, Math.Min(9, AppSettings.I.GearProcess.Tier)));
        if (AppSettings.I.AccProcess.Mode == "合成")
            return RunSynthesisProcessingContinuous(maxRounds, "饰品", true, Math.Max(1, Math.Min(9, AppSettings.I.AccProcess.Tier)));
        if (AppSettings.I.MaterialProcess.Mode == "合成")
            return RunSynthesisProcessingContinuous(maxRounds, "材料", false, 1);
        if (AppSettings.I.ReliquaryProcess.Mode == "合成")
            return RunSynthesisProcessingContinuous(maxRounds, "圣物匣", false, 1);
        if (AppSettings.I.RelicProcess.Mode == "合成")
            return RunSynthesisProcessingContinuous(maxRounds, "圣物", false, 1);
        Engine.Log("剩余物品处理：没有类别设置为合成，跳过。");
        return 0;
    }

    // 旧版合成模式（自动填充；只看魔方格数，正好9格才执行；已在设置/代码中保留，不再作为默认流程）
    public static int RunSynthesisProcessingLegacy(int maxRounds = 80)
    {
        LastDiag = "";
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) { LastDiag = "no game"; return 0; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { LastDiag = "focus failed"; sess.Dispose(); return 0; }
        int rounds = 0;
        if (maxRounds < 1) maxRounds = 1;
        string stop = "";
        try
        {
            ColorImage preImg = CaptureNeutral(client);
            if (Engine.IsServerLinkFailure(preImg)) { ServerLinkLost = true; LastDiag = "server link lost"; Engine.Log("合成：检测到服务器连接警告。"); return 0; }
            bool gearOn = AppSettings.I.GearProcess.Mode == "合成";
            if (!gearOn)
            {
                Engine.Log("剩余物品处理：合成模式只处理装备；请把装备设为合成（饰品可设为不处理，由仓库存放处理）。");
                return 0;
            }
            if (AppSettings.I.AccProcess.Mode == "合成")
                Engine.Log("剩余物品处理：饰品合成未启用；饰品仍按仓库存放设置处理。");
            Engine.Log("剩余物品处理（合成）：只处理装备；饰品不参与，仍由仓库存放按第3页品质规则处理。");
            BagScanner.Init(System.Windows.Forms.Application.StartupPath, Path.Combine(System.Windows.Forms.Application.StartupPath, "templates"));

            int guard = 0;
            int stuck9 = 0;
            while (guard++ < 80 && rounds < maxRounds)
            {
                if (Engine.ShouldStop()) { Engine.Log("合成：收到 F9 停止键，已停止。"); stop = "f9"; break; }
                MatchHit title, anchor;
                int afx, afy, ex, ey;
                if (!PrepareSynthesis(sess, client, out title, out anchor, out afx, out afy, out ex, out ey))
                {
                    stop = "prepare: " + LastDiag;
                    Engine.Log("合成：准备魔方失败（" + LastDiag + "），停止。");
                    break;
                }
                Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));

                if (!ConfirmIncludeUnchecked(sess, client, cube)) { stop = "include not confirmed"; break; }
                Engine.Log("合成：点击自动填充 " + afx + "," + afy);
                sess.Click(afx, afy, false);
                Thread.Sleep(1000);
                ColorImage img = CaptureNeutral(client);
                if (Engine.IsServerLinkFailure(img)) { ServerLinkLost = true; stop = "server link lost"; Engine.Log("合成：自动填充后检测到服务器连接警告。"); break; }
                int occ = CountCubeFilled(img, anchor);
                Engine.Log("合成：自动填充后魔方 " + occ + " 件。");
                if (occ == 0)
                {
                    if (!ConfirmIncludeUnchecked(sess, client, cube)) { stop = "include not confirmed"; break; }
                    Engine.Log("合成：自动填充第一次 0 件，再点一次重试。");
                    sess.Click(afx, afy, false);
                    Thread.Sleep(1200);
                    img = CaptureNeutral(client);
                    if (Engine.IsServerLinkFailure(img)) { ServerLinkLost = true; stop = "server link lost"; Engine.Log("合成：重试自动填充后检测到服务器连接警告。"); break; }
                    occ = CountCubeFilled(img, anchor);
                    Engine.Log("合成：重试自动填充后魔方 " + occ + " 件。");
                }
                if (occ == 0)
                {
                    Engine.Log("合成：自动填充没有放入任何物品，停止。");
                    stop = "autofill 0";
                    break;
                }
                if (occ < 9)
                {
                    Engine.Log("剩余物品处理（合成）：自动填充只放入 " + occ + " 件（不足 9 件），数量不足，停止，不执行合成（不读取背包）。");
                    stop = "autofill " + occ;
                    break;
                }
                if (!ConfirmIncludeUnchecked(sess, client, cube)) { stop = "include not confirmed"; break; }
                Engine.Log("合成：点击执行 " + ex + "," + ey);
                sess.Click(ex, ey, false);
                Thread.Sleep(1800);
                img = CaptureNeutral(client);
                if (Engine.IsServerLinkFailure(img)) { ServerLinkLost = true; stop = "server link lost"; Engine.Log("合成：执行后检测到服务器连接警告。"); break; }
                int after = CountCubeFilled(img, anchor);
                Engine.Log("合成：执行后魔方 " + after + " 件。");

                if (after >= 9)
                {
                    stuck9++;
                    if (stuck9 > 3)
                    {
                        Engine.Log("剩余物品处理（合成）：执行后仍为 " + after + " 件，关闭重开魔方 3 次仍无效，交给服务器恢复流程。");
                        ServerLinkLost = true;
                        stop = "after execute " + after + " repeated";
                        break;
                    }
                    Engine.Log("剩余物品处理（合成）：执行后魔方仍 " + after + " 件，关闭并重新打开魔方后继续（第 " + stuck9 + " 次）。");
                    CloseCube(sess, client);
                    Thread.Sleep(700);
                    continue;
                }
                stuck9 = 0;

                if (after > 0)
                {
                    bool unknown = false;
                    List<string[]> storeTargets = new List<string[]>();
                    for (int rr = 0; rr < 3; rr++)
                        for (int cc = 0; cc < 3; cc++)
                        {
                            if (!CubeSlotFilled(img, anchor, cc, rr)) continue;
                            string grade, category, sprite, detail;
                            if (!AnalyzeProductSlot(img, anchor, cc, rr, out grade, out category, out sprite, out detail))
                            {
                                unknown = true;
                                Engine.Log("合成产物品质未识别：" + detail);
                                continue;
                            }
                            Engine.Log("合成产物：" + sprite + " / " + category + " / 品质 " + grade);
                            if (WarehouseSorter.MatchesStorage(category, grade))
                            {
                                bool seen = false;
                                foreach (string[] st in storeTargets)
                                    if (st[0] == category && st[1] == grade && st[2] == sprite) { seen = true; break; }
                                if (!seen) storeTargets.Add(new string[] { category, grade, sprite });
                            }
                        }
                    if (unknown)
                    {
                        Engine.Log("剩余物品处理（合成）：合成产物品质未能确认，停止，保持魔方现场。");
                        stop = "product quality unknown";
                        break;
                    }
                    if (!ClearCube(sess, client, anchor))
                    {
                        Engine.Log("剩余物品处理（合成）：合成产物未能退回背包，停止。");
                        stop = "result not cleared";
                        break;
                    }
                    Engine.Log("剩余物品处理（合成）：合成产物 " + after + " 件已退回背包。");
                    if (storeTargets.Count > 0)
                    {
                        Engine.Log("剩余物品处理（合成）：产物品质符合仓库存放设置，按仓库存放规则（先排序，从第一行第一格开始）存放。");
                        // 先关闭魔方并等待界面稳定，再开仓库读背包；否则存放助手可能一时读不到刚退回背包的产物
                        CloseCube(sess, client);
                        Thread.Sleep(900);
                        int stored = 0;
                        for (int attempt = 0; attempt < 2; attempt++)
                        {
                            stored = WarehouseSorter.Run();
                            string sdiag = WarehouseSorter.LastDiag ?? "";
                            if (stored > 0) break;
                            if (sdiag.IndexOf("stop(empty)") < 0 && sdiag.IndexOf("no eligible visible") < 0 && sdiag.IndexOf("panels not open") < 0) break;
                            Engine.Log("剩余物品处理（合成）：产物存放时暂未读到匹配背包格，等待后重试。");
                            Thread.Sleep(1200);
                        }
                        Engine.Log("剩余物品处理（合成）：产物仓库存放完成，移动 " + stored + " 件；" + WarehouseSorter.LastDiag);
                    }
                }
                rounds++;
                Engine.Log("剩余物品处理（合成）：9 件合成成功，完成第 " + rounds + " 轮。");
            }
            // 停止后只点关闭魔方（不点返回箭头）：关闭时游戏会自动把魔方内物品退回背包
            if (!ServerLinkLost) CloseCube(sess, client);
            LastDiag = "mode=合成; rounds=" + rounds + (stop != "" ? "; " + stop : "");
            return rounds;
        }
        catch (Exception ex) { Engine.Log("合成处理异常: " + ex.Message); LastDiag = "err: " + ex.Message; return rounds; }
        finally { sess.Dispose(); }
    }

    public static string RunConfiguredDestroy()
    {
        if (AppSettings.I.LegacyQualityProcessing) return RunConfiguredDestroyLegacy();
        if (Interlocked.CompareExchange(ref _busyProc, 1, 0) != 0) return "busy";
        try
        {
            List<string[]> tasks = new List<string[]>();
            ProcessRule[] rules = new ProcessRule[] { AppSettings.I.GearProcess, AppSettings.I.AccProcess, AppSettings.I.MaterialProcess, AppSettings.I.ReliquaryProcess, AppSettings.I.RelicProcess };
            string[] types = new string[] { "装备", "饰品", "材料", "圣物匣", "圣物" };
            for (int i = 0; i < rules.Length; i++)
            {
                string mode = rules[i].Mode;
                if (mode != "腐蚀" && mode != "炼金术" && mode != "合成") continue;
                bool useLevel = i < 2 && mode == "合成";
                tasks.Add(new string[] { mode, types[i], useLevel ? "1" : "0", rules[i].Tier.ToString() });
            }
            if (tasks.Count == 0) { Engine.Log("剩余物品处理：装备、饰品、材料、圣物匣、圣物都未设置腐蚀/炼金/合成，跳过。"); return "none"; }
            int total = 0, restarts = 0;
            while (true)
            {
                ServerLinkLost = false;
                IntPtr g = Engine.FindGame();
                if (g != IntPtr.Zero)
                {
                    try
                    {
                        Rectangle cl = Native.ClientOnScreen(g);
                        using (Bitmap bmp = Native.Capture(cl))
                        {
                            ColorImage probe = ColorImage.FromBitmap(bmp);
                            if (Engine.IsServerLinkFailure(probe)) ServerLinkLost = true;
                        }
                    }
                    catch { }
                }
                if (!ServerLinkLost)
                {
                    foreach (string[] task in tasks)
                    {
                        if (Engine.ShouldStop()) break;
                        if (task[0] == "合成")
                        {
                            int tier = 1;
                            int.TryParse(task[3], out tier);
                            total += RunSynthesisProcessingContinuous(80, task[1], task[2] == "1", tier);
                        }
                        else total += RunQualityProcessingCategory(task[0], task[1]);
                        if (ServerLinkLost) break;
                    }
                }
                if (!ServerLinkLost) return "rounds=" + total;
                if (Engine.ShouldStop())
                {
                    Engine.Log("剩余物品处理：服务器连接失败，但收到 F9，停止。");
                    return "rounds=" + total + "; server link lost; stopped";
                }
                bool recovered = false;
                while (restarts < 2)
                {
                    restarts++;
                    string detail;
                    bool ok = Engine.RestartGameAndWait(out detail);
                    Engine.Log("剩余物品处理：服务器连接失败，重启游戏（第 " + restarts + "/2 次）" + (ok ? "成功" : "失败") + "；" + detail);
                    if (ok) { recovered = true; break; }
                }
                if (!recovered)
                {
                    Engine.CloseGameForRestart();
                    Engine.Log("剩余物品处理：重启游戏 2 次仍无法连接，已关闭游戏，等待手动打开。");
                    return "rounds=" + total + "; server link lost; game closed";
                }
            }
        }
        catch (Exception ex) { Engine.Log("剩余物品处理异常: " + ex.Message); return "err: " + ex.Message; }
        finally { Interlocked.Exchange(ref _busyProc, 0); }
    }

    public static string RunConfiguredDestroyLegacy()
    {
        if (Interlocked.CompareExchange(ref _busyProc, 1, 0) != 0) return "busy";
        try
        {
            List<string> modes = new List<string>();
            foreach (ProcessRule r in new ProcessRule[] { AppSettings.I.GearProcess, AppSettings.I.AccProcess })
                if ((r.Mode == "腐蚀" || r.Mode == "炼金术" || r.Mode == "合成") && !modes.Contains(r.Mode)) modes.Add(r.Mode);
            if (modes.Count == 0) { Engine.Log("剩余物品处理：装备和饰品都未设置腐蚀/炼金/合成，跳过。"); return "none"; }
            int total = 0, restarts = 0;
            while (true)
            {
                ServerLinkLost = false;
                // 先确认当前游戏画面是否已出现服务器连接警告
                IntPtr g = Engine.FindGame();
                if (g != IntPtr.Zero)
                {
                    try
                    {
                        Rectangle cl = Native.ClientOnScreen(g);
                        using (Bitmap bmp = Native.Capture(cl))
                        {
                            ColorImage probe = ColorImage.FromBitmap(bmp);
                            if (Engine.IsServerLinkFailure(probe)) ServerLinkLost = true;
                        }
                    }
                    catch { }
                }
                if (!ServerLinkLost)
                {
                    foreach (string m in modes)
                    {
                        if (Engine.ShouldStop()) break;
                        if (m == "合成") total += RunSynthesisProcessing();
                        else total += RunQualityProcessing(m);
                        if (ServerLinkLost) break;
                    }
                }
                if (!ServerLinkLost) return "rounds=" + total;
                if (Engine.ShouldStop())
                {
                    Engine.Log("剩余物品处理：服务器连接失败，但收到 F9，停止。");
                    return "rounds=" + total + "; server link lost; stopped";
                }
                bool recovered = false;
                while (restarts < 2)
                {
                    restarts++;
                    string detail;
                    bool ok = Engine.RestartGameAndWait(out detail);
                    Engine.Log("剩余物品处理：服务器连接失败，重启游戏（第 " + restarts + "/2 次）" + (ok ? "成功" : "失败") + "；" + detail);
                    if (ok) { recovered = true; break; }
                }
                if (!recovered)
                {
                    Engine.CloseGameForRestart();
                    Engine.Log("剩余物品处理：重启游戏 2 次仍无法连接，已关闭游戏，等待手动打开。");
                    return "rounds=" + total + "; server link lost; game closed";
                }
                // 恢复成功后重新执行配置的剩余物品处理（包含前面模式）
            }
        }
        catch (Exception ex) { Engine.Log("剩余物品处理异常: " + ex.Message); return "err: " + ex.Message; }
        finally { Interlocked.Exchange(ref _busyProc, 0); }
    }

    // 真正的「包含仓库物品」复选框（未勾选状态）校验
    private static bool IncludeUnchecked(ColorImage img, Rectangle cube)
    {
        MatchHit cb = Matcher.Find(img, L("include_cb.png"), cube, new double[] { 0.95, 1.0, 1.05 }, 4, 2);
        LastDiag += "; includeCb=" + cb.Score.ToString("0.00");
        if (cb.Score < 0.8)
        {
            Engine.Log("无法确认「包含仓库物品」未勾选（复选框模板置信度 " + cb.Score.ToString("0.00") + "），已中止，以免使用到仓库物品。");
            return false;
        }
        return true;
    }

    // 复选框内部与空框模板的差异像素数；-1 表示越界/无法校验
    private static int IncludeInteriorDiff(ColorImage img, Tpl tpl, MatchHit hit, int x0, int y0, int x1, int y1)
    {
        if (hit.Score < 0.8) return -1;
        // 分辨率模板本身就是目标像素尺寸，不能再用已经乘过界面倍率的 hit.Scale 二次放大。
        double maskScale = tpl.ResolutionNative ? UiGeometry.ToBaseScale(hit.Scale) : hit.Scale;
        Tpl ts = tpl.Scaled(maskScale);
        if (ts == null) return -1;
        int sx0 = (int)Math.Round(x0 * maskScale), sy0 = (int)Math.Round(y0 * maskScale);
        int sx1 = (int)Math.Round(x1 * maskScale), sy1 = (int)Math.Round(y1 * maskScale);
        int diff = 0;
        for (int y = sy0; y <= sy1; y++)
            for (int x = sx0; x <= sx1; x++)
            {
                int gx = hit.X + x, gy = hit.Y + y;
                if (gx < 0 || gy < 0 || gx >= img.W || gy >= img.H || x >= ts.W || y >= ts.H) return -1;
                int si = gy * img.W + gx, ti = y * ts.W + x;
                int d = Math.Max(Math.Abs(img.R[si] - ts.R[ti]), Math.Max(Math.Abs(img.G[si] - ts.G[ti]), Math.Abs(img.B[si] - ts.B[ti])));
                if (d > 16) diff++;
            }
        return diff;
    }

    // 模式切换/动画后复选框可能瞬时识别不到；多次重试确认，仍失败才中止。
    // 合成与炼金/腐蚀的包含框行样式不同；两个空框模板都试，且必须同时满足整行匹配和“框内与空框一致”，防误放行已勾选。
    // 1.4.0 方块底部：公文包（只背包 / 箱子+公文包=包含仓库）与等级锁（Lv箭头=未锁 / Lv锁=已锁）。
    // 新界面这两个控件是图标按钮而不是旧复选框，必须按图标状态识别。
    private static bool CubeIconState(ColorImage img, Rectangle cube, string safeName, string altName, out bool alt, out MatchHit hit, out string diag)
    {
        alt = false; hit = new MatchHit(); diag = "";
        double[] sc = new double[] { 0.95, 1.0, 1.05 };
        MatchHit a = FindBriefcaseHit(img, safeName, cube, sc);
        MatchHit b = FindBriefcaseHit(img, altName, cube, sc);
        if (a.Score < 0.8 && b.Score < 0.8)
        {
            diag = "safe=" + a.Score.ToString("0.00") + " alt=" + b.Score.ToString("0.00");
            return false;
        }
        alt = b.Score > a.Score;
        hit = alt ? b : a;
        diag = (alt ? altName : safeName) + "=" + hit.Score.ToString("0.00");
        return true;
    }

    // 公文包按钮横向位置随模式变化，整块区域用 4 像素粗步长时容易先在别处命中低分假点。
    // 先在底部按钮带内用 2 像素步长精确找，找不到再回退整块区域，避免漏掉真实按钮。
    private static MatchHit FindBriefcaseHit(ColorImage img, string name, Rectangle cube, double[] sc)
    {
        MatchHit hit = Matcher.Find(img, L(name), BriefcaseSearchBand(cube), sc, 2, 2);
        if (hit.Score >= 0.8) return hit;
        MatchHit wide = Matcher.Find(img, L(name), cube, sc, 2, 2);
        return wide.Score > hit.Score ? wide : hit;
    }

    private static Rectangle BriefcaseSearchBand(Rectangle cube)
    {
        int x0 = cube.Left + (int)(cube.Width * 0.22);
        int x1 = cube.Left + (int)(cube.Width * 0.68);
        int y0 = cube.Top + (int)(cube.Height * 0.82);
        int y1 = cube.Top + (int)(cube.Height * 0.97);
        return Rectangle.FromLTRB(x0, y0, x1, y1);
    }

    // 自动制作：把魔方公文包切换到“包含仓库物品”。只复用已验证的公文包识别与切换。
    public static bool EnsureCraftBriefcase(InputSession sess, Rectangle client, out string diag)
    {
        Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15),
            (int)(client.Width * 0.4), (int)(client.Height * 0.55));
        return EnsureBriefcaseState(sess, client, cube, true, out diag);
    }

    private static bool EnsureBriefcaseState(InputSession sess, Rectangle client, Rectangle cube, bool wantWarehouse, out string diag)
    {
        diag = ""; string last = "";
        for (int i = 0; i < 8; i++)
        {
            ColorImage img = CaptureNeutral(client);
            bool alt; MatchHit hit; string d;
            if (!CubeIconState(img, cube, "cube_briefcase_backpack.png", "cube_briefcase_warehouse.png", out alt, out hit, out d))
            {
                last = "unknown(" + d + ")";
                Thread.Sleep(300);
                continue;
            }
            last = d;
            if (alt == wantWarehouse) { diag = d; return true; }
            sess.Click(client.X + hit.X + hit.W / 2, client.Y + hit.Y + hit.H / 2, false);
            Thread.Sleep(500);
        }
        diag = "briefcase state failed: " + last;
        Engine.Log("方块公文包状态切换失败（" + diag + "）。");
        return false;
    }

    private static int CubeFixedDiff(ColorImage img, Tpl tpl, int x, int y)
    {
        int diff = 0;
        for (int yy = 0; yy < tpl.H; yy++)
            for (int xx = 0; xx < tpl.W; xx++)
            {
                int gx = x + xx, gy = y + yy;
                if (gx < 0 || gy < 0 || gx >= img.W || gy >= img.H) return int.MaxValue;
                int si = gy * img.W + gx, ti = yy * tpl.W + xx;
                diff += Math.Abs(img.R[si] - tpl.R[ti]) + Math.Abs(img.G[si] - tpl.G[ti]) + Math.Abs(img.B[si] - tpl.B[ti]);
            }
        return diff;
    }

    private static bool EnsureLevelUnlocked(InputSession sess, Rectangle client, Rectangle cube, out string diag)
    {
        diag = ""; string last = "";
        for (int i = 0; i < 8; i++)
        {
            ColorImage img = CaptureNeutral(client);
            double[] sc = new double[] { 0.95, 1.0, 1.05 };
            MatchHit b1 = FindBriefcaseHit(img, "cube_briefcase_backpack.png", cube, sc);
            MatchHit b2 = FindBriefcaseHit(img, "cube_briefcase_warehouse.png", cube, sc);
            MatchHit b = b2.Score > b1.Score ? b2 : b1;
            if (b.Score < 0.8) { last = "briefcase anchor unknown"; Thread.Sleep(300); continue; }
            int lx = b.X + (int)Math.Round(58 * b.Scale);
            int ly = b.Y;
            Tpl u = L("cube_level_unlocked.png"), lk = L("cube_level_locked.png");
            int du = CubeFixedDiff(img, u, lx, ly);
            int dl = CubeFixedDiff(img, lk, lx, ly);
            bool locked;
            if (du + 5000 < dl) locked = false;
            else if (dl + 5000 < du) locked = true;
            else { last = "unknown dup=" + du + " dl=" + dl; Thread.Sleep(300); continue; }
            last = locked ? "locked" : "unlocked";
            if (!locked) { diag = last + "(" + du + "/" + dl + ")"; return true; }
            sess.Click(client.X + lx + u.W / 2, client.Y + ly + u.H / 2, false);
            Thread.Sleep(500);
        }
        diag = "level lock failed: " + last;
        Engine.Log("方块等级锁未能解除（" + diag + "）。");
        return false;
    }

    // 方块所有自动填充前的安全校验：只背包（或明确要求包含仓库）+ 等级锁关闭。
    private static bool EnsureCubeSafety(InputSession sess, Rectangle client, Rectangle cube, bool includeWarehouse, out string diag)
    {
        string d1, d2;
        if (!EnsureBriefcaseState(sess, client, cube, includeWarehouse, out d1)) { diag = d1; return false; }
        if (!EnsureLevelUnlocked(sess, client, cube, out d2)) { diag = d1 + "; " + d2; return false; }
        diag = "include=" + (includeWarehouse ? "warehouse" : "backpack") + "; " + d1 + "; " + d2;
        return true;
    }

    private static bool ConfirmIncludeUnchecked(InputSession sess, Rectangle client, Rectangle cube)
    {
        string d;
        if (EnsureCubeSafety(sess, client, cube, false, out d))
        {
            LastDiag += "; " + d;
            return true;
        }
        LastDiag += "; safety=" + d;
        Engine.Log("无法确认公文包为“只背包”且等级锁已关闭（" + d + "），已中止，以免使用仓库物品或误用等级锁定。");
        return false;
    }

    // 魔方 9 格占用数（以格子内亮像素判定，空 0、满 167+；阈值 50）
    private static int CountCubeFilled(ColorImage img, MatchHit anchor)
    {
        double sc = anchor.Scale;
        int size = (int)Math.Round(32 * sc);
        int n = 0;
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                int ix = anchor.X + (int)Math.Round((18 + 40 * c) * sc);
                int iy = anchor.Y + (int)Math.Round((-147 + 40 * r) * sc);
                int bright = 0;
                for (int yy = 0; yy < size; yy++)
                    for (int xx = 0; xx < size; xx++)
                    {
                        int gx = ix + xx, gy = iy + yy;
                        if (gx < 0 || gy < 0 || gx >= img.W || gy >= img.H) continue;
                        int idx = gy * img.W + gx;
                        int mx = Math.Max(img.R[idx], Math.Max(img.G[idx], img.B[idx]));
                        if (mx > 100) bright++;
                    }
                if (bright >= 50 * sc * sc) n++;
            }
        return n;
    }

    // 魔方左下角“全部返回背包”箭头，清空魔方（不逐件右键）
    private static bool ClearCube(InputSession sess, Rectangle client, MatchHit anchor)
    {
        ColorImage img;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            img = CaptureNeutral(client);
            int occ = CountCubeFilled(img, anchor);
            if (occ == 0) return true;
            sess.Focus();
            double sc = anchor.Scale;
            sess.Click(client.X + anchor.X + (int)Math.Round(3 * sc), client.Y + anchor.Y + (int)Math.Round(-45 * sc), false);
            Thread.Sleep(800);
        }
        img = CaptureNeutral(client);
        return CountCubeFilled(img, anchor) == 0;
    }

    // 关闭方块（点标题栏右上角 X）
    private static void CloseCube(InputSession sess, Rectangle client)
    {
        Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
        ColorImage img = CaptureNeutral(client);
        MatchHit mt = Matcher.Find(img, L("cube_title2.png"), cube, new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 }, 3, 2);
        if (mt.Score < 0.7) return;
        sess.Click(client.X + mt.X + (int)Math.Round(198 * mt.Scale), client.Y + mt.Y + (int)Math.Round(34 * mt.Scale), false);
        Thread.Sleep(500);
    }

    private static bool IsEligibleForMode(BagTile t, bool gearOn, bool accOn)
    {
        if (t.Category == "equipment" && gearOn && AppSettings.I.GearProcess.Grades.Contains(t.Grade)) return true;
        if (t.Category == "accessory" && accOn && AppSettings.I.AccProcess.Grades.Contains(t.Grade)) return true;
        return false;
    }

    private static readonly string[] GradeOrder = { "COM", "UNC", "RAR", "LEG", "IMM", "ARC", "BEY", "CEL", "DIV", "COS" };

    private static bool SameGrades(List<string> a, List<string> b)
    {
        if (a.Count != b.Count) return false;
        foreach (string x in a) if (!b.Contains(x)) return false;
        return true;
    }

    // 魔方格子品质：装备样子（图标匹配/轮廓）+ 背景色 + 边框色 三路综合
    private static bool ClassifyCubeQuality(ColorImage img, MatchHit anchor, int col, int row, out string grade, out string detail)
    {
        double sc = anchor.Scale;
        // 图标实际裁剪点比旧的品质格左上角偏移 (+3,+1)，用次元盾等样本标定
        int ix = anchor.X + (int)Math.Round((18 + 3 + 40 * col) * sc);
        int iy = anchor.Y + (int)Math.Round((-147 + 1 + 40 * row) * sc);
        BagScanner.CubeSlotInfo ci = BagScanner.AnalyzeCubeSlotCube(img, ix, iy, sc);
        grade = ci.Grade;
        detail = (ci.Sprite == "" ? "图标未识别" : ci.Sprite + "/" + ci.Category)
            + " 图标=" + ci.IconScore.ToString("0.00") + " " + ci.Diag;
        return !string.IsNullOrEmpty(grade);
    }

    // 旧版炼金/腐蚀：按助手勾选的品质逐件识别、自动填充、校验 9 格。
    // 1.4.0 主流程改用游戏内齿轮品质设置 + 连续模式；这段代码保留，设置页可切换启用。
    private static bool EnsureContinuousQualityMode(InputSession sess, Rectangle client, Rectangle cube, out string diag)
    {
        diag = "";
        for (int i = 0; i < 8; i++)
        {
            ColorImage img = CaptureNeutral(client);
            double[] sc = new double[] { 0.95, 1.0, 1.05 };
            MatchHit on = Matcher.Find(img, L("cube_continuous.png"), cube, sc, 4, 2);
            MatchHit off = Matcher.Find(img, L("cube_single.png"), cube, sc, 4, 2);
            if (on.Score < 0.8 && off.Score < 0.8)
            {
                if (i == 7) { diag = "continuous state unknown: " + on.Score.ToString("0.00") + "/" + off.Score.ToString("0.00"); }
                Thread.Sleep(300);
                continue;
            }
            if (on.Score >= off.Score) { diag = "continuous=" + on.Score.ToString("0.00"); return true; }
            sess.Click(client.X + off.X + off.W / 2, client.Y + off.Y + off.H / 2, false);
            Thread.Sleep(500);
        }
        Engine.Log("炼金/腐蚀连续模式未能开启（" + diag + "）。");
        return false;
    }

    private static bool EnsureSingleQualityMode(InputSession sess, Rectangle client, Rectangle cube, out string diag)
    {
        diag = "";
        for (int i = 0; i < 8; i++)
        {
            ColorImage img = CaptureNeutral(client);
            double[] sc = new double[] { 0.95, 1.0, 1.05 };
            MatchHit on = Matcher.Find(img, L("cube_continuous.png"), cube, sc, 4, 2);
            MatchHit off = Matcher.Find(img, L("cube_single.png"), cube, sc, 4, 2);
            if (on.Score < 0.8 && off.Score < 0.8)
            {
                if (i == 7) { diag = "single state unknown: " + on.Score.ToString("0.00") + "/" + off.Score.ToString("0.00"); }
                Thread.Sleep(300);
                continue;
            }
            if (off.Score >= on.Score) { diag = "single=" + off.Score.ToString("0.00"); return true; }
            sess.Click(client.X + on.X + on.W / 2, client.Y + on.Y + on.H / 2, false);
            Thread.Sleep(500);
        }
        Engine.Log("自动合成：单次模式未能开启（" + diag + "）。");
        return false;
    }

    // 新版炼金/腐蚀：依赖游戏内齿轮自动填充设置（品质/类别），切连续后点执行，处理警告和结果弹窗。
    private static int RunQualityProcessingCategory(string modeZh, string typeZh)
    {
        LastDiag = "";
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) { LastDiag = "no game"; return 0; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { LastDiag = "focus failed"; sess.Dispose(); return 0; }
        try
        {
            if (!EnsureCubeOpen(sess, client)) { Engine.Log("剩余物品处理（" + typeZh + "）：无法打开魔方（" + LastDiag + "）。"); return 0; }
            if (!SwitchMode(sess, client, modeZh)) { Engine.Log("剩余物品处理（" + typeZh + "）：模式切换失败（" + LastDiag + "）。"); return 0; }
            Thread.Sleep(300);
            Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
            string d;
            if (!EnsureBriefcaseState(sess, client, cube, false, out d)) { Engine.Log("剩余物品处理（" + typeZh + "）：无法确认公文包为只背包（" + d + "），已中止。"); LastDiag = d; return 0; }
            ColorImage img = CaptureNeutral(client);
            double[] tsc = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 };
            MatchHit title = Matcher.Find(img, L("cube_title2.png"), cube, tsc, 3, 2);
            if (title.Score < 0.7) { LastDiag = "no cube title"; Engine.Log("剩余物品处理（" + typeZh + "）：未找到魔方标题，已中止。"); return 0; }
            if (!SelectCubeType(sess, client, title, typeZh, out d)) { LastDiag = d; return 0; }
            if (!EnsureContinuousQualityMode(sess, client, cube, out d)) { LastDiag = d; return 0; }
            img = CaptureNeutral(client);
            title = Matcher.Find(img, L("cube_title2.png"), cube, tsc, 3, 2);
            if (title.Score < 0.7) { LastDiag = "no cube title after type"; Engine.Log("剩余物品处理（" + typeZh + "）：切换类别后未找到魔方标题，已中止。"); return 0; }
            int ex = client.X + title.X + (int)Math.Round(132 * title.Scale);
            int ey = client.Y + title.Y + (int)Math.Round(293 * title.Scale);
            sess.Click(ex, ey, false);
            Engine.Log("剩余物品处理（" + typeZh + "/" + modeZh + "）：已切换类别/连续模式并点击执行；等待确认/结果弹窗。");
            double[] dsc = new double[] { 0.95, 1.0, 1.05 };
            bool resultHandled = false, noBatch = false;
            int guard = 0;
            while (guard++ < 2400)
            {
                if (Engine.ShouldStop())
                {
                    Engine.Log("剩余物品处理：收到 F9，停止等待（若仍在处理，请在游戏内点停止）。");
                    break;
                }
                Thread.Sleep(500);
                img = CaptureNoMove(client);
                MatchHit resHit = Matcher.Find(img, L("cube_result_buttons.png"), new Rectangle(0, 0, img.W, img.H), dsc, 4, 2);
                MatchHit warnHit = Matcher.Find(img, L("cube_warning_buttons.png"), new Rectangle(0, 0, img.W, img.H), dsc, 4, 2);
                MatchHit nbHit = Matcher.Find(img, L("cube_no_batch.png"), new Rectangle(0, 0, img.W, img.H), dsc, 4, 2);
                if (nbHit.Score >= 0.8)
                {
                    Engine.Log("剩余物品处理（" + typeZh + "/" + modeZh + "）：游戏提示“没有可批量处理的材料”，本次处理结束。");
                    noBatch = true;
                    break;
                }
                if (warnHit.Score >= 0.8)
                {
                    sess.Click(client.X + warnHit.X + (int)Math.Round(155 * warnHit.Scale), client.Y + warnHit.Y + (int)Math.Round(24 * warnHit.Scale), false);
                    Engine.Log("剩余物品处理（" + modeZh + "）：已确认初始警告，开始连续处理。");
                    Thread.Sleep(700);
                    continue;
                }
                if (resHit.Score >= 0.8)
                {
                    sess.Click(client.X + resHit.X + (int)Math.Round(145 * resHit.Scale), client.Y + resHit.Y + (int)Math.Round(27 * resHit.Scale), false);
                    Engine.Log("剩余物品处理（" + modeZh + "）：已确认结果弹窗。");
                    resultHandled = true;
                    break;
                }
            }
            if (!resultHandled && !noBatch)
            {
                LastDiag = "timed out waiting warning/result";
                Engine.Log("剩余物品处理（" + modeZh + "）：等待确认/结果弹窗超时，尚未完成，请检查游戏画面。");
                return 0;
            }
            if (noBatch)
            {
                Thread.Sleep(300);
                CloseCube(sess, client);
                LastDiag = "no batch";
                return 0;
            }
            Thread.Sleep(700);
            CloseCube(sess, client);
            LastDiag = "continuous " + modeZh + " completed";
            return 1;
        }
        catch (Exception ex) { LastDiag = "err: " + ex.Message; Engine.Log("剩余物品处理异常: " + ex.Message); return 0; }
        finally { sess.Dispose(); }
    }

    public static int RunQualityProcessing(string modeZh)
    {
        if (AppSettings.I.LegacyQualityProcessing) return RunQualityProcessingLegacy(modeZh);
        if (AppSettings.I.GearProcess.Mode == modeZh) return RunQualityProcessingCategory(modeZh, "装备");
        if (AppSettings.I.AccProcess.Mode == modeZh) return RunQualityProcessingCategory(modeZh, "饰品");
        if (AppSettings.I.MaterialProcess.Mode == modeZh) return RunQualityProcessingCategory(modeZh, "材料");
        if (AppSettings.I.ReliquaryProcess.Mode == modeZh) return RunQualityProcessingCategory(modeZh, "圣物匣");
        if (AppSettings.I.RelicProcess.Mode == modeZh) return RunQualityProcessingCategory(modeZh, "圣物");
        Engine.Log("剩余物品处理：没有类别设置为 " + modeZh + "，跳过。");
        return 0;
    }

    // 旧版炼金/腐蚀：按助手勾选的品质逐件识别、自动填充、校验 9 格。
    // 1.4.0 主流程改用游戏内齿轮品质设置 + 连续模式；这段代码保留，设置页可切换启用。
    public static int RunQualityProcessingLegacy(string modeZh)
    {
        LastDiag = "";
        string dir = Path.Combine(System.Windows.Forms.Application.StartupPath, "templates");
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) { LastDiag = "no game"; return 0; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { LastDiag = "focus failed"; sess.Dispose(); return 0; }
        int rounds = 0, storeResumes = 0;
        try
        {
            BagScanner.Init(System.Windows.Forms.Application.StartupPath, dir);
            bool gearOn = AppSettings.I.GearProcess.Mode == modeZh;
            bool accOn = AppSettings.I.AccProcess.Mode == modeZh;
            if (!gearOn && !accOn) { Engine.Log("剩余物品处理：没有类别设置为 " + modeZh + "，跳过。"); return 0; }
            if (!gearOn || !accOn || !SameGrades(AppSettings.I.GearProcess.Grades, AppSettings.I.AccProcess.Grades))
            {
                Engine.Log("剩余物品处理：自动填充需要装备和饰品都设为 " + modeZh + " 且品质相同；请检查剩余物品处理设置。");
                return 0;
            }
            // 腐蚀/炼金前：先把所有材料存入 DLC 材料仓库，避免自动填充把材料当合格物品处理
            if (AppSettings.I.DlcBought)
            {
                CloseCube(sess, client);
                bool dm = false;
                try { dm = Engine.DlcMaterialStore(); }
                catch (Exception ex) { Engine.Log("剩余物品处理：材料预存放异常 " + ex.Message); }
                if (!dm)
                {
                    // DLC 材料页未确认清空：按普通仓库存放规则再处理一次（未移走的材料回退第4页材料页），然后再复查
                    Engine.Log("剩余物品处理：" + modeZh + "前 DLC 材料页未确认全部移入，先按仓库存放规则处理剩余材料。");
                    try { int mv = WarehouseSorter.Run(); Engine.Log("剩余物品处理：补充仓库存放移动 " + mv + " 件；" + WarehouseSorter.LastDiag); }
                    catch (Exception ex) { Engine.Log("剩余物品处理：补充仓库存放异常 " + ex.Message); }
                    try { dm = Engine.DlcMaterialStore(); }
                    catch (Exception ex) { Engine.Log("剩余物品处理：材料预存放复查异常 " + ex.Message); }
                }
                if (!dm)
                {
                    Engine.Log("剩余物品处理：无法在" + modeZh + "前完成材料仓库转移，已中止，避免自动填充误处理材料。");
                    return 0;
                }
                Engine.Log("剩余物品处理：" + modeZh + "前已将材料移入 DLC 材料仓库（绿色材料页 + 仓库<背包）。");
            }
            while (true)
            {
                if (Engine.ShouldStop()) { Engine.Log("剩余物品处理：收到 F9 停止键，已停止。"); break; }
                if (!sess.Focus()) { Engine.Log("剩余物品处理：无法把游戏切到前台，已停止。"); break; }
                if (!EnsureCubeOpen(sess, client)) { Engine.Log("剩余物品处理：无法打开魔方（" + LastDiag + "）。"); break; }
                if (!SwitchMode(sess, client, modeZh)) { LastDiag = "switch failed: " + LastDiag; Engine.Log("剩余物品处理：模式切换失败。"); break; }
                Thread.Sleep(250);
                Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
                ColorImage img = CaptureNeutral(client);
                string anchorName = modeZh == "炼金术" ? "include_alchemy.png" : "include_corrode.png";
                MatchHit anchor = Matcher.Find(img, L(anchorName), cube, new double[] { 0.95, 1.0, 1.05 }, 4, 2);
                if (anchor.Score < 0.7) { LastDiag = "anchor=" + anchor.Score.ToString("0.00"); Engine.Log("剩余物品处理：未找到魔方按钮区（" + LastDiag + "），已中止。"); break; }
                if (!ConfirmIncludeUnchecked(sess, client, cube)) { LastDiag += "; include not confirmed"; break; }
                if (!ClearCube(sess, client, anchor)) { LastDiag += "; cube not empty"; Engine.Log("剩余物品处理：无法清空魔方中原有物品，已中止。"); break; }
                int actX = client.X + anchor.X + (int)Math.Round(133 * anchor.Scale);
                int actY = client.Y + anchor.Y + (int)Math.Round(2 * anchor.Scale);
                int guard = 0;
                bool finished = false, storeNeeded = false;
                while (guard++ < 80)
                {
                    if (Engine.ShouldStop()) { Engine.Log("剩余物品处理：收到 F9 停止键，已停止。"); break; }
                    sess.Click(client.X + anchor.X + (int)Math.Round(28 * anchor.Scale), client.Y + anchor.Y + (int)Math.Round(2 * anchor.Scale), false);
                    Thread.Sleep(750);
                    img = CaptureNeutral(client);
                    int autoOcc = CountCubeFilled(img, anchor);
                    if (autoOcc == 0)
                    {
                        Engine.Log("剩余物品处理（" + modeZh + "）：自动填充没有放入任何物品（背包为空或没有符合品质的装备/饰品），停止。");
                        finished = true;
                        break;
                    }
                    bool qualityUnknown = false;
                    bool qok = true; string bad = "";
                    for (int rr = 0; rr < 3 && qok; rr++)
                        for (int cc = 0; cc < 3 && qok; cc++)
                        {
                            if (!CubeSlotFilled(img, anchor, cc, rr)) continue;
                            string qg, qdetail;
                            if (!ClassifyCubeQuality(img, anchor, cc, rr, out qg, out qdetail)) { qok = false; bad = "无法判断品质[" + qdetail + "]"; qualityUnknown = true; }
                            else if (!AppSettings.I.GearProcess.Grades.Contains(qg)) { qok = false; bad = qg + "[" + qdetail + "]"; }
                        }
                    if (!qok)
                    {
                        if (qualityUnknown)
                        {
                            Engine.Log("剩余物品处理（" + modeZh + "）：自动填充中存在无法确认品质的物品（" + bad + "），已用箭头退回并关闭魔方，停止本次处理（不执行、不反复存放）。");
                            ClearCube(sess, client, anchor);
                            CloseCube(sess, client);
                            finished = true;
                            break;
                        }
                        Engine.Log("剩余物品处理（" + modeZh + "）：自动填充中检测到不符合品质的物品（" + bad + "），用箭头退回并关闭魔方，执行仓库存放。");
                        ClearCube(sess, client, anchor);
                        storeNeeded = true;
                        break;
                    }
                    img = CaptureNeutral(client);
                    if (!ConfirmIncludeUnchecked(sess, client, cube)) { ClearCube(sess, client, anchor); break; }
                    sess.Click(actX, actY, false);
                    Thread.Sleep(1300);
                    img = CaptureNeutral(client);
                    int after = CountCubeFilled(img, anchor);
                    if (after > 0)
                    {
                        sess.Click(actX, actY, false);
                        Thread.Sleep(1300);
                        img = CaptureNeutral(client);
                        after = CountCubeFilled(img, anchor);
                    }
                    if (after > 0)
                    {
                        LastDiag += "; execute failed, cube=" + after;
                        Engine.Log("剩余物品处理（" + modeZh + "）：执行后魔方仍有 " + after + " 件物品，已中止。");
                        ClearCube(sess, client, anchor);
                        break;
                    }
                    rounds++;
                    Engine.Log("剩余物品处理（" + modeZh + "）：自动填充 " + autoOcc + " 件（品质校验通过），已执行第 " + rounds + " 轮。");
                }
                if (finished) break;
                if (!storeNeeded) break;
                storeResumes++;
                if (storeResumes > 3)
                {
                    Engine.Log("剩余物品处理：多次仓库存放后仍检测到不符合/无法确认品质的物品，停止。请检查仓库存放设置或仓库页是否已满。");
                    break;
                }
                CloseCube(sess, client);
                int moved = 0;
                try { moved = WarehouseSorter.Run(); }
                catch (Exception ex) { Engine.Log("剩余物品处理：仓库存放异常 " + ex.Message); }
                Engine.Log("剩余物品处理：已关闭魔方并执行仓库存放，移动 " + moved + " 件（" + WarehouseSorter.LastDiag + "）；重新打开魔方继续" + modeZh + "。");
                if (WarehouseSorter.LastDiag.IndexOf("cube still open") >= 0) break;
                // 回到外层：重新打开魔方/切模式/校验/自动填充
            }
            LastDiag = "rounds=" + rounds + ";" + LastDiag;
            return rounds;
        }
        catch (Exception ex) { LastDiag = "err: " + ex.Message; Engine.Log("剩余物品处理异常: " + ex.Message); return rounds; }
        finally { sess.Dispose(); }
    }

    // ---------------- 功能五：按方案自动合成 ----------------

    private static string AutoCategory(Plan p)
    {
        if (p == null) return "";
        if (p.Type == "Gear") return "equipment";
        if (p.Type == "Accessory") return "accessory";
        if (p.Type == "Material") return "material";
        return "";
    }

    private static ColorImage AutoCapture(Rectangle client)
    {
        using (Bitmap bmp = Native.Capture(client)) return ColorImage.FromBitmap(bmp);
    }

    private static bool ValidatePlanWarehousePages(Plan plan, out string reason)
    {
        reason = "";
        if (plan == null) { reason = "方案为空"; return false; }
        int pc = AppSettings.I.PageCount;
        if (plan.MaterialPage >= 1 && plan.MaterialPage <= pc && plan.ProductPage >= 1 && plan.ProductPage <= pc) return true;
        reason = "仓库DLC" + (AppSettings.I.WarehouseDlcBought ? "已勾选" : "未勾选")
            + "，当前仓库仅 " + pc + " 页；方案素材页=" + plan.MaterialPage + "，产物页=" + plan.ProductPage;
        return false;
    }

    private static bool EnsureAutoWarehousePage(InputSession sess, Rectangle client, int page, bool clearSelection, out MatchHit wh, out string diag)
    {
        wh = new MatchHit(); diag = "";
        if (page < 1 || page > AppSettings.I.PageCount)
        {
            diag = "第" + page + "页需要仓库DLC（当前仅" + AppSettings.I.PageCount + "页，DLC" + (AppSettings.I.WarehouseDlcBought ? "已勾选" : "未勾选") + "）";
            return false;
        }
        ColorImage img = AutoCapture(client);
        wh = Engine.EnsureWarehouseViaMenu(sess, client, ref img);
        if (wh.Score < 0.6) { diag = "warehouse not found (" + wh.Score.ToString("0.00") + ")"; return false; }
        if (!Engine.SelectWarehousePage(sess, client, wh, page, out diag)) return false;
        if (clearSelection)
        {
            // 选中的仓库格会有黄色选中框，会让物品格识别暂时失效；切到相邻页再切回来清掉选中状态
            int other = page == 1 ? 2 : 1;
            string od;
            if (Engine.SelectWarehousePage(sess, client, wh, other, out od))
                Engine.SelectWarehousePage(sess, client, wh, page, out diag);
            else
                Engine.Log("自动合成：清除选中格时切页失败（" + od + "），继续尝试识别。");
        }
        // 按品质排序，让同类物品排在一起，识别更稳定
        Engine.ClickWarehouseSort(sess, client, wh);
        Thread.Sleep(400);
        return true;
    }

    private static int CountAutoMaterials(Plan p, ColorImage img, MatchHit wh, out WarehouseSlotInfo seed)
    {
        seed = null;
        List<WarehouseSlotInfo> slots = BagScanner.ScanWarehouse(img, wh);
        if (slots == null) return -1;
        string want = AutoCategory(p);
        int n = 0;
        foreach (WarehouseSlotInfo sl in slots)
        {
            if (sl.Category != want || sl.Grade != p.InputGrade) continue;
            if (sl.Locked) continue;
            n++;
            if (seed == null) seed = sl;
        }
        return n;
    }

    // 只读诊断：打开当前方案素材页并扫描，不进入魔方、不点击、不移动物品。
    public static string DebugAutoCount()
    {
        if (Interlocked.CompareExchange(ref _busyProc, 1, 0) != 0) { LastDiag = "busy"; return "busy"; }
        LastDiag = "";
        StringBuilder sb = new StringBuilder();
        try
        {
            List<Plan> plans = new List<Plan>();
            foreach (Plan pp in PlanStore.Plans) if (pp.Enabled) plans.Add(pp);
            if (plans.Count == 0) { LastDiag = "no enabled plans"; return "no enabled plans"; }
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) { LastDiag = "no game"; return "no game"; }
            Rectangle client = Native.ClientOnScreen(game);
            InputSession sess = new InputSession(game);
            if (!sess.Focus()) { LastDiag = "focus failed"; sess.Dispose(); return "focus failed"; }
            try
            {
                string dir = Path.Combine(System.Windows.Forms.Application.StartupPath, "templates");
                BagScanner.Init(System.Windows.Forms.Application.StartupPath, dir);
                foreach (Plan plan in plans)
                {
                    string pageReason;
                    if (!ValidatePlanWarehousePages(plan, out pageReason))
                    {
                        sb.Append(plan.Name + ": skipped (" + pageReason + "); ");
                        continue;
                    }
                    MatchHit wh; string wdiag;
                    if (!EnsureAutoWarehousePage(sess, client, plan.MaterialPage, false, out wh, out wdiag))
                    {
                        sb.Append(plan.Name + ": warehouse failed " + wdiag + "; ");
                        continue;
                    }
                    ColorImage matImg = AutoCapture(client);
                    WarehouseSlotInfo seed;
                    int cnt = CountAutoMaterials(plan, matImg, wh, out seed);
                    List<WarehouseSlotInfo> slots = BagScanner.ScanWarehouse(matImg, wh);
                    string want = AutoCategory(plan);
                    int lockedMatches = 0;
                    int total = slots == null ? 0 : slots.Count;
                    StringBuilder detail = new StringBuilder();
                    if (slots != null)
                    {
                        foreach (WarehouseSlotInfo sl in slots)
                        {
                            if (sl.Category != want || sl.Grade != plan.InputGrade) continue;
                            if (sl.Locked) lockedMatches++;
                        }
                    }
                    sb.Append(plan.Name + " wh=" + wh.X + "," + wh.Y + " sc=" + wh.Scale.ToString("0.00") + " count=" + cnt + " lockedMatches=" + lockedMatches + " slots=" + total + " all=");
                    if (slots != null)
                    {
                        foreach (WarehouseSlotInfo sl in slots)
                        {
                            sb.Append("[r" + sl.Row + "c" + sl.Col + " " + sl.Sprite + " " + sl.Category + "/" + sl.Grade + " lock=" + (sl.Locked ? "1" : "0") + " s=" + sl.IconScore.ToString("0.00") + "]");
                        }
                    }
                    sb.Append("; ");
                    try
                    {
                        string sdir = Path.Combine(System.Windows.Forms.Application.StartupPath, "shots");
                        Directory.CreateDirectory(sdir);
                        using (Bitmap sbmp = Native.Capture(client))
                            sbmp.Save(Path.Combine(sdir, "autocount_" + plan.MaterialPage + ".png"));
                    }
                    catch { }
                }
            }
            finally { sess.Dispose(); }
        }
        catch (Exception ex) { return "error: " + ex.Message; }
        finally { Interlocked.Exchange(ref _busyProc, 0); }
        return sb.ToString();
    }

    private static bool PrepareAutoCube(InputSession sess, Rectangle client, Plan p, out MatchHit title, out MatchHit anchor, out int afx, out int afy, out int ecx, out int ecy)
    {
        title = new MatchHit(); anchor = new MatchHit(); afx = afy = ecx = ecy = 0;
        if (!EnsureCubeOpen(sess, client)) { LastDiag = "auto: cube open failed"; return false; }
        if (!SwitchMode(sess, client, "合成")) { LastDiag = "auto: switch failed " + LastDiag; return false; }
        Thread.Sleep(300);
        Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
        ColorImage img = CaptureNeutral(client);
        MatchHit t = Matcher.Find(img, L("cube_title2.png"), cube, new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 }, 3, 2);
        if (t.Score < 0.7) { LastDiag = "auto: no cube title"; return false; }
        string typeZh = p.Type == "Gear" ? "装备" : (p.Type == "Accessory" ? "饰品" : (p.Type == "Material" ? "材料" : ""));
        if (typeZh == "") { LastDiag = "auto: unknown plan type " + p.Type; return false; }
        string td;
        if (!SelectCubeType(sess, client, t, typeZh, out td)) { LastDiag = "auto: type failed " + td; return false; }
        if (typeZh != "材料")
        {
            if (!SetSynthLevelSegment(sess, client, t, p.Tier)) { LastDiag = "auto: level segment failed"; return false; }
        }
        if (!EnsureSingleQualityMode(sess, client, cube, out td)) { LastDiag = "auto: single failed " + td; return false; }
        MatchHit a = new MatchHit();
        a.Scale = t.Scale; a.X = t.X - (int)Math.Round(12 * t.Scale); a.Y = t.Y + (int)Math.Round(284 * t.Scale); a.Score = t.Score;
        Thread.Sleep(700);
        title = t; anchor = a;
        afx = client.X + t.X + (int)Math.Round(2 * t.Scale);
        afy = client.Y + t.Y + (int)Math.Round(288 * t.Scale);
        ecx = client.X + t.X + (int)Math.Round(143 * t.Scale);
        ecy = client.Y + t.Y + (int)Math.Round(290 * t.Scale);
        return true;
    }

    private static List<BagTile> ScanBagSafe(ColorImage img)
    {
        try
        {
            string d; double sc; int tx, ty;
            return BagScanner.Scan(img, out d, out sc, out tx, out ty);
        }
        catch { return null; }
    }

    private static Dictionary<string, int> CountBagSignatures(List<BagTile> tiles)
    {
        Dictionary<string, int> d = new Dictionary<string, int>();
        if (tiles == null) return d;
        foreach (BagTile t in tiles)
        {
            string k = t.Category + "|" + t.Grade + "|" + t.Sprite;
            int v; d.TryGetValue(k, out v); d[k] = v + 1;
        }
        return d;
    }

    private static bool FindNewBagProduct(List<BagTile> before, List<BagTile> after, out string category, out string grade, out string sprite, out string detail)
    {
        category = grade = sprite = ""; detail = "";
        if (before == null) { detail = "执行前没有背包快照"; return false; }
        if (after == null) { detail = "执行后背包扫描失败"; return false; }
        Dictionary<string, int> b = CountBagSignatures(before), a = CountBagSignatures(after);
        List<string> sigs = new List<string>();
        foreach (KeyValuePair<string, int> kv in a)
        {
            int bv; b.TryGetValue(kv.Key, out bv);
            if (kv.Value > bv) sigs.Add(kv.Key);
        }
        if (sigs.Count == 0) { detail = "背包没有新增物品"; return false; }
        if (sigs.Count > 1) { detail = "背包新增多件物品，无法确定产物: " + string.Join(" | ", sigs.ToArray()); return false; }
        string sig = sigs[0];
        int bv0; b.TryGetValue(sig, out bv0);
        int delta = a[sig] - bv0;
        if (delta != 1) { detail = "新增数量为 " + delta + "，无法确定产物"; return false; }
        string[] parts = sig.Split(new char[] { '|' }, 3);
        category = parts[0]; grade = parts[1]; sprite = parts[2];
        detail = "与执行前快照差异 +1";
        return true;
    }

    private static bool FindAutoProduct(InputSession sess, Rectangle client, MatchHit anchor, out string category, out string grade, out string sprite, out string detail)
    {
        category = grade = sprite = detail = "";
        ColorImage img = CaptureNeutral(client);
        int found = 0;
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                if (!CubeSlotFilled(img, anchor, c, r)) continue;
                string g, cat, sp, d;
                if (!AnalyzeProductSlot(img, anchor, c, r, out g, out cat, out sp, out d)) { detail = "unknown at " + r + "," + c + " " + d; return false; }
                found++;
                category = cat; grade = g; sprite = sp; detail = d;
            }
        return found == 1;
    }

    private static bool AutoProductKept(Plan p, string sprite, string grade, out string info)
    {
        info = "";
        List<string> ids = new List<string>();
        List<string> gradeIds = new List<string>();
        List<SynthOutput> outs;
        string key = p.InputGrade + "|" + p.Type + "|" + p.Tier;
        if (AppData.SynthIndex.TryGetValue(key, out outs))
        {
            foreach (SynthOutput so in outs)
            {
                if (so.Grade != grade) continue;
                foreach (string id in so.Items)
                {
                    if (!gradeIds.Contains(id)) gradeIds.Add(id);
                    ItemInfo it;
                    if (AppData.Items.TryGetValue(id, out it) && it.Sprite == sprite)
                        if (!ids.Contains(id)) ids.Add(id);
                }
            }
        }
        // 如果该方案对这一品质的产物去留完全一致，直接按品质判定，避免图标变体误认导致误留/误弃
        if (gradeIds.Count > 0)
        {
            int gradeKept = 0;
            foreach (string id in gradeIds) if (p.Keep.Contains(id)) gradeKept++;
            if (gradeKept == 0) { info += " grade=none(" + gradeIds.Count + ")"; return false; }
            if (gradeKept == gradeIds.Count) { info += " grade=all(" + gradeIds.Count + ")"; return true; }
            info += " gradeMix=" + gradeKept + "/" + gradeIds.Count;
        }
        if (ids.Count == 0)
        {
            foreach (KeyValuePair<string, ItemInfo> kv in AppData.Items)
                if (kv.Value.Sprite == sprite && kv.Value.Grade == grade) { ids.Add(kv.Key); if (ids.Count >= 24) break; }
            info = "fallback";
        }
        if (ids.Count == 0) { info += " no id match"; return true; }
        int kept = 0;
        foreach (string id in ids) if (p.Keep.Contains(id)) kept++;
        info += " ids=" + ids.Count + " kept=" + kept;
        return kept > 0;
    }

    private static string BagTileSig(BagTile t)
    {
        return t.Category + "|" + t.Grade + "|" + t.Sprite;
    }

    private static bool AutoProductPossible(Plan p, string sprite, string grade)
    {
        if (string.IsNullOrEmpty(sprite) || string.IsNullOrEmpty(grade)) return false;
        List<SynthOutput> outs;
        if (!AppData.SynthIndex.TryGetValue(p.InputGrade + "|" + p.Type + "|" + p.Tier, out outs)) return false;
        foreach (SynthOutput so in outs)
        {
            if (so.Grade != grade) continue;
            foreach (string id in so.Items)
            {
                ItemInfo it;
                if (AppData.Items.TryGetValue(id, out it) && it.Sprite == sprite) return true;
            }
        }
        return false;
    }

    // 合成产物在魔方里偶尔会被旧采样误认（例如把超凡手套认成至宝戒指）。
    // 合成后先按背包排序，再与执行前背包做差异，优先采用“确实是该方案产物表里的新增物品”。
    private static bool FindNewBagAutoProduct(Plan p, List<BagTile> before, List<BagTile> after, out string category, out string grade, out string sprite)
    {
        category = grade = sprite = "";
        if (before == null || after == null) return false;
        Dictionary<string, int> bc = new Dictionary<string, int>();
        Dictionary<string, int> ac = new Dictionary<string, int>();
        foreach (BagTile t in before) { string k = BagTileSig(t); int n; bc.TryGetValue(k, out n); bc[k] = n + 1; }
        foreach (BagTile t in after) { string k = BagTileSig(t); int n; ac.TryGetValue(k, out n); ac[k] = n + 1; }
        List<BagTile> cand = new List<BagTile>();
        foreach (BagTile t in after)
        {
            string k = BagTileSig(t);
            int cb, ca;
            bc.TryGetValue(k, out cb);
            ac.TryGetValue(k, out ca);
            if (ca > cb) cand.Add(t);
        }
        if (cand.Count == 0) return false;
        BagTile pick = null;
        foreach (BagTile t in cand)
        {
            if (AutoProductPossible(p, t.Sprite, t.Grade)) { pick = t; break; }
        }
        if (pick == null) return false;
        category = pick.Category; grade = pick.Grade; sprite = pick.Sprite;
        return true;
    }

    private static string SynthesisIncludeState(ColorImage img, Rectangle cube, out MatchHit hit, out int diff)
    {
        bool alt; string d;
        if (!CubeIconState(img, cube, "cube_briefcase_backpack.png", "cube_briefcase_warehouse.png", out alt, out hit, out d))
        { diff = -1; return "unknown"; }
        diff = alt ? 1 : 0;
        return alt ? "checked" : "unchecked";
    }

    private static bool EnsureSynthesisInclude(InputSession sess, Rectangle client, Rectangle cube, bool wantChecked, out string diag)
    {
        string d1, d2;
        if (!EnsureBriefcaseState(sess, client, cube, wantChecked, out d1)) { diag = d1; return false; }
        if (!EnsureLevelUnlocked(sess, client, cube, out d2)) { diag = d1 + "; " + d2; return false; }
        diag = "state=" + (wantChecked ? "checked" : "unchecked") + "; " + d1 + "; " + d2;
        return true;
    }

    private static void RestoreSynthInclude(InputSession sess, Rectangle client)
    {
        try
        {
            if (!EnsureCubeOpen(sess, client)) { Engine.Log("自动合成：恢复包含仓库物品时无法打开魔方（" + LastDiag + "）。"); return; }
            SwitchMode(sess, client, "合成");
            Thread.Sleep(250);
            Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
            string d;
            if (!EnsureSynthesisInclude(sess, client, cube, false, out d))
                Engine.Log("自动合成：恢复「包含仓库物品」未勾选失败（" + d + "）。");
            CloseCube(sess, client);
        }
        catch (Exception ex) { Engine.Log("自动合成：恢复包含仓库物品异常 " + ex.Message); }
    }

    public static int RunAutoSynth()
    {
        if (Interlocked.CompareExchange(ref _busyProc, 1, 0) != 0) { LastDiag = "busy"; return 0; }
        LastDiag = "";
        int total = 0;
        try
        {
            List<Plan> plans = new List<Plan>();
            foreach (Plan pp in PlanStore.Plans) if (pp.Enabled) plans.Add(pp);
            if (plans.Count == 0) { LastDiag = "no enabled plans"; return 0; }
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) { LastDiag = "no game"; return 0; }
            Rectangle client = Native.ClientOnScreen(game);
            InputSession sess = new InputSession(game);
            if (!sess.Focus()) { LastDiag = "focus failed"; sess.Dispose(); return 0; }
            string dir = Path.Combine(System.Windows.Forms.Application.StartupPath, "templates");
            BagScanner.Init(System.Windows.Forms.Application.StartupPath, dir);
            bool includeUsed = false;
            bool cubeTouched = false;
            try
            {
                foreach (Plan plan in plans)
                {
                    if (Engine.ShouldStop()) break;
                    if (plan.MaterialPage == plan.ProductPage) { Engine.Log("自动合成：方案「" + plan.Name + "」的素材仓和产物仓相同，跳过。"); continue; }
                    string pageReason;
                    if (!ValidatePlanWarehousePages(plan, out pageReason))
                    {
                        Engine.Log("自动合成：方案「" + plan.Name + "」跳过（" + pageReason + "）。请在合成计算器改为当前可用页，或勾选“已购买仓库DLC”。");
                        continue;
                    }
                    string wantCat = AutoCategory(plan);
                    if (wantCat == "") { Engine.Log("自动合成：方案「" + plan.Name + "」类型无法识别，跳过。"); continue; }
                    int planRounds = 0;
                    Engine.Log("自动合成：方案「" + plan.Name + "」开始（" + AppData.Grade(plan.InputGrade).Zh + " / " + AppData.TypeZh(plan.Type) + " / " + AppData.TierNames[Math.Max(0, Math.Min(8, plan.Tier - 1))] + " / 素材页" + plan.MaterialPage + " / 产物页" + plan.ProductPage + "）。");
                    while (planRounds < 500 && !Engine.ShouldStop())
                    {
                        MatchHit wh; string wdiag;
                        if (!EnsureAutoWarehousePage(sess, client, plan.MaterialPage, false, out wh, out wdiag)) { Engine.Log("自动合成：打不开素材仓库第" + plan.MaterialPage + "页（" + wdiag + "）。"); break; }
                        ColorImage matImg = AutoCapture(client);
                        WarehouseSlotInfo seedFirst;
                        int cnt = CountAutoMaterials(plan, matImg, wh, out seedFirst);
                        if (cnt < 9) { Engine.Log("自动合成：素材页" + plan.MaterialPage + " 找到 " + (cnt < 0 ? 0 : cnt) + " 件符合（" + plan.InputGrade + "/" + AppData.TypeZh(plan.Type) + "），不足9件。扫描参数 wh=" + wh.X + "," + wh.Y + " scale=" + wh.Scale.ToString("0.00") + " size=" + wh.W + "x" + wh.H + "，停止该方案。"); break; }
                        MatchHit title, anchor; int afx, afy, ecx, ecy;
                        if (!PrepareAutoCube(sess, client, plan, out title, out anchor, out afx, out afy, out ecx, out ecy)) { Engine.Log("自动合成：准备魔方失败（" + LastDiag + "）。"); break; }
                        cubeTouched = true;
                        ColorImage cimg = CaptureNeutral(client);
                        if (CountCubeFilled(cimg, anchor) > 0) { Engine.Log("自动合成：魔方开始前不是空的，停止该方案，避免混入不明物品。"); break; }
                        if (!EnsureAutoWarehousePage(sess, client, plan.MaterialPage, false, out wh, out wdiag)) { Engine.Log("自动合成：魔方打开后无法重新打开素材页（" + wdiag + "）。"); break; }
                        matImg = AutoCapture(client);
                        WarehouseSlotInfo seed;
                        cnt = CountAutoMaterials(plan, matImg, wh, out seed);
                        if (cnt < 9 || seed == null) { Engine.Log("自动合成：打开魔方后素材页符合物品不足9件，停止该方案。"); break; }
                        Engine.Log("自动合成：种子=" + seed.Sprite + "/" + seed.Category + "/" + seed.Grade + " r" + seed.Row + "c" + seed.Col + "（扫描页" + plan.MaterialPage + "）");
                        double cs = wh.Scale * 2.0;
                        int sx = client.X + seed.IconX + (int)Math.Round(18 * cs);
                        int sy = client.Y + seed.IconY + (int)Math.Round(16 * cs);
                        sess.Click(sx, sy, true);
                        Thread.Sleep(550);
                        cimg = CaptureNeutral(client);
                        int seeded = CountCubeFilled(cimg, anchor);
                        if (seeded < 1) { Engine.Log("自动合成：右键素材没有放进魔方（" + seed.Sprite + "），停止该方案。"); break; }
                        Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
                        string idiag;
                        includeUsed = true;
                        if (!EnsureSynthesisInclude(sess, client, cube, true, out idiag)) { Engine.Log("自动合成：无法勾选「包含仓库物品」（" + idiag + "），停止该方案。"); break; }
                        sess.Click(afx, afy, false);
                        Thread.Sleep(1200);
                        cimg = CaptureNeutral(client);
                        int occ = CountCubeFilled(cimg, anchor);
                        if (occ != 9) { Engine.Log("自动合成：自动填充 " + occ + " 件（需要9件），退回并停止该方案。"); ClearCube(sess, client, anchor); CloseCube(sess, client); break; }
                        try
                        {
                            string sdir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shots");
                            Directory.CreateDirectory(sdir);
                            using (Bitmap bmp = Native.Capture(client)) bmp.Save(Path.Combine(sdir, "autosynth_fill.png"));
                        }
                        catch { }
                        for (int rr = 0; rr < 3; rr++)
                            for (int cc = 0; cc < 3; cc++)
                            {
                                if (!CubeSlotFilled(cimg, anchor, cc, rr)) { Engine.Log("自动合成：填充格 " + rr + "," + cc + " = 空"); continue; }
                                string dg, dcat, dsp, ddet;
                                if (AnalyzeProductSlot(cimg, anchor, cc, rr, out dg, out dcat, out dsp, out ddet))
                                    Engine.Log("自动合成：填充格 " + rr + "," + cc + " = " + dsp + "/" + dcat + "/" + dg + " " + ddet);
                                else
                                    Engine.Log("自动合成：填充格 " + rr + "," + cc + " = 无法识别 " + ddet);
                            }
                        bool valid = true; string bad = "";
                        for (int rr = 0; rr < 3 && valid; rr++)
                            for (int cc = 0; cc < 3 && valid; cc++)
                            {
                                if (!CubeSlotFilled(cimg, anchor, cc, rr)) { valid = false; bad = "空格"; break; }
                                string g, cat, sp, det;
                                if (!AnalyzeProductSlot(cimg, anchor, cc, rr, out g, out cat, out sp, out det)) { valid = false; bad = "无法识别[" + det + "]"; break; }
                                if (cat != wantCat || g != plan.InputGrade) { valid = false; bad = sp + "/" + cat + "/" + g + "（期望 " + plan.InputGrade + "/" + AppData.TypeZh(plan.Type) + "）"; break; }
                            }
                        if (!valid) { Engine.Log("自动合成：填充结果不符合方案（" + bad + "），退回并停止该方案。"); ClearCube(sess, client, anchor); CloseCube(sess, client); break; }
                        // 执行前记录可见背包快照，兼容「产物直接落背包」的情况
                        List<BagTile> bagBefore = null;
                        try
                        {
                            ColorImage sbimg = CaptureNeutral(client);
                            bagBefore = ScanBagSafe(sbimg);
                            Engine.Log("自动合成：执行前背包快照 " + (bagBefore == null ? "失败" : bagBefore.Count + " 件"));
                        }
                        catch { }
                        sess.Click(ecx, ecy, false);
                        Thread.Sleep(1600);
                        cimg = CaptureNeutral(client);
                        int after = CountCubeFilled(cimg, anchor);
                        if (after == 0) { Thread.Sleep(900); cimg = CaptureNeutral(client); after = CountCubeFilled(cimg, anchor); }
                        string pcat = "", pgrade = "", pspr = "", pdet = "";
                        if (after == 1)
                        {
                            if (!FindAutoProduct(sess, client, anchor, out pcat, out pgrade, out pspr, out pdet)) { Engine.Log("自动合成：无法确认产物（" + pdet + "），停止该方案。"); ClearCube(sess, client, anchor); CloseCube(sess, client); break; }
                            ClearCube(sess, client, anchor);
                            Thread.Sleep(300);
                            CloseCube(sess, client);
                        }
                        else if (after == 0)
                        {
                            // 魔方已空：产物可能已直接进入背包，与执行前快照做差异
                            CloseCube(sess, client);
                            Thread.Sleep(900);
                            ColorImage bimg = CaptureNeutral(client);
                            List<BagTile> bagAfter = ScanBagSafe(bimg);
                            if (!FindNewBagProduct(bagBefore, bagAfter, out pcat, out pgrade, out pspr, out pdet))
                            {
                                Engine.Log("自动合成：执行后魔方为空，背包里未能确认新增产物（" + pdet + "），停止该方案。");
                                break;
                            }
                            Engine.Log("自动合成：产物已在背包 " + pspr + "/" + pcat + "/" + pgrade + "（" + pdet + "）");
                        }
                        else
                        {
                            Engine.Log("自动合成：执行后魔方内有 " + after + " 件（期望1件产物或产物已在背包），停止该方案。");
                            ClearCube(sess, client, anchor); CloseCube(sess, client); break;
                        }
                        // 魔方里的产物标记可能被旧采样误认；合成后按背包排序，用执行前后差异确认。
                        if (bagBefore != null)
                        {
                            try
                            {
                                WarehouseSorter.SortBagOnly();
                                ColorImage confirmImg = CaptureNeutral(client);
                                List<BagTile> bagSorted = ScanBagSafe(confirmImg);
                                string nc, ngr, ns;
                                if (FindNewBagAutoProduct(plan, bagBefore, bagSorted, out nc, out ngr, out ns))
                                {
                                    if (nc != pcat || ngr != pgrade || ns != pspr)
                                        Engine.Log("自动合成：魔方识别产物为 " + pspr + "/" + pcat + "/" + pgrade + "；背包排序后新增 " + ns + "/" + nc + "/" + ngr + "，改用背包新增产物。");
                                    pcat = nc; pgrade = ngr; pspr = ns;
                                }
                            }
                            catch (Exception ex) { Engine.Log("自动合成：用背包确认产物异常 " + ex.Message); }
                        }
                        Thread.Sleep(400);
                        string kinfo;
                        bool keep = AutoProductKept(plan, pspr, pgrade, out kinfo);
                        int target = keep ? plan.ProductPage : plan.MaterialPage;
                        int moved = 0;
                        for (int attempt = 0; attempt < 2; attempt++)
                        {
                            try { moved = WarehouseSorter.RunFilteredTo(pcat, pgrade, pspr, target, keep); }
                            catch (Exception ex) { Engine.Log("自动合成：产物存放异常 " + ex.Message); }
                            if (moved > 0) break;
                            Thread.Sleep(900);
                        }
                        Engine.Log("自动合成：产物 " + pspr + " (" + pcat + "/" + pgrade + ") " + (keep ? "保留→上锁并存入产物页" + target : "不保留→存入素材页" + target) + "；" + kinfo + "；移动 " + moved + " 件。");
                        if (moved <= 0) { Engine.Log("自动合成：产物未能存入方案指定页，停止该方案，请检查仓库是否已满。"); break; }
                        total++; planRounds++;
                    }
                    Engine.Log("自动合成：方案「" + plan.Name + "」本轮完成 " + planRounds + " 次合成。");
                }
            }
            catch (Exception ex) { Engine.Log("自动合成异常: " + ex.Message); LastDiag = "auto err: " + ex.Message; }
            finally
            {
                if (includeUsed) RestoreSynthInclude(sess, client);
                else if (cubeTouched) CloseCube(sess, client);
                sess.Dispose();
            }
            LastDiag = "rounds=" + total + (LastDiag == "" ? "" : ";" + LastDiag);
            return total;
        }
        catch (Exception ex) { Engine.Log("自动合成异常: " + ex.Message); LastDiag = "auto err: " + ex.Message; return total; }
        finally { Interlocked.Exchange(ref _busyProc, 0); }
    }

    // 测试用：只切换合成界面左上类别（装备/材料/饰品/圣物匣/圣物），不执行合成。
    public static string DebugSelectCubeType(string typeZh)
    {
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) return "no game";
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
        try
        {
            if (!EnsureCubeOpen(sess, client)) return "no cube";
            if (!SwitchMode(sess, client, "合成")) return "mode failed " + LastDiag;
            Thread.Sleep(250);
            Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
            ColorImage img = CaptureNeutral(client);
            MatchHit title = Matcher.Find(img, L("cube_title2.png"), cube, new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 }, 3, 2);
            if (title.Score < 0.7) return "no title";
            string d;
            bool ok = SelectCubeType(sess, client, title, typeZh, out d);
            return "type=" + typeZh + " ok=" + ok + " " + d;
        }
        finally { sess.Dispose(); }
    }

    // 测试用：直接切换并校验合成模式的「包含仓库物品」状态，不自动填充
    public static string DebugSynthesisInclude(int want)
    {
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) return "no game";
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
        try
        {
            if (!EnsureCubeOpen(sess, client)) return "no cube";
            if (!SwitchMode(sess, client, "合成")) return "mode failed " + LastDiag;
            Thread.Sleep(300);
            Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
            string diag;
            bool ok = EnsureSynthesisInclude(sess, client, cube, want != 0, out diag);
            return "incl=" + want + " ok=" + ok + " " + diag;
        }
        finally { sess.Dispose(); }
    }

}
