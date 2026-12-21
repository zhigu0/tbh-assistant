using System;
using System.Drawing;
using System.IO;
using System.Threading;

// 清灵魂石自动开箱（独立手动任务）。
// 依次：打开传送门 -> 核对/切换“折磨” -> 按默认第3/2/1章（或指定章节）找首领 -> 每2秒空格 ->
// 背包满(INVEN FULL) 或 首领战红球消失（灵魂石耗尽） -> 可选仓库存放/剩余物品处理。
// 灵魂石类型：普通灵魂石打原来的幕首领；污染灵魂石打各章地图顶部的绿色污染首领。
// 不纳入主循环；主循环倒计时到点会等待本流程结束。
public static class SoulstoneAutoOpen
{
    private static readonly object StateLock = new object();
    private static volatile bool _running;
    private static volatile bool _cancel;
    private static volatile bool _waitingForMainLoop;
    private static volatile string _status = "未运行";

    private static Tpl _tPortalTitle, _tPortalBtn, _tDiffSel, _tDiffUnsel;
    private static Tpl _tCh1, _tCh2, _tCh3;
    private static Tpl _tBossU1, _tBossU2, _tBossU3, _tBossL3;
    private static Tpl _tPollU1, _tPollU2, _tPollU3;
    private static Tpl _tInvenR, _tInvenB, _tInvenG, _tInvenText;
    private static Tpl _tReenter;
    private static Tpl _tSoulOrbRed;
    private static Tpl _tSoulOrbBlue, _tDungeonRes, _tDungeonGold;
    private static Tpl _tNoSpace, _tCantEnter, _tBossTip;
    private static Tpl _tDiffNormalSel, _tDiffNormalUnsel;
    private static bool _tplLoaded;

    public static void ResetTemplateCaches()
    {
        // 只标记下次重载；正在运行的任务继续持有旧引用，避免切换分辨率的瞬间出现空引用。
        _tplLoaded = false;
    }

    public static bool Running { get { return _running; } }
    // 只有真正开始执行任务的阶段才算“Active”；排队等待主循环时不抢占主循环。
    public static bool Active { get { return _running && !_waitingForMainLoop; } }
    public static bool WaitingForMainLoop { get { return _running && _waitingForMainLoop; } }
    public static string GetStatusText() { return _status; }

    // 材料灵魂石/金币灵魂石走传送门最右侧紫色“地下城”页，固定单关卡、无章节。
    public static bool IsDungeonType()
    {
        return IsDungeonType(AppSettings.I.SoulType);
    }

    public static bool IsDungeonType(string type)
    {
        return string.Equals(type, "material", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "gold", StringComparison.OrdinalIgnoreCase);
    }
#if SOULTEST
    // 仅测试版使用：识别到节点后不点击，避免消耗唯一的测试灵魂石。
    public static bool TestDryRun;
    // 仅测试版使用：长时间测试中若游戏失焦，等待并尝试恢复，避免整轮测试中断。
    public static bool TestRetryFocus;

    public static string DebugInvenProbe(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "missing image";
        if (!LoadTemplates()) return "template load failed";
        if (_tInvenText == null) return "text template missing";
        try
        {
            using (Bitmap bmp = new Bitmap(path))
            {
                ColorImage img = ColorImage.FromBitmap(bmp);
                Rectangle reg = InvenRegion(new Rectangle(0, 0, img.W, img.H));
                string s = "";
                Tpl[] colors = new Tpl[] { _tInvenR, _tInvenB, _tInvenG };
                string[] names = new string[] { "r", "b", "g" };
                for (int i = 0; i < colors.Length; i++)
                {
                    if (colors[i] == null) continue;
                    MatchHit h = Match(colors[i], img, reg);
                    s += names[i] + "=" + h.Score.ToString("0.000") + "@" + h.X + "," + h.Y + " ";
                }
                MatchHit text = Matcher.Find(img, _tInvenText, reg, new double[] { 1.0 }, 2, 1);
                MatchHit exact = Matcher.Find(img, _tInvenText, reg, new double[] { 1.0 }, 1, 1);
                s += "text=" + text.Score.ToString("0.000") + "@" + text.X + "," + text.Y
                    + " textExact=" + exact.Score.ToString("0.000") + "@" + exact.X + "," + exact.Y;
                return s;
            }
        }
        catch (Exception ex) { return "probe error: " + ex.Message; }
    }

    public static string DebugOrbProbe(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "missing image";
        if (!LoadTemplates()) return "template load failed";
        try
        {
            using (Bitmap bmp = new Bitmap(path))
            {
                ColorImage img = ColorImage.FromBitmap(bmp);
                Rectangle reg = OrbRegion(new Rectangle(0, 0, img.W, img.H));
                MatchHit coarse = Match(_tSoulOrbBlue, img, reg);
                MatchHit exact = Matcher.Find(img, _tSoulOrbBlue, reg, new double[] { 1.0 }, 1, 1);
                return "blue coarse=" + coarse.Score.ToString("0.000") + "@" + coarse.X + "," + coarse.Y
                    + " exact=" + exact.Score.ToString("0.000") + "@" + exact.X + "," + exact.Y;
            }
        }
        catch (Exception ex) { return "probe error: " + ex.Message; }
    }
#endif

