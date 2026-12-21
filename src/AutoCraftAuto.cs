using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

// 自动制作（独立手动任务）：
// 打开魔方 -> 制作 -> 公文包包含仓库 -> 按小方案逐项选择 -> 自动填充并制作。
// 装备先设等级段，再从八类菜单选类别；灵魂石没有等级段，先选材料/金币灵魂石，再选难度。
// 单个小方案材料不足时转到下一个小方案；出现背包/宝箱满提示时结束整个大方案。
// 与主循环、贸易船互相排队；与清灵魂石硬互斥；不纳入主循环自动循环。
public static class AutoCraftAuto
{
    private static readonly object StateLock = new object();
    private static volatile bool _running;
    private static volatile bool _cancel;
    private static volatile bool _waitingForMainLoop;
    private static volatile string _status = "未运行";
    private static List<AutoCraftStep> _steps = new List<AutoCraftStep>();
    private static string _planName = "";

    private static Tpl _tRing;
    private static Tpl _tInvenR, _tInvenB, _tInvenG, _tInvenText;
    private static Tpl _tBagFull;
    private static bool _tplLoaded;

#if SOULTEST
    // 仅测试版：识别到制作按钮变蓝后不点击，用于安全验证界面导航。
    public static bool TestNoCraft;
    // 仅测试版：不点击制作，但继续验证下一个小方案的界面切换。
    public static bool TestNoCraftContinue;
    // 仅测试版：长时间测试中若游戏失焦，等待并尝试恢复，避免整轮测试中断。
    public static bool TestRetryFocus;

    public static string DebugPrepare()
    {
        try
        {
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) return "no game";
            Rectangle client = Native.ClientOnScreen(game);
            using (InputSession sess = new InputSession(game))
            {
                if (!sess.Focus()) return "focus failed";
                if (!Processor.EnsureCubeOpen(sess, client)) return "cube open failed: " + Processor.LastDiag;
                if (!Processor.SwitchMode(sess, client, "制作")) return "mode failed: " + Processor.LastDiag;
                string bd;
                if (!Processor.EnsureCraftBriefcase(sess, client, out bd)) return "briefcase failed: " + bd;
                return "prepared mode=制作 briefcase=" + bd;
            }
        }
        catch (Exception ex) { return "prepare error: " + ex.Message; }
    }

    public static string DebugProbe()
    {
        try
        {
            if (!LoadTemplates()) return "template load failed";
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) return "no game";
            Rectangle client = Native.ClientOnScreen(game);
            using (InputSession sess = new InputSession(game))
            {
                if (!sess.Focus()) return "focus failed";
                ColorImage img = Capture(client);
                bool ring = RingOpen(img);
                string rd;
                bool ready = CraftButtonReady(img, out rd);
                string bd;
                bool full = DetectBagFull(img, client, out bd);
                return "ring=" + ring + " ready=" + ready + " (" + rd + ") bagfull=" + full + " (" + bd + ")";
            }
        }
        catch (Exception ex) { return "probe error: " + ex.Message; }
    }
#endif

    // 1× 基准坐标（970×892 客户区）。实际坐标按 UiGeometry.Factor 缩放。
    private const int CenterX = 800, CenterY = 432;
    private const int BackX = 736, BackY = 382;
    private const int LevelButtonX = 870, LevelButtonY = 304;
    private const int LevelMenuX = 878, LevelMenuFirstY = 335, LevelMenuStepY = 26;
    private const int DiffButtonX = 843, DiffButtonY = 357;
    private const int DiffMenuX = 812, DiffMenuFirstY = 378, DiffMenuStepY = 27;
    private const int AutoFillX = 737, AutoFillY = 526;
    private const int CraftX = 866, CraftY = 526;
    private const int SoulstoneX = 831, SoulstoneY = 466;

    private static readonly int[,] GearPoints = new int[,]
    {
        { 763, 397 }, // 武器
        { 797, 397 }, // 副武器
        { 831, 397 }, // 头盔
        { 763, 432 }, // 盔甲
        { 831, 432 }, // 手套
        { 763, 466 }, // 鞋子
        { 797, 466 }  // 饰品
    };

    // 灵魂石三选一：材料、金币、公会（公会不接入方案，仅位置记录）。
    private static readonly int[,] SoulTypePoints = new int[,]
    {
        { 763, 394 },
        { 797, 394 },
        { 831, 394 }
    };

    private const int ResCount = 1;
    private const int ResNoMaterial = 2;
    private const int ResBagFull = 3;
    private const int ResStop = 4;
    private const int ResError = 5;
    private const int ResTestNoCraft = 6;
    private const int ResTestContinue = 7;

    public static bool Running { get { return _running; } }
    public static bool Active { get { return _running && !_waitingForMainLoop; } }
    public static bool WaitingForMainLoop { get { return _running && _waitingForMainLoop; } }
    public static string GetStatusText() { return _status; }

    public static void ResetTemplateCaches()
    {
        _tplLoaded = false;
    }

    public static bool Start(AutoCraftPlan plan, out string message)
    {
        message = "";
        List<AutoCraftStep> snapshot = AutoCraftPlanStore.SnapshotSteps(plan);
        string planName = plan != null && plan.Name != null ? plan.Name : "方案";
        if (snapshot.Count == 0) { message = "请先添加至少一个小方案。"; return false; }
        bool queued;
        lock (StateLock)
        {
            if (_running) { message = "自动制作已在运行。"; return false; }
            if (SoulstoneAutoOpen.Running)
            {
                message = "清灵魂石自动开箱正在运行；自动制作与清灵魂石互斥。";
                return false;
            }
            // 主循环自动循环开着（含仅倒计时）或正有一轮执行，或者贸易船正在操作时排队；
            // 贸易船只等冷却时 Active=false，不阻塞。
            queued = MainForm.MainLoopActiveNow || TradeShipAuto.Active;
            _steps = snapshot;
            _planName = planName;
            _running = true;
            _cancel = false;
            _waitingForMainLoop = queued;
            _status = queued ? "等待主循环/贸易船结束…" : "准备中…";
        }
        Engine.ResetStop();
        Engine.ClearHardStop();
        Engine.Log("自动制作：开始方案「" + planName + "」（" + snapshot.Count
            + " 个小方案；独立手动运行，不纳入主循环）。");
        if (queued)
            Engine.Log("自动制作：主循环或贸易船正在运行，已排队，等待结束后自动开始。");
        Thread t = new Thread(Worker);
        t.IsBackground = true;
        t.Name = "AutoCraftAuto";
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
        Engine.Log("自动制作：已请求停止。");
    }

    private static void Worker()
    {
        string result = "已停止";
        try
        {
            while (!_cancel && _waitingForMainLoop && (MainForm.MainLoopActiveNow || TradeShipAuto.Active))
            {
                SetStatus("等待主循环/贸易船结束…");
                Delay(250);
            }
            if (_waitingForMainLoop) _waitingForMainLoop = false;
            if (!_cancel)
            {
                SetStatus("准备中…");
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
            Engine.Log("自动制作异常：" + ex.Message);
        }
        finally
        {
            Engine.ResetStop();
            _running = false;
            _cancel = false;
            _waitingForMainLoop = false;
            _status = result;
            Engine.Log("自动制作：" + result);
        }
    }

    private static string WorkerCore()
    {
        if (!LoadTemplates()) return "失败：模板加载失败。";
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) return "失败：没有找到游戏窗口。";
        Rectangle client = Native.ClientOnScreen(game);
        using (InputSession sess = new InputSession(game))
        {
            if (!FocusForPress(sess)) return "失败：无法保持游戏在前台。";
            if (!Processor.EnsureCubeOpen(sess, client))
                return "失败：无法打开魔方（" + Processor.LastDiag + "）。";
            Delay(250);
            if (!Processor.SwitchMode(sess, client, "制作"))
                return "失败：无法切换到制作模式（" + Processor.LastDiag + "）。";
            Delay(250);
            string bdiag;
            if (!Processor.EnsureCraftBriefcase(sess, client, out bdiag))
                return "失败：无法把公文包设置为包含仓库（" + bdiag + "）。";
            Delay(250);

            string endReason = "";
            bool ended = false;
            for (int i = 0; i < _steps.Count; i++)
            {
                if (StopNow()) return "已停止";
                AutoCraftStep step = _steps[i];
                string stepTitle = "第 " + (i + 1) + "/" + _steps.Count + " 小方案（" + AutoCraftCatalog.StepSummary(step) + "）";
                SetStatus(stepTitle + "：准备中…");
                Engine.Log("自动制作：" + stepTitle + " 开始。");

                ColorImage probe = Capture(client);
                string fullDiag;
                if (DetectBagFull(probe, client, out fullDiag))
                {
                    endReason = "背包或宝箱已满（" + stepTitle + " 前）";
                    try { SaveShot(client, "autocraft_bag_full.png"); } catch { }
                    Engine.Log("自动制作：检测到背包/宝箱已满（" + fullDiag + "），结束整个大方案。");
                    ended = true;
                    break;
                }

                ColorImage rimg;
                string diag;
                bool ringBagFull;
                if (!EnsureRing(sess, client, out rimg, out ringBagFull, out diag))
                {
                    if (StopNow()) return "已停止";
                    if (ringBagFull)
                    {
                        endReason = "背包或宝箱已满（" + stepTitle + "）";
                        try { SaveShot(client, "autocraft_bag_full.png"); } catch { }
                        Engine.Log("自动制作：检测到背包/宝箱已满（" + diag + "），结束整个大方案。");
                        ended = true;
                        break;
                    }
                    return "失败：" + stepTitle + " 无法进入制作类别菜单（" + diag + "）。";
                }

                if (step.Kind == "Gear")
                {
                    if (!SelectGearLevel(sess, client, step.LevelIndex, out diag))
                        return "失败：" + stepTitle + " 无法选择等级段（" + diag + "）。";
                    if (!EnsureRing(sess, client, out rimg, out ringBagFull, out diag))
                    {
                        if (StopNow()) return "已停止";
                        if (ringBagFull)
                        {
                            endReason = "背包或宝箱已满（" + stepTitle + "）";
                            try { SaveShot(client, "autocraft_bag_full.png"); } catch { }
                            Engine.Log("自动制作：检测到背包/宝箱已满（" + diag + "），结束整个大方案。");
                            ended = true;
                            break;
                        }
                        return "失败：" + stepTitle + " 选择等级后无法回到制作类别菜单（" + diag + "）。";
                    }
                    int cat = Math.Max(0, Math.Min(AutoCraftCatalog.Categories.Length - 1, step.CategoryIndex));
                    if (!FocusForPress(sess)) return "失败：无法保持游戏在前台。";
                    ClickBase(sess, client, GearPoints[cat, 0], GearPoints[cat, 1]);
                    Delay(350);
                }
                else
                {
                    if (!FocusForPress(sess)) return "失败：无法保持游戏在前台。";
                    ClickBase(sess, client, SoulstoneX, SoulstoneY);
                    Delay(350);
                    int stype = Math.Max(0, Math.Min(1, step.SoulTypeIndex));
                    if (!FocusForPress(sess)) return "失败：无法保持游戏在前台。";
                    ClickBase(sess, client, SoulTypePoints[stype, 0], SoulTypePoints[stype, 1]);
                    Delay(350);
                    if (!SelectDifficulty(sess, client, step.DifficultyIndex, out diag))
                        return "失败：" + stepTitle + " 无法选择难度（" + diag + "）。";
                }

                SetStatus(stepTitle + "：自动填充/制作中…");
                int res = CraftStep(i, step, sess, client, out diag);
                if (res == ResStop) return "已停止";
                if (res == ResTestNoCraft) return "测试：制作按钮已变蓝，未点击制作（" + diag + "）。";
                if (res == ResTestContinue)
                {
#if SOULTEST
                    try { SaveShot(client, "autocraft_nocraft_step" + (i + 1) + ".png"); } catch { }
#endif
                    Engine.Log("自动制作（测试干跑）：" + stepTitle + " 按钮可点，跳过制作，继续下一个小方案。");
                    continue;
                }
                if (res == ResError)
                    return "失败：" + stepTitle + "：" + diag;
                if (res == ResBagFull)
                {
                    endReason = "背包或宝箱已满（" + stepTitle + "）";
                    try { SaveShot(client, "autocraft_bag_full.png"); } catch { }
                    Engine.Log("自动制作：检测到背包/宝箱已满，结束整个大方案。");
                    ended = true;
                    break;
                }
                if (res == ResCount)
                    Engine.Log("自动制作：" + stepTitle + " 达到次数上限。");
                else
                    Engine.Log("自动制作：" + stepTitle + " 材料不足，转到下一个小方案。");
            }

            if (!ended) endReason = "全部小方案完成";
            if (StopNow()) return "已停止";

            // 收尾：先关闭魔方，方便后续排队任务或清理；然后再按勾选执行仓库存放/剩余物品处理。
            bool wasOpen;
            string cdiag;
            if (!Processor.EnsureCubeClosed(sess, client, out wasOpen, out cdiag))
                Engine.Log("自动制作：关闭魔方失败（" + cdiag + "），继续后续流程。");
            if (StopNow()) return "已停止";
            return RunCleanup(endReason);
        }
    }

    private static int CraftStep(int stepNo, AutoCraftStep step, InputSession sess, Rectangle client, out string diag)
    {
        diag = "";
        int limit = step.Count;
        int made = 0;
        while (true)
        {
            if (StopNow()) { diag = "stopped"; return ResStop; }
            if (!FocusForPress(sess)) { diag = "无法保持游戏在前台"; return ResError; }
            ColorImage probe = Capture(client);
            string fullDiag;
            if (DetectBagFull(probe, client, out fullDiag))
            {
                diag = fullDiag;
                return ResBagFull;
            }
            if (limit > 0 && made >= limit)
            {
                diag = "达到次数";
                return ResCount;
            }

            if (!FocusForPress(sess)) { diag = "无法保持游戏在前台"; return ResError; }
            ClickBase(sess, client, AutoFillX, AutoFillY);
            Delay(500);

            bool ready = false;
            string readyDiag = "";
            bool bagNow = false;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                if (StopNow()) { diag = "stopped"; return ResStop; }
                ColorImage img = Capture(client);
                string bd;
                if (DetectBagFull(img, client, out bd))
                {
                    bagNow = true;
                    diag = bd;
                    break;
                }
                string rd;
                if (CraftButtonReady(img, out rd))
                {
                    ready = true;
                    readyDiag = rd;
                    break;
                }
                readyDiag = rd;
                Delay(250);
            }
            if (bagNow) return ResBagFull;
            if (!ready)
            {
                diag = "自动填充后制作按钮未变蓝（" + readyDiag + "）";
#if SOULTEST
                try { SaveShot(client, "autocraft_nomaterial_test.png"); } catch { }
#endif
                return ResNoMaterial;
            }

#if SOULTEST
            if (TestNoCraft)
            {
                diag = readyDiag;
                try { SaveShot(client, "autocraft_nocraft_ready.png"); } catch { }
                if (TestNoCraftContinue) return ResTestContinue;
                return ResTestNoCraft;
            }
#endif

            if (!FocusForPress(sess)) { diag = "无法保持游戏在前台"; return ResError; }
            ClickBase(sess, client, CraftX, CraftY);
            made++;
            SetStatus("第 " + (stepNo + 1) + "/" + _steps.Count + " 小方案：已制作 " + made + " 次"
                + (limit > 0 ? " / " + limit : "（做完所有材料）"));
            Delay(800);
#if SOULTEST
            try { SaveShot(client, "autocraft_test_after_craft.png"); } catch { }
#endif

            // 制作后先检查是否满包；即使恰好达到次数，满包也要结束整个大方案。
            ColorImage after = Capture(client);
            string ad;
            if (DetectBagFull(after, client, out ad))
            {
                diag = ad;
                return ResBagFull;
            }
        }
    }

    private static bool SelectGearLevel(InputSession sess, Rectangle client, int levelIndex, out string diag)
    {
        diag = "";
        int idx = Math.Max(0, Math.Min(AutoCraftCatalog.Levels.Length - 1, levelIndex));
        if (!FocusForPress(sess)) { diag = "focus failed"; return false; }
        ClickBase(sess, client, LevelButtonX, LevelButtonY);
        Delay(300);
        if (!FocusForPress(sess)) { diag = "focus failed"; return false; }
        int y = LevelMenuFirstY + idx * LevelMenuStepY;
        ClickBase(sess, client, LevelMenuX, y);
        Delay(350);
        diag = "选择 " + AutoCraftCatalog.Levels[idx] + " @ y=" + y;
        return true;
    }

    private static bool SelectDifficulty(InputSession sess, Rectangle client, int difficultyIndex, out string diag)
    {
        diag = "";
        int idx = Math.Max(0, Math.Min(AutoCraftCatalog.Difficulties.Length - 1, difficultyIndex));
        if (!FocusForPress(sess)) { diag = "focus failed"; return false; }
        ClickBase(sess, client, DiffButtonX, DiffButtonY);
        Delay(300);
        if (!FocusForPress(sess)) { diag = "focus failed"; return false; }
        int y = DiffMenuFirstY + idx * DiffMenuStepY;
        ClickBase(sess, client, DiffMenuX, y);
        Delay(350);
        diag = "选择 " + AutoCraftCatalog.Difficulties[idx] + " @ y=" + y;
        return true;
    }

    // 制作结束会出现短暂的结果/满包界面，期间返回点击可能暂时无效。
    // 持续交替尝试“返回”和“中央按钮”，同时检查满包提示，最多约 25 秒。
    private static bool EnsureRing(InputSession sess, Rectangle client, out ColorImage img, out bool bagFull, out string diag)
    {
        img = null; bagFull = false; diag = "";
        for (int cycle = 0; cycle < 14; cycle++)
        {
            if (StopNow()) { diag = "stopped"; return false; }
            img = Capture(client);
            string bd;
            if (DetectBagFull(img, client, out bd)) { bagFull = true; diag = bd; return false; }
            if (RingOpen(img)) { diag = "ring open"; return true; }

            if (!FocusForPress(sess)) { diag = "focus failed"; return false; }
            ClickBase(sess, client, BackX, BackY);
            Delay(300);

            img = Capture(client);
            if (DetectBagFull(img, client, out bd)) { bagFull = true; diag = bd; return false; }
            if (RingOpen(img)) { diag = "ring open"; return true; }

            // 初始状态（尚未选类别）下“返回”无效，需要点中央图标打开八类菜单。
            if (!FocusForPress(sess)) { diag = "focus failed"; return false; }
            ClickBase(sess, client, CenterX, CenterY);
            Delay(300);
        }
        img = Capture(client);
        string finalDiag;
        if (DetectBagFull(img, client, out finalDiag)) { bagFull = true; diag = finalDiag; return false; }
        bool ok = RingOpen(img);
        diag = ok ? "ring open" : "ring not found";
        return ok;
    }

    private static bool RingOpen(ColorImage img)
    {
        if (img == null || _tRing == null) return false;
        Rectangle region = new Rectangle(Px(735), Px(365), Px(140), Px(140));
        MatchHit h = Matcher.Find(img, _tRing, region, new double[] { 0.95, 1.0, 1.05 }, 3, 2);
        return h.Score >= 0.75;
    }

    private static bool CraftButtonReady(ColorImage img, out string diag)
    {
        diag = "";
        if (img == null) return false;
        int x0 = Px(830), y0 = Px(513), w = Px(80), h = Px(28);
        int blue = 0, n = 0;
        long sr = 0, sg = 0, sb = 0;
        for (int y = y0; y < y0 + h && y < img.H; y++)
        {
            if (y < 0) continue;
            for (int x = x0; x < x0 + w && x < img.W; x++)
            {
                if (x < 0) continue;
                int i = y * img.W + x;
                int r = img.R[i], g = img.G[i], b = img.B[i];
                n++;
                sr += r; sg += g; sb += b;
                // 蓝色底是“可制作”状态；灰色底不具备这个蓝色优势。
                if (b > r + 24 && b > g + 8 && b > 55) blue++;
            }
        }
        diag = "blue=" + blue + "/" + n + " meanRGB="
            + (n > 0 ? (sr / n) + "," + (sg / n) + "," + (sb / n) : "0,0,0");
        return blue >= 150;
    }

    private static bool DetectBagFull(ColorImage img, Rectangle client, out string diag)
    {
        diag = "";
        if (img == null) return false;
        double score;
        if (DetectInvenFull(img, InvenRegion(client), out score))
        {
            diag = "INVEN FULL score=" + score.ToString("0.000");
            return true;
        }
        if (_tBagFull != null)
        {
            Rectangle reg = new Rectangle(Px(560), Px(220), Px(390), Px(360));
            MatchHit h = Matcher.Find(img, _tBagFull, reg, new double[] { 0.98, 1.0, 1.02 }, 3, 2);
            if (h.Score >= 0.78)
            {
                diag = "背包中没有空位 score=" + h.Score.ToString("0.000");
                return true;
            }
        }
        return false;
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
            if (h.Score >= 0.70) return true;
        }
        if (_tInvenText != null)
        {
            MatchHit ht = Matcher.Find(img, _tInvenText, region, new double[] { 1.0 }, 2, 1);
            if (ht.Score > bestScore) bestScore = ht.Score;
            if (ht.Score >= 0.80) return true;
        }
        return false;
    }

    private static Rectangle InvenRegion(Rectangle client)
    {
        return new Rectangle((int)(client.Width * 0.25), (int)(client.Height * 0.62),
                             (int)(client.Width * 0.50), (int)(client.Height * 0.36));
    }

    private static string RunCleanup(string reason)
    {
        bool store = AppSettings.I.AutoCraftAfterFullStore;
        bool process = AppSettings.I.AutoCraftAfterFullProcess;
        if (!store && !process) return "完成：" + reason + "，未执行后续清理";
        if (StopNow()) return "已停止";

        if (store)
        {
            SetStatus("仓库存放中…");
            Engine.Log("自动制作：开始执行一次仓库存放。");
            int moved = WarehouseSorter.Run();
            Engine.Log("自动制作：仓库存放完成，移动 " + moved + " 件；" + WarehouseSorter.LastDiag);
        }
        if (StopNow()) return "已停止";
        if (process)
        {
            SetStatus("剩余物品处理中…");
            Engine.Log("自动制作：开始执行一次剩余物品处理（不跑自动合成方案）。");
            string pr = Processor.RunConfiguredDestroy();
            Engine.Log("自动制作：剩余物品处理完成：" + pr + "；" + Processor.LastDiag);
        }
        if (StopNow()) return "已停止";
        return "完成：" + reason + "，已按勾选执行后续清理";
    }

    private static bool LoadTemplates()
    {
        if (_tplLoaded) return true;
        try
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "templates");
            _tRing = Tpl.Load(Path.Combine(dir, "craft_ring_weapon.png"));
            _tInvenR = Tpl.Load(Path.Combine(dir, "soul_inven_r.png"));
            _tInvenB = Tpl.Load(Path.Combine(dir, "soul_inven_b.png"));
            _tInvenG = Tpl.Load(Path.Combine(dir, "soul_inven_g.png"));
            _tInvenText = Tpl.Load(Path.Combine(dir, "soul_inven_text.png"));
            _tBagFull = Tpl.Load(Path.Combine(dir, "craft_bagfull.png"));
            _tplLoaded = true;
            return true;
        }
        catch (Exception ex)
        {
            Engine.Log("自动制作：模板加载失败 " + ex.Message);
            return false;
        }
    }

    private static bool FocusForPress(InputSession sess)
    {
        if (sess.Focus()) return true;
#if SOULTEST
        if (TestRetryFocus)
        {
            DateTime until = DateTime.Now.AddSeconds(25);
            while (DateTime.Now < until && !_cancel)
            {
                Thread.Sleep(300);
                if (sess.Focus()) return true;
            }
        }
#endif
        return false;
    }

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

    private static void SetStatus(string s) { _status = s; }

    private static int Px(double value)
    {
        return (int)Math.Round(value * UiGeometry.Factor);
    }

    private static void ClickBase(InputSession sess, Rectangle client, int bx, int by)
    {
        sess.Click(client.X + Px(bx), client.Y + Px(by), false);
    }

    private static ColorImage Capture(Rectangle client)
    {
        using (Bitmap bmp = Native.Capture(client))
        {
            return ColorImage.FromBitmap(bmp);
        }
    }

    private static MatchHit Match(Tpl tpl, ColorImage img, Rectangle region)
    {
        return Matcher.Find(img, tpl, region, new double[] { 0.95, 1.0, 1.05 }, 3, 2);
    }

    private static void SaveShot(Rectangle client, string name)
    {
        string dir = Path.Combine(Application.StartupPath, "shots");
        Directory.CreateDirectory(dir);
        using (Bitmap bmp = Native.Capture(client))
        {
            bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
        }
    }
}