    public static bool Start()
    {
        bool queued;
        lock (StateLock)
        {
            if (_running) return false;
            if (AutoCraftAuto.Running)
            {
                Engine.Log("清灵魂石自动开箱不能启动：自动制作正在运行（两者互斥）。");
                return false;
            }
            // 主循环“自动循环开着（即使只倒计时）”或“正有一轮执行”都算在跑；
            // 此时清灵魂石排队，等主循环停止/当前这一轮结束后再开始，互相不抢鼠键。
            queued = MainForm.MainLoopActiveNow || TradeShipAuto.Active;
            _running = true;
            _cancel = false;
            _waitingForMainLoop = queued;
            _status = queued ? "等待主循环/贸易船结束…" : "准备中…";
        }
        Engine.ResetStop();
        Engine.ClearHardStop();
        string chapterDesc = IsDungeonType() ? "地下城单关卡（无章节）" : "首领章节=" + ChapterDisplay(AppSettings.I.SoulChapter);
        Engine.Log("清灵魂石自动开箱：开始（" + TypeDisplay() + "，" + chapterDesc
            + "；独立手动运行，不纳入主循环）。");
        if (queued)
            Engine.Log("清灵魂石自动开箱：主循环或贸易船正在运行，已排队，等待结束后自动开始。");
        Thread t = new Thread(Worker);
        t.IsBackground = true;
        t.Name = "SoulstoneAutoOpen";
        t.Start();
        return true;
    }

    public static void Stop()
    {
        bool queuedBehindMainLoop;
        lock (StateLock)
        {
            if (!_running) return;
            _cancel = true;
            _status = "正在停止…";
            queuedBehindMainLoop = _waitingForMainLoop;
        }
        // 如果只是因为主循环在跑而排队，停止本流程不应连带中止主循环。
        if (!queuedBehindMainLoop) Engine.StopRequested = true;
        Engine.Log("清灵魂石自动开箱：已请求停止。");
    }

    private static void Worker()
    {
        string result = "已停止";
        try
        {
            // 互相排队：主循环自动循环开着（含仅倒计时）或正有一轮在执行时，
            // 清灵魂石排队等主循环停止且本轮结束后再开始。
            while (!_cancel && _waitingForMainLoop && (MainForm.MainLoopActiveNow || TradeShipAuto.Active))
            {
                SetStatus("等待主循环/贸易船结束…");
                Delay(250);
            }
            if (_waitingForMainLoop) _waitingForMainLoop = false;
            if (!_cancel)
            {
                Engine.ResetStop();
                if (StopNow())
                {
                    result = "已停止";
                }
                else
                {
                    lock (Engine.AutomationGate)
                    {
                        if (!_cancel) result = WorkerCore();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            result = "失败：" + ex.Message;
            Engine.Log("清灵魂石自动开箱异常：" + ex.Message);
        }
        finally
        {
            Engine.ResetStop();
            _running = false;
            _cancel = false;
            _waitingForMainLoop = false;
            _status = result;
            Engine.Log("清灵魂石自动开箱：" + result);
        }
    }

    private static void SetStatus(string s) { _status = s; }

    private static bool StopNow()
    {
        if (_cancel) return true;
        if (Engine.ShouldStop())
        {
            _cancel = true;
            return true;
        }
        return false;
    }

    private static void Delay(int ms)
    {
        DateTime until = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < until)
        {
            if (StopNow()) return;
            int remain = (int)(until - DateTime.Now).TotalMilliseconds;
            Thread.Sleep(Math.Max(10, Math.Min(80, remain)));
        }
    }

    private static int Px(double value)
    {
        return (int)Math.Round(value * UiGeometry.Factor);
    }

    private static string TypeDisplay()
    {
        if (string.Equals(AppSettings.I.SoulType, "polluted", StringComparison.OrdinalIgnoreCase)) return "污染灵魂石";
        if (string.Equals(AppSettings.I.SoulType, "material", StringComparison.OrdinalIgnoreCase)) return "材料灵魂石";
        if (string.Equals(AppSettings.I.SoulType, "gold", StringComparison.OrdinalIgnoreCase)) return "金币灵魂石";
        return "普通灵魂石";
    }

    private static string DungeonNodeName()
    {
        return string.Equals(AppSettings.I.SoulType, "material", StringComparison.OrdinalIgnoreCase)
            ? "资源圣所" : "黄金冶炼厂";
    }

    private static string OrbWord()
    {
        return IsDungeonType() ? "蓝球" : "红球";
    }

    private static string ChapterDisplay(int chapter)
    {
        if (chapter == 1) return "第1章";
        if (chapter == 2) return "第2章";
        if (chapter == 3) return "第3章";
        return "默认（第3→2→1章）";
    }

    private static bool LoadTemplates()
    {
        if (_tplLoaded) return true;
        try
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "templates");
            _tPortalTitle = Tpl.Load(Path.Combine(dir, "soul_portal_title.png"));
            _tPortalBtn = Tpl.Load(Path.Combine(dir, "soul_portal_btn.png"));
            _tDiffSel = Tpl.Load(Path.Combine(dir, "soul_diff_sel.png"));
            _tDiffUnsel = Tpl.Load(Path.Combine(dir, "soul_diff_unsel.png"));
            _tCh1 = Tpl.Load(Path.Combine(dir, "soul_ch1.png"));
            _tCh2 = Tpl.Load(Path.Combine(dir, "soul_ch2.png"));
            _tCh3 = Tpl.Load(Path.Combine(dir, "soul_ch3.png"));
            _tBossU1 = Tpl.Load(Path.Combine(dir, "soul_boss_u1.png"));
            _tBossU2 = Tpl.Load(Path.Combine(dir, "soul_boss_u2.png"));
            _tBossU3 = Tpl.Load(Path.Combine(dir, "soul_boss_u3.png"));
            _tBossL3 = Tpl.Load(Path.Combine(dir, "soul_boss_l3.png"));
            _tPollU1 = Tpl.Load(Path.Combine(dir, "soul_polluted_u1.png"));
            _tPollU2 = Tpl.Load(Path.Combine(dir, "soul_polluted_u2.png"));
            _tPollU3 = Tpl.Load(Path.Combine(dir, "soul_polluted_u3.png"));
            _tInvenR = Tpl.Load(Path.Combine(dir, "soul_inven_r.png"));
            _tInvenB = Tpl.Load(Path.Combine(dir, "soul_inven_b.png"));
            _tInvenG = Tpl.Load(Path.Combine(dir, "soul_inven_g.png"));
            _tInvenText = Tpl.Load(Path.Combine(dir, "soul_inven_text.png"));
            _tReenter = Tpl.Load(Path.Combine(dir, "soul_reenter.png"));
            _tSoulOrbRed = Tpl.Load(Path.Combine(dir, "soul_red_orb.png"));
            _tSoulOrbBlue = Tpl.Load(Path.Combine(dir, "soul_blue_orb.png"));
            _tDungeonRes = Tpl.Load(Path.Combine(dir, "soul_dungeon_res.png"));
            _tDungeonGold = Tpl.Load(Path.Combine(dir, "soul_dungeon_gold.png"));
            _tNoSpace = Tpl.Load(Path.Combine(dir, "soul_no_space.png"));
            _tCantEnter = Tpl.Load(Path.Combine(dir, "soul_cant_enter.png"));
            _tBossTip = Tpl.Load(Path.Combine(dir, "soul_boss_tip.png"));
            _tDiffNormalSel = Tpl.Load(Path.Combine(dir, "soul_diff_n_sel.png"));
            _tDiffNormalUnsel = Tpl.Load(Path.Combine(dir, "soul_diff_n_unsel.png"));
            _tplLoaded = true;
            return true;
        }
        catch (Exception ex)
        {
            Engine.Log("清灵魂石自动开箱：模板加载失败 " + ex.Message);
            return false;
        }
    }

    private static bool FocusForPress(InputSession sess)
    {
        if (sess.Focus()) return true;
#if SOULTEST
        if (TestRetryFocus)
        {
            DateTime until = DateTime.Now.AddSeconds(30);
            while (!StopNow() && DateTime.Now < until)
            {
                Thread.Sleep(250);
                if (sess.Focus()) return true;
            }
        }
#endif
        return false;
    }

    private static string WorkerCore()
    {
        if (!LoadTemplates()) return "失败：清灵魂石模板缺失";
        if (StopNow()) return "已停止";

        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) return "失败：找不到游戏窗口";
        Rectangle client = Native.ClientOnScreen(game);

        using (InputSession sess = new InputSession(game))
        {
            if (!FocusForPress(sess)) return "失败：无法聚焦游戏";
            if (StopNow()) return "已停止";

            ColorImage img = Capture(client);
            MatchHit title = Match(_tPortalTitle, img, TitleRegion(client));
            if (title.Score < 0.85)
            {
                SetStatus("打开传送门…");
                if (!Engine.EnsureMenuOpen(sess, client, ref img))
                    return "失败：无法打开英雄/背包面板";

                title = Match(_tPortalTitle, img, TitleRegion(client));
                if (title.Score < 0.85)
                {
                    MatchHit btn = Match(_tPortalBtn, img, PortalButtonRegion(client));
                    if (btn.Score >= 0.80)
                        sess.Click(client.X + btn.X + btn.W / 2, client.Y + btn.Y + btn.H / 2, false);
                    else
                        // 当前分辨率下英雄面板右下角传送门按钮；模板匹配失败时的回退。
                        sess.Click(client.X + Px(617), client.Y + Px(641), false);
                    Delay(750);
                    if (StopNow()) return "已停止";
                    img = Capture(client);
                    title = Match(_tPortalTitle, img, TitleRegion(client));
                    if (title.Score < 0.85) return "失败：传送门没有打开";
                }
            }
            if (StopNow()) return "已停止";

            string diffDiag;
            bool diffOk = EnsureTorment(sess, client, title, ref img, out diffDiag);
            if (StopNow()) return "已停止";
            if (!diffOk) return "失败：" + diffDiag;
            Engine.Log("清灵魂石自动开箱：难度已确认为“折磨”。");

            bool polluted = string.Equals(AppSettings.I.SoulType, "polluted", StringComparison.OrdinalIgnoreCase);
            bool dungeon = IsDungeonType();
            string dungeonNodeName = dungeon ? DungeonNodeName() : "";
            string orbWord = OrbWord();
            int fixedChapter = AppSettings.I.SoulChapter;
            if (fixedChapter < 1 || fixedChapter > 3) fixedChapter = 0;
            string typeWord = polluted ? "污染" : "普通";
            // 材料/金币走地下城单关卡，跳过普通/污染的章节循环，后面单独处理。
            int[] chapterOrder = dungeon ? new int[0] : (fixedChapter > 0 ? new int[] { fixedChapter } : new int[] { 3, 2, 1 });
            int chapter = 0;
            int bossCx = 0, bossCy = 0;
            for (int oi = 0; oi < chapterOrder.Length; oi++)
            {
                int ci = chapterOrder[oi];
                if (StopNow()) return "已停止";
                img = Capture(client);
                title = Match(_tPortalTitle, img, TitleRegion(client));
                if (title.Score < 0.85) return "失败：传送门页面消失";

                int tabX = title.X + Px(ci == 1 ? -46 : (ci == 2 ? 10 : 66));
                int tabY = title.Y + Px(95);
                SetStatus("选择第" + ci + "章" + typeWord + "首领…");
                sess.Click(client.X + tabX, client.Y + tabY, false);
                Delay(650);
                if (StopNow()) return "已停止";

                img = Capture(client);
                double hTarget, hOther;
                bool headerOk = ChapterHeaderSelected(ci, img, client, out hTarget, out hOther);
                if (!headerOk)
                {
                    Delay(450);
                    if (StopNow()) return "已停止";
                    img = Capture(client);
                    headerOk = ChapterHeaderSelected(ci, img, client, out hTarget, out hOther);
                }
                if (!headerOk)
                {
                    if (fixedChapter > 0)
                    {
                        Engine.Log("清灵魂石自动开箱：指定第" + ci + "章地图无法选中/未解锁（目标=" + hTarget.ToString("0.00") + "，其他=" + hOther.ToString("0.00") + "）。");
                        return "失败：指定第" + ci + "章无法选中（可能未解锁）";
                    }
                    Engine.Log("清灵魂石自动开箱：第" + ci + "章地图未选中/未解锁，回退（目标=" + hTarget.ToString("0.00") + "，其他=" + hOther.ToString("0.00") + "）。");
                    continue;
                }

                MatchHit unlocked = BestUnlocked(img, client);
                MatchHit locked = Match(_tBossL3, img, BossRegion(client));
                double topScore = Math.Max(unlocked.Score, locked.Score);
                if (topScore < 0.85)
                {
                    // 每章 10 关，幕首领在第 10 关，只有地图滚到最顶才会出现。
                    // 助手不自动滚轮；识别不到第 10 关幕首领/锁定图标就终止，
                    // 不能把它当成“幕首领未解锁”继续回退，否则会在错误的地图位置空转。
                    try { SaveShot(client, "soul_map_not_top.png"); } catch { }
                    Engine.Log("清灵魂石自动开箱：第" + ci + "章地图未滚到最顶，未识别到第10关幕首领（分数=" + topScore.ToString("0.00") + "）。终止；请先手动把地图滚到最顶。");
                    return "失败：第" + ci + "章地图未滚到最顶（幕首领在第10关）！请先把地图滚到最顶后重试，助手不会自动滚动。";
                }
                try { SaveShot(client, "soul_map_top_ch" + ci + ".png"); } catch { }
                Engine.Log("清灵魂石自动开箱：第" + ci + "章地图已确认在最顶。");

                if (polluted)
                {
                    MatchHit pm = BestPolluted(ci, img);
                    if (pm.Score >= 0.82)
                    {
                        Engine.Log("清灵魂石自动开箱：第" + ci + "章污染幕首领已解锁，进入。");
                        SetStatus("进入第" + ci + "章污染幕首领…");
                        bossCx = pm.X + pm.W / 2;
                        bossCy = pm.Y + pm.H / 2;
                        Native.MoveTo(client.X + bossCx, client.Y + bossCy);
                        Delay(100);
                        if (StopNow()) return "已停止";
                        sess.Click(client.X + bossCx, client.Y + bossCy, false);
                        chapter = ci;
                        break;
                    }
                    if (fixedChapter > 0)
                    {
                        Engine.Log("清灵魂石自动开箱：指定第" + ci + "章未识别到污染幕首领（分数=" + pm.Score.ToString("0.00") + "）。");
                        return "失败：指定第" + ci + "章未识别到已解锁的污染幕首领";
                    }
                    Engine.Log("清灵魂石自动开箱：第" + ci + "章未识别到已解锁的污染幕首领，回退。");
                    continue;
                }

                if (locked.Score >= 0.85 && locked.Score >= unlocked.Score)
                {
                    if (fixedChapter > 0)
                    {
                        Engine.Log("清灵魂石自动开箱：指定第" + ci + "章幕首领未解锁。");
                        return "失败：指定第" + ci + "章幕首领未解锁";
                    }
                    Engine.Log("清灵魂石自动开箱：第" + ci + "章幕首领未解锁，回退。");
                    continue;
                }
                if (unlocked.Score >= 0.85)
                {
                    Engine.Log("清灵魂石自动开箱：第" + ci + "章幕首领已解锁，进入。");
                    SetStatus("进入第" + ci + "章幕首领…");
                    bossCx = unlocked.X + unlocked.W / 2;
                    bossCy = unlocked.Y + unlocked.H / 2;
                    Native.MoveTo(client.X + bossCx, client.Y + bossCy);
                    Delay(100);
                    if (StopNow()) return "已停止";
                    sess.Click(client.X + bossCx, client.Y + bossCy, false);
                    chapter = ci;
                    break;
                }
                // 顶部已确认但未匹配到解锁/锁定幕首领图标：按原有策略回退到下一章。
                if (fixedChapter > 0)
                {
                    Engine.Log("清灵魂石自动开箱：指定第" + ci + "章顶部已识别，但未匹配到幕首领图标。");
                    return "失败：指定第" + ci + "章顶部已识别，但未匹配到幕首领图标";
                }
                Engine.Log("清灵魂石自动开箱：第" + ci + "章顶部已识别，但未匹配到幕首领图标，回退。");
            }
            if (!dungeon && chapter == 0)
                return "失败：" + (fixedChapter > 0 ? "指定的第" + fixedChapter + "章没有可进入的" + typeWord + "幕首领" : "第3/2/1章没有可进入的" + typeWord + "幕首领");
            if (StopNow()) return "已停止";

            if (dungeon)
            {
                // 材料/金币：地下城页只有单关卡，没有章节；识别“资源圣所”或“黄金冶炼厂”
                // 节点后点击其紫色圆球。鼠标先移到空白处，避免旧悬停详情遮住节点。
                Native.MoveTo(client.X + client.Width / 2, client.Y + Px(20));
                Delay(250);
                if (StopNow()) return "已停止";

                Tpl targetTemplate = string.Equals(AppSettings.I.SoulType, "material", StringComparison.OrdinalIgnoreCase)
                    ? _tDungeonRes : _tDungeonGold;
                ColorImage dimg = Capture(client);
                MatchHit target = Match(targetTemplate, dimg, DungeonNodeRegion(client));
                if (target.Score < 0.85)
                {
                    // 当前不在“地下城”页时，点传送门最右侧紫色页签。
                    int dtabX = title.X + Px(170);
                    int dtabY = title.Y + Px(95);
                    SetStatus("切换到地下城页…");
                    sess.Click(client.X + dtabX, client.Y + dtabY, false);
                    Delay(650);
                    if (StopNow()) return "已停止";
                    dimg = Capture(client);
                    target = Match(targetTemplate, dimg, DungeonNodeRegion(client));
                    if (target.Score < 0.85)
                    {
                        Delay(450);
                        if (StopNow()) return "已停止";
                        dimg = Capture(client);
                        target = Match(targetTemplate, dimg, DungeonNodeRegion(client));
                    }
                }
                if (target.Score < 0.85)
                {
                    try { SaveShot(client, "soul_dungeon_node_missing.png"); } catch { }
                    Engine.Log("清灵魂石自动开箱：未识别到地下城节点“" + dungeonNodeName + "”（分数=" + target.Score.ToString("0.00") + "）。");
                    return "失败：未识别到地下城节点“" + dungeonNodeName + "”";
                }

                bool materialNode = string.Equals(AppSettings.I.SoulType, "material", StringComparison.OrdinalIgnoreCase);
                // 节点模板的左上角到紫色圆球中心的基准偏移（970x892 基准）。
                bossCx = target.X + Px(materialNode ? 44 : 47);
                bossCy = target.Y + Px(materialNode ? 40 : 45);
                try { SaveShot(client, "soul_dungeon_target.png"); } catch { }
                Engine.Log("清灵魂石自动开箱：识别到地下城节点“" + dungeonNodeName + "”（分数=" + target.Score.ToString("0.00") + "），点击紫色圆球进入。");
#if SOULTEST
                if (TestDryRun)
                {
                    Engine.Log("清灵魂石自动开箱（测试）：已识别 " + dungeonNodeName + "，未点击进入。");
                    return "测试：识别通过（未点击）";
                }
#endif
                SetStatus("进入" + dungeonNodeName + "…");
                Native.MoveTo(client.X + bossCx, client.Y + bossCy);
                Delay(350);
                if (StopNow()) return "已停止";
                sess.Click(client.X + bossCx, client.Y + bossCy, false);
                // 点击后立即移开鼠标，关闭节点详情；否则“暂时无法进入”提示可能被当成失败横幅。
                Delay(120);
                Native.MoveTo(client.X + client.Width / 2, client.Y + Px(20));
            }

            // 点击幕首领（或紫色圆球）后，必须确认已经真正进入关卡；
            // 否则无灵魂石/存放箱空间不足时会停在原关卡，却继续无限按空格。
            string enterRes = ConfirmEntry(sess, client, bossCx, bossCy, true);
            if (enterRes != "ok") return enterRes;
            if (StopNow()) return "已停止";

            try { SaveShot(client, "soul_auto_enter.png"); } catch { }
            string enteredDesc = dungeon
                ? ("地下城" + dungeonNodeName)
                : ("第" + chapter + "章" + (polluted ? "污染幕首领" : "幕首领"));
            Engine.Log("清灵魂石自动开箱：已进入" + enteredDesc
                + "，开始每2秒按空格，直到背包满（INVEN FULL）或" + orbWord + "消失（灵魂石耗尽）。");

            string openRes = OpenBoxes(sess, client, bossCx, bossCy);
            if (openRes == "full")
            {
                if (StopNow()) return "已停止";
                return RunCleanup("背包已满");
            }
            if (openRes == "soulend")
            {
                if (StopNow()) return "已停止";
                return RunCleanup(dungeon ? "蓝球消失/变灰（灵魂石耗尽）" : orbWord + "消失（灵魂石耗尽）");
            }
            return openRes;
        }
    }

    private static bool EnsureTorment(InputSession sess, Rectangle client, MatchHit title, ref ColorImage img, out string diag)
    {
        diag = "";
        if (StopNow()) return false;
        Rectangle barReg = new Rectangle(title.X - Px(20), title.Y + Px(45), Px(160), Px(40));
        MatchHit bar = Match(_tDiffSel, img, barReg);
        if (bar.Score >= 0.78)
        {
            // 已经显示“折磨”。如果菜单恰好还开着，点一次“折磨”把它关掉。
            if (IsDiffMenuOpen(title, img))
            {
                MatchHit opt = FindDiffOption(title, img);
                if (opt.Score >= 0.80)
                {
                    sess.Click(client.X + opt.X + Px(66), client.Y + opt.Y + Px(11), false);
                    Delay(500);
                    if (StopNow()) return false;
                    img = Capture(client);
                    bar = Match(_tDiffSel, img, barReg);
                    if (bar.Score < 0.78) { diag = "确认折磨难度失败"; return false; }
                }
                else
                {
                    // 菜单开着但没找到折磨行，点难度条收起，避免残留遮挡。
                    sess.Click(client.X + title.X + Px(52), client.Y + title.Y + Px(59), false);
                    Delay(250);
                }
            }
            return true;
        }

        bool menuOpen = IsDiffMenuOpen(title, img);
        MatchHit option = new MatchHit();
        option.Score = -2;
        if (menuOpen) option = FindDiffOption(title, img);
        if (option.Score < 0.80 && !menuOpen)
        {
            // 菜单没开；点难度条展开，然后只在菜单里找“折磨”。
            sess.Click(client.X + title.X + Px(52), client.Y + title.Y + Px(59), false);
            Delay(450);
            if (StopNow()) return false;
            img = Capture(client);
            menuOpen = true;
            option = FindDiffOption(title, img);
        }
        if (option.Score < 0.80)
        {
            // 没有“折磨”选项。若菜单开着就收起，然后终止；不要把菜单留在屏幕上。
            if (menuOpen)
            {
                sess.Click(client.X + title.X + Px(52), client.Y + title.Y + Px(59), false);
                Delay(250);
            }
            diag = "当前难度选项里没有“折磨”，终止流程";
            return false;
        }

        sess.Click(client.X + option.X + Px(66), client.Y + option.Y + Px(11), false);
        Delay(550);
        if (StopNow()) return false;
        img = Capture(client);
        bar = Match(_tDiffSel, img, barReg);
        if (bar.Score < 0.78)
        {
            Delay(400);
            if (StopNow()) return false;
            img = Capture(client);
            bar = Match(_tDiffSel, img, barReg);
            if (bar.Score < 0.78) { diag = "切换折磨难度失败"; return false; }
        }
        return true;
    }

    private static bool IsDiffMenuOpen(MatchHit title, ColorImage img)
    {
        // 菜单打开时，普通/噩梦/地狱/折磨四行会在难度条下方展开；
        // 用普通选项的骷髅图标（选中/未选中两种底色）判断菜单是否展开。
        Rectangle r = new Rectangle(title.X - Px(30), title.Y + Px(70), title.W + Px(50), Px(90));
        double a = _tDiffNormalSel != null ? Match(_tDiffNormalSel, img, r).Score : -2;
        double b = _tDiffNormalUnsel != null ? Match(_tDiffNormalUnsel, img, r).Score : -2;
        return Math.Max(a, b) >= 0.80;
    }

    private static string EntryBannerFailure(ColorImage img, Rectangle client)
    {
        Rectangle r = EntryBannerRegion(client);
        MatchHit ns = Match(_tNoSpace, img, r);
        if (ns.Score >= 0.80) return "失败：因没有存放箱子的空间，无法进入幕首领";
        MatchHit ce = Match(_tCantEnter, img, r);
        if (ce.Score >= 0.80) return "失败：游戏提示无法进入幕首领（可能灵魂石不足或当前条件不满足）";
        return null;
    }

    private static string ConfirmEntry(InputSession sess, Rectangle client, int bossCx, int bossCy, bool allowReenter)
    {
        // 快速击杀时，战斗可能不到2秒就结束并在屏幕底部出现红球/重新进入提示；
        // 旧逻辑每1.2秒才检查一次并且要求首领提示消失，容易把已经进入误判为失败。
        // 改为高频轮询：红球出现即确认已进入；重新进入/失败横幅仍按原逻辑处理。
        bool canClickReenter = allowReenter;
        DateTime deadline = DateTime.Now.AddSeconds(10);
        while (DateTime.Now < deadline)
        {
            Delay(180);
            if (StopNow()) return "已停止";
            ColorImage img = Capture(client);
            // 地下城用蓝球作为入场确认，优先于失败横幅：节点悬停提示的“暂时无法进入”不应误判为入场失败。
            if (IsDungeonType())
            {
                double dungeonOrbScore;
                if (DetectSoulOrb(img, client, out dungeonOrbScore))
                {
                    Engine.Log("清灵魂石自动开箱：识别到地下城蓝球（" + dungeonOrbScore.ToString("0.00") + "），确认已进入关卡。");
                    return "ok";
                }
            }
            string banner = EntryBannerFailure(img, client);
            if (banner != null)
            {
                try { SaveShot(client, "soul_auto_enter_blocked.png"); } catch { }
                return banner;
            }
            MatchHit re = Match(_tReenter, img, ReenterRegion(client));
            if (re.Score >= 0.92)
            {
                if (canClickReenter)
                {
                    Engine.Log("清灵魂石自动开箱：检测到“重新进入”提示，点击进入幕首领。");
                    SetStatus("进入幕首领…");
                    sess.Click(client.X + re.X + re.W / 2, client.Y + re.Y + re.H / 2, false);
                    canClickReenter = false;
                    if (IsDungeonType())
                        Native.MoveTo(client.X + client.Width / 2, client.Y + Px(20));
                    else if (bossCx > 0 && bossCy > 0)
                        Native.MoveTo(client.X + bossCx, client.Y + bossCy);
                    continue;
                }
                // 已经点过“重新进入”但提示还在：继续轮询，超时再报失败。
                continue;
            }
            double orbScore;
            if (DetectSoulOrb(img, client, out orbScore))
            {
                Engine.Log("清灵魂石自动开箱：识别到" + (IsDungeonType() ? "地下城蓝球" : "首领战红球") + "（" + orbScore.ToString("0.00") + "），确认已进入关卡。");
                return "ok";
            }
            MatchHit tip = Match(_tBossTip, img, BossTipRegion(client));
            if (tip.Score < 0.80) return "ok";
        }
        if (StopNow()) return "已停止";
        return "失败：等待进入首领战超时（可能灵魂石不足、没有存放箱子的空间或条件不满足）";
    }

    private static MatchHit FindDiffOption(MatchHit title, ColorImage img)
    {
        Rectangle r = new Rectangle(title.X - Px(25), title.Y + Px(132), title.W + Px(40), Px(36));
        MatchHit a = Match(_tDiffSel, img, r);
        MatchHit b = Match(_tDiffUnsel, img, r);
        return a.Score >= b.Score ? a : b;
    }

    private static bool ChapterHeaderSelected(int ci, ColorImage img, Rectangle client, out double targetScore, out double otherScore)
    {
        // 同一张地图/不同截图里章节横幅亮度会有波动，固定高阈值容易把正确章节也判掉。
        // 改为比较三章横幅：目标章节必须是三者中最高分，并且达到最低可信分。
        Rectangle r = HeaderRegion(client);
        double s1 = Match(_tCh1, img, r).Score;
        double s2 = Match(_tCh2, img, r).Score;
        double s3 = Match(_tCh3, img, r).Score;
        targetScore = ci == 1 ? s1 : (ci == 2 ? s2 : s3);
        otherScore = ci == 1 ? Math.Max(s2, s3) : (ci == 2 ? Math.Max(s1, s3) : Math.Max(s1, s2));
        return targetScore >= 0.88 && targetScore >= otherScore;
    }

    private static MatchHit BestUnlocked(ColorImage img, Rectangle client)
    {
        Rectangle reg = BossRegion(client);
        MatchHit best = Match(_tBossU1, img, reg);
        MatchHit h = Match(_tBossU2, img, reg);
        if (h.Score > best.Score) best = h;
        h = Match(_tBossU3, img, reg);
        if (h.Score > best.Score) best = h;
        return best;
    }

    private static MatchHit BestPolluted(int chapter, ColorImage img)
    {
        Tpl t = chapter == 1 ? _tPollU1 : (chapter == 2 ? _tPollU2 : _tPollU3);
        if (t == null || img == null)
        {
            MatchHit none = new MatchHit();
            none.Score = -2;
            return none;
        }
        return Match(t, img, PollutedMarkerRegion(chapter));
    }

    private static Rectangle PollutedMarkerRegion(int chapter)
    {
        // 三章绿色污染首领在各自章节地图顶部的位置（以游戏客户区 970x892 为基准）。
        double baseCx = chapter == 1 ? 886 : (chapter == 2 ? 752 : 708);
        double baseCy = chapter == 1 ? 440 : 441;
        return new Rectangle(Px(baseCx - 30), Px(baseCy - 30), Px(60), Px(60));
    }

    private static string OpenBoxes(InputSession sess, Rectangle client, int bossCx, int bossCy)
    {
        SetStatus("开箱中（每2秒空格）");
        DateTime nextPress = DateTime.Now;
        DateTime lastReenter = DateTime.MinValue;
        bool sawRedOrb = false;
        DateTime redOrbMissingSince = DateTime.MinValue;
        while (true)
        {
            if (StopNow()) return "已停止";

            ColorImage img = Capture(client);
            double score;
            if (DetectInvenFull(img, InvenRegion(client), out score))
            {
                Engine.Log("清灵魂石自动开箱：检测到背包已满（INVEN FULL），停止开箱。");
                try { SaveShot(client, "soul_auto_inven_full.png"); } catch { }
                return "full";
            }

            // 首领战右下角有红色灵魂球；每轮结束回普通关卡时红球也会消失，
            // 所以只在“曾看到红球、当前没有重新进入提示、持续3秒看不到”时，
            // 才认定灵魂石耗尽并结束。每轮正常重新进入不会被误判为结束。
            MatchHit reProbe = Match(_tReenter, img, ReenterRegion(client));
            bool reVisible = reProbe.Score >= 0.92;
            double orbScore;
            bool orbPresent = DetectSoulOrb(img, client, out orbScore);
            if (orbPresent)
            {
                if (!sawRedOrb)
                {
                    sawRedOrb = true;
                    Engine.Log("清灵魂石自动开箱：识别到" + OrbWord() + "，继续开箱。");
#if SOULTEST
                    try { SaveShot(client, "soul_test_orb_present.png"); } catch { }
#endif
                }
                redOrbMissingSince = DateTime.MinValue;
            }
            else if ((sawRedOrb || IsDungeonType()) && !reVisible)
            {
                // 材料/金币只剩最后一颗时，蓝球可能来不及出现就耗尽了；
                // 因此地下城不要求“曾经看到蓝球”，持续看不到蓝球且没有“重新进入”提示即按耗尽结束。
                if (redOrbMissingSince == DateTime.MinValue) redOrbMissingSince = DateTime.Now;
                if ((DateTime.Now - redOrbMissingSince).TotalSeconds >= 3.0)
                {
                    string goneWord = sawRedOrb ? "消失" : "未出现/已变灰";
                    Engine.Log("清灵魂石自动开箱：" + OrbWord() + goneWord + "（灵魂石耗尽），结束开箱并接后续勾选。");
                    try { SaveShot(client, "soul_auto_orb_gone.png"); } catch { }
                    return "soulend";
                }
            }
            else
            {
                redOrbMissingSince = DateTime.MinValue;
            }

            // 宝箱格满后游戏会自动退回原关卡并显示“重新进入”；
            // 只要背包还没满，就点它继续下一轮幕首领，直到真正出现 INVEN FULL。
            if ((DateTime.Now - lastReenter).TotalSeconds >= 4)
            {
                MatchHit re = reProbe;
                if (re.Score >= 0.92)
                {
#if SOULTEST
                    try { SaveShot(client, "soul_test_reenter.png"); } catch { }
#endif
                    Engine.Log("清灵魂石自动开箱：检测到“重新进入”提示，背包未满，点击继续下一轮幕首领。");
                    SetStatus("背包未满，重新进入幕首领…");
                    sess.Click(client.X + re.X + re.W / 2, client.Y + re.Y + re.H / 2, false);
                    lastReenter = DateTime.Now;
                    if (IsDungeonType())
                        Native.MoveTo(client.X + client.Width / 2, client.Y + Px(20));
                    else if (bossCx > 0 && bossCy > 0)
                        Native.MoveTo(client.X + bossCx, client.Y + bossCy);
                    string chk = ConfirmEntry(sess, client, bossCx, bossCy, false);
                    if (chk != "ok") return chk;
                    if (StopNow()) return "已停止";
                    SetStatus("开箱中（每2秒空格）");
                    nextPress = DateTime.Now;
                    continue;
                }
            }

            while (!StopNow() && DateTime.Now < nextPress)
                Thread.Sleep(100);
            if (StopNow()) return "已停止";
            if (!FocusForPress(sess)) return "失败：无法保持游戏在前台";
            Native.KeyTap(0x20);
            nextPress = DateTime.Now.AddSeconds(2);
            Delay(320);
        }
    }

    private static bool DetectInvenFull(ColorImage img, Rectangle region, out double bestScore)
    {
        bestScore = -2;
        Tpl[] ts = new Tpl[] { _tInvenR, _tInvenB, _tInvenG };
        foreach (Tpl t in ts)
        {
            if (t == null) continue;
            MatchHit h = Match(t, img, region);
            if (h.Score > bestScore) bestScore = h.Score;
            // 正常战斗画面最高约 0.59；背包满后的宝箱约 0.62~0.96（动画中会略低）。
            // 取 0.70，既不会把普通宝箱误判成 INVEN FULL，又能尽早结束。
            if (h.Score >= 0.70) return true;
        }
        if (_tInvenText != null)
        {
            // 第3章/不同宝箱背景的满包横幅可能整图样式与上面三张颜色模板不同，
            // 但“INVEN”文字本体相同；只匹配文字块，避免背景/尺寸差异导致漏检。
            MatchHit ht = Matcher.Find(img, _tInvenText, region, new double[] { 1.0 }, 2, 1);
            if (ht.Score > bestScore) bestScore = ht.Score;
            if (ht.Score >= 0.80) return true;
        }
        return false;
    }

    private static string RunCleanup(string reason)
    {
        bool store = AppSettings.I.SoulAfterFullStore;
        bool process = AppSettings.I.SoulAfterFullProcess;
        if (!store && !process) return "完成：" + reason + "，未执行后续清理";
        if (StopNow()) return "已停止";

        if (store)
        {
            SetStatus(reason + "，仓库存放中…");
            Engine.Log("清灵魂石自动开箱：开始执行一次仓库存放。");
            int moved = WarehouseSorter.Run();
            Engine.Log("清灵魂石自动开箱：仓库存放完成，移动 " + moved + " 件；" + WarehouseSorter.LastDiag);
        }
        if (StopNow()) return "已停止";
        if (process)
        {
            SetStatus("剩余物品处理中…");
            Engine.Log("清灵魂石自动开箱：开始执行一次剩余物品处理（不跑自动合成方案）。");
            string pr = Processor.RunConfiguredDestroy();
            Engine.Log("清灵魂石自动开箱：剩余物品处理完成：" + pr + "；" + Processor.LastDiag);
        }
        if (StopNow()) return "已停止";
        return "完成：" + reason + "，已按勾选执行后续清理";
    }

    private static Rectangle DungeonNodeRegion(Rectangle client)
    {
        // 地下城页两个节点（资源圣所/黄金冶炼厂）所在区域，避开章节页和其他弹窗。
        return new Rectangle((int)(client.Width * 0.64), (int)(client.Height * 0.36),
            (int)(client.Width * 0.35), (int)(client.Height * 0.38));
    }

    private static Rectangle OrbRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.56), (int)(client.Height * 0.80),
            (int)(client.Width * 0.20), (int)(client.Height * 0.16));
    }

    private static bool DetectSoulOrb(ColorImage img, Rectangle client, out double score)
    {
        score = -2;
        if (img == null) return false;
        if (IsDungeonType())
        {
            // 地下城战斗中灵魂球是蓝色；回到普通关卡后变灰，灰球不应当匹配。
            if (_tSoulOrbBlue == null) return false;
            MatchHit hb = Match(_tSoulOrbBlue, img, OrbRegion(client));
            score = hb.Score;
            if (hb.Score >= 0.75) return true;
            // 兜底：若地下城后续出现红球，仍可识别；普通/污染逻辑不经过这里。
            if (_tSoulOrbRed != null)
            {
                MatchHit hr = Match(_tSoulOrbRed, img, OrbRegion(client));
                if (hr.Score > score) score = hr.Score;
                if (hr.Score >= 0.75) return true;
            }
            return false;
        }
        if (_tSoulOrbRed == null) return false;
        MatchHit h = Match(_tSoulOrbRed, img, OrbRegion(client));
        score = h.Score;
        return h.Score >= 0.75;
    }

    private static ColorImage Capture(Rectangle client)
    {
        using (Bitmap bmp = Native.Capture(client))
            return ColorImage.FromBitmap(bmp);
    }

    private static MatchHit Match(Tpl tpl, ColorImage img, Rectangle region)
    {
        if (tpl == null || img == null) { MatchHit none = new MatchHit(); none.Score = -2; return none; }
        return Matcher.Find(img, tpl, region, new double[] { 1.0 }, 2, 2);
    }

    private static void SaveShot(Rectangle client, string name)
    {
        string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shots");
        Directory.CreateDirectory(dir);
        using (Bitmap bmp = Native.Capture(client))
            bmp.Save(Path.Combine(dir, name));
    }

    private static Rectangle TitleRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.63), (int)(client.Height * 0.18),
                             (int)(client.Width * 0.36), (int)(client.Height * 0.22));
    }

    private static Rectangle PortalButtonRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.40), (int)(client.Height * 0.50),
                             (int)(client.Width * 0.40), (int)(client.Height * 0.32));
    }

    private static Rectangle HeaderRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.68), (int)(client.Height * 0.39),
                             (int)(client.Width * 0.30), (int)(client.Height * 0.10));
    }

    private static Rectangle BossRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.69), (int)(client.Height * 0.44),
                             (int)(client.Width * 0.30), (int)(client.Height * 0.28));
    }

    private static Rectangle EntryBannerRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.62), (int)(client.Height * 0.38),
                             (int)(client.Width * 0.36), (int)(client.Height * 0.08));
    }

    private static Rectangle BossTipRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.50), (int)(client.Height * 0.35),
                             (int)(client.Width * 0.45), (int)(client.Height * 0.40));
    }

    private static Rectangle InvenRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.25), (int)(client.Height * 0.62),
                             (int)(client.Width * 0.50), (int)(client.Height * 0.36));
    }

    private static Rectangle ReenterRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.35), (int)(client.Height * 0.30),
                             (int)(client.Width * 0.55), (int)(client.Height * 0.55));
    }
}
