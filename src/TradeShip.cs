using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// 贸易船自动流程（独立手动任务）。
// 规则：只处理“装备/饰品/材料”中传奇(LEG)及以上品质的可见物品；圣物/圣物匣/污染圣物不处理。
// F9 不停止本功能（保留 8 小时冷却）；F10 只停止本功能，不碰主循环/清灵魂石。
// 与主循环、清灵魂石共用 Engine.AutomationGate；操作期间置 Active，主循环会让路。
public static class TradeShipAuto
{
    private enum WorkOutcome { Continue, Stop, Retry }

    private const int BaseSlotCount = 4;             // 未购买贸易船DLC
    private const int DlcSlotCount = 9;              // DLC：上排5格 + 下排4格
    private const double TitleOffsetX = 105.0;       // trade_title.png 相对贸易船窗口左上角
    private const double TitleOffsetY = 23.0;
    private const double SlotLeft = 105.0;           // 未购买DLC；4 个格子横向排列
    private const double SlotTop = 119.0;
    private const double SlotPitch = 38.0;
    private const double SlotSize = 36.0;
    // DLC 实测（1x，970x892）：上排5格、下排4格；36x36，列距40，行距40。
    private const int DlcTopRowCount = 5;
    private const double DlcSlotLeft = 100.0;
    private const double DlcSlotTop = 124.0;
    private const double DlcSlotPitch = 40.0;
    private const double DlcRowPitch = 40.0;
    private const double CloseBtnX = 290.0;          // 贸易船窗口关闭按钮
    private const double CloseBtnY = 38.0;
    private const double ChangeTypeMinGrade = 3.0;  // 传奇：COM0 UNC1 RAR2 LEG3 IMM4 ...
    private const double IconThreshold = 0.72;
    private const double TitleThreshold = 0.78;
    private const double ShipIconThreshold = 0.72;
    // 打勾会上传 Steam，游戏会联网并出现短暂黑屏/不可点击；等倒计时出现后再留出稳定时间。
    private const int UploadTimerTimeoutMs = 90000;
    private const int UploadSettleMs = 8000;

    private static int SlotCountNow { get { return AppSettings.I.TradeShipDlcBought ? DlcSlotCount : BaseSlotCount; } }

    // 当前格子相对窗口左上角的坐标（逻辑像素，乘 f 才是客户区像素）。
    private static void GetSlotCell(int slot, out double left, out double top)
    {
        if (AppSettings.I.TradeShipDlcBought)
        {
            if (slot < DlcTopRowCount)
            {
                left = DlcSlotLeft + slot * DlcSlotPitch;
                top = DlcSlotTop;
            }
            else
            {
                left = DlcSlotLeft + (slot - DlcTopRowCount) * DlcSlotPitch;
                top = DlcSlotTop + DlcRowPitch;
            }
        }
        else
        {
            left = SlotLeft + slot * SlotPitch;
            top = SlotTop;
        }
    }

    private static int CountActiveSlots(bool[] active)
    {
        if (active == null) return 0;
        int n = 0;
        foreach (bool b in active) if (b) n++;
        return n;
    }

    private static readonly object StateLock = new object();
    private static volatile bool _running;
    private static volatile bool _cancel;
    private static volatile bool _active;
    private static volatile bool _waitingForTurn;
    private static volatile string _status = "未运行";
    private static volatile string _stopReason = "";
    private static long _nextCheckUtcTicks;
    private static Thread _thread;
    private static bool _tplLoaded;
    private static Tpl _tTitle, _tShipIcon, _tCheckIcon, _tCloseIcon;
    private static readonly Regex TimeRx = new Regex(@"(\d{1,2})\s*[:：]\s*(\d{2})", RegexOptions.Compiled);

    public static bool Running { get { return _running; } }
    public static bool Active { get { return _active; } }
    public static bool WaitingForTurn { get { return _waitingForTurn; } }

    public static DateTime NextCheckUtc
    {
        get { return new DateTime(Interlocked.Read(ref _nextCheckUtcTicks), DateTimeKind.Utc); }
    }

    public static string GetStatusText() { return _status; }

    public static void ResetTemplateCaches() { _tplLoaded = false; }

    // 只读诊断：打开贸易船读取窗口/槽位/倒计时/悬停图标，不点击任何物品按钮。
    public static string DebugInspect()
    {
        bool openedHere = false;
        if (!Monitor.TryEnter(Engine.AutomationGate, 3000)) return "busy: 主循环/其他自动流程占用中";
        try
        {
            if (_running) return "trade ship is running";
            if (!LoadTemplates()) return "模板加载失败: " + TemplateDiag;
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) return "no game";
            Rectangle client = Native.ClientOnScreen(game);
            using (InputSession sess = new InputSession(game))
            {
                if (!sess.Focus()) return "focus failed";
                ColorImage img = Capture(client);
                double f = UiGeometry.Factor;
                MatchHit title = FindTitle(img, client);
                bool wasOpen = title.Score >= TitleThreshold;
                StringBuilder sb = new StringBuilder();
                sb.Append("title0=").Append(Score(title.Score));
                if (!wasOpen)
                {
                    string diag;
                    if (!EnsureTradeShipOpen(sess, client, ref img, out title, out diag))
                        return sb.ToString() + " openFail=" + diag;
                    openedHere = true;
                }
                title = FindTitle(img, client);
                int ox, oy; OriginFromTitle(title, out ox, out oy);
                sb.Append(" open=").Append(title.Score >= TitleThreshold)
                  .Append(" title=").Append(Score(title.Score))
                  .Append(" origin=").Append(ox).Append(",").Append(oy)
                  .Append(" factor=").Append(f.ToString("0.000", CultureInfo.InvariantCulture))
                  .Append(" slots=").Append(SlotCountNow)
                  .Append(" dlc=").Append(AppSettings.I.TradeShipDlcBought);
                int[] secs; bool[] occupied; string tdiag;
                int max = ReadSlotTimers(client, ox, oy, f, out secs, out occupied, out tdiag);
                sb.Append(" timers=").Append(FormatSecs(secs)).Append(" max=").Append(max).Append(" ocr=").Append(tdiag);
                // 悬停读取每个格子的图标（不点击）
                StringBuilder ids = new StringBuilder();
                for (int i = 0; i < SlotCountNow; i++)
                {
                    MatchHit ck, cl;
                    DetectSlotIcons(sess, client, ox, oy, f, i, out ck, out cl);
                    ids.Append("[").Append(i).Append(" ck=").Append(Score(ck.Score)).Append(" cl=").Append(Score(cl.Score)).Append("]");
                }
                sb.Append(" hoverIcons=").Append(ids);
                if (openedHere)
                {
                    string cdiag;
                    bool closed = CloseTradeShipIfOpen(sess, client, out cdiag);
                    sb.Append(" close=").Append(closed).Append(" closeDiag=").Append(cdiag);
                }
                return sb.ToString();
            }
        }
        catch (Exception ex)
        {
            return "error: " + ex.Message;
        }
        finally { Monitor.Exit(Engine.AutomationGate); }
    }

    // 只读布局测试：关闭贸易船 → 打开仓库/贸易库页 → 打开贸易船，不移动物品。
    public static string DebugLayout()
    {
        if (!Monitor.TryEnter(Engine.AutomationGate, 3000)) return "busy";
        try
        {
            if (_running) return "running";
            if (!LoadTemplates()) return "模板加载失败: " + TemplateDiag;
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) return "no game";
            Rectangle client = Native.ClientOnScreen(game);
            using (InputSession sess = new InputSession(game))
            {
                if (!sess.Focus()) return "focus failed";
                ColorImage img = Capture(client);
                MatchHit title = FindTitle(img, client);
                bool wasOpen = title.Score >= TitleThreshold;
                string diag;
                bool closed = CloseTradeShipIfOpen(sess, client, out diag);
                img = Capture(client);
                MatchHit wh = Engine.EnsureWarehouseViaMenu(sess, client, ref img);
                string pdiag = "";
                bool pageOk = false;
                if (wh.Score >= 0.6)
                    pageOk = Engine.SelectWarehousePage(sess, client, wh, AppSettings.I.TradeLibraryPage, out pdiag);
                Thread.Sleep(350);
                img = Capture(client);
                MatchHit title2;
                bool openOk = EnsureTradeShipOpen(sess, client, ref img, out title2, out diag);
                return "wasOpen=" + wasOpen + " closed=" + closed + " closeDiag=" + diag
                    + " wh=" + Score(wh.Score) + " page=" + AppSettings.I.TradeLibraryPage + " pageOk=" + pageOk + " pageDiag=" + pdiag
                    + " openOk=" + openOk + " title=" + Score(title2.Score) + " openDiag=" + diag
                    + " factor=" + UiGeometry.Factor.ToString("0.000", CultureInfo.InvariantCulture);
            }
        }
        catch (Exception ex) { return "error: " + ex.Message; }
        finally { Monitor.Exit(Engine.AutomationGate); }
    }

    public static bool Start()
    {
        lock (StateLock)
        {
            if (_running) return false;
            string pageReason;
            if (!CheckTradePage(out pageReason))
            {
                _status = "未启动：" + pageReason;
                Engine.Log("贸易船：" + pageReason + "；未启动。");
                AppSettings.I.TradeShipRunning = false;
                AppSettings.Save(System.Windows.Forms.Application.StartupPath);
                return false;
            }
            _running = true;
            _cancel = false;
            _active = false;
            _waitingForTurn = false;
            _stopReason = "";
            _status = "准备中…";
            LoadSavedNextCheck();
            AppSettings.I.TradeShipRunning = true;
            AppSettings.Save(System.Windows.Forms.Application.StartupPath);
            Thread t = new Thread(Worker);
            t.IsBackground = true;
            t.Name = "TradeShipAuto";
            try { t.SetApartmentState(ApartmentState.MTA); } catch { }
            _thread = t;
            t.Start();
        }
        Engine.Log("贸易船：已启动。首次检查会以游戏内倒计时为准校正；只处理传奇及以上装备/饰品/材料。");
        return true;
    }

    public static void ResumeIfNeeded()
    {
        if (!AppSettings.I.TradeShipRunning) return;
        if (_running) return;
        Engine.Log("贸易船：检测到上次退出时为运行状态，自动恢复；首次检查会重新读取游戏倒计时。");
        if (!Start())
        {
            AppSettings.I.TradeShipRunning = false;
            AppSettings.Save(System.Windows.Forms.Application.StartupPath);
            Engine.Log("贸易船：自动恢复失败，已置为停止，请到贸易船页查看原因。");
        }
    }

    // 手动停止/F10 共用。只停止贸易船；不写 Engine.StopRequested/HardStopRequested。
    public static void Stop(string reason)
    {
        bool was;
        lock (StateLock)
        {
            if (!_running || _cancel) return;
            _cancel = true;
            _stopReason = reason ?? "手动停止";
            was = true;
            _status = "正在停止…（" + _stopReason + "）";
        }
        if (!was) return;
        // 保留 NextCheck 记录；下次启动时从游戏倒计时重新校正。
        AppSettings.I.TradeShipRunning = false;
        AppSettings.Save(System.Windows.Forms.Application.StartupPath);
        Engine.Log("贸易船：收到停止请求（" + _stopReason + "）；游戏内 8 小时冷却和内部计时记录保留，下次启动重新校正。");
    }

    private static bool CheckTradePage(out string reason)
    {
        reason = "";
        int pc = AppSettings.I.PageCount;
        int page = AppSettings.I.TradeLibraryPage;
        if (page < 1 || page > pc)
        {
            reason = "贸易库第" + page + "页超出当前仓库页数（" + pc + "页；未勾选仓库DLC时仅1~4页）";
            return false;
        }
        return true;
    }

    private static void LoadSavedNextCheck()
    {
        long ticks = 0;
        string s = AppSettings.I.TradeShipNextCheckUtc;
        if (!string.IsNullOrEmpty(s))
        {
            DateTime d;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d))
                ticks = d.ToUniversalTime().Ticks;
        }
        Interlocked.Exchange(ref _nextCheckUtcTicks, ticks);
    }

    private static void SaveNextCheck(DateTime utc)
    {
        utc = utc.ToUniversalTime();
        Interlocked.Exchange(ref _nextCheckUtcTicks, utc.Ticks);
        AppSettings.I.TradeShipNextCheckUtc = utc.ToString("o", CultureInfo.InvariantCulture);
        AppSettings.Save(System.Windows.Forms.Application.StartupPath);
    }

    public static string GetNextCheckText()
    {
        DateTime d = NextCheckUtc;
        if (d.Ticks <= 0) return "";
        DateTime local = d.ToLocalTime();
        TimeSpan left = d - DateTime.UtcNow;
        if (left.TotalSeconds > 0)
            return "下次检查 " + local.ToString("HH:mm:ss") + "（还剩 " + FormatSecs((int)Math.Min(left.TotalSeconds, int.MaxValue)) + "）";
        return "下次检查时间已到（" + local.ToString("HH:mm:ss") + "），等待执行";
    }

    private static void SetStatus(string s) { _status = s; }

    private static void Worker()
    {
        string result = "已停止";
        try
        {
            if (!LoadTemplates()) { result = "失败：贸易船模板缺失"; SetStatus(result); return; }
            while (!_cancel)
            {
                // 先等主循环正在执行的这一轮和清灵魂石结束；主循环只在倒计时时不占用。
                WaitForTurn();
                if (_cancel) break;
                bool got = false;
                while (!_cancel)
                {
                    if (MainForm.MainLoopBusyNow || SoulstoneAutoOpen.Active || AutoCraftAuto.Active)
                    {
                        _waitingForTurn = true;
                        SetStatus("等待主循环/清灵魂石/自动制作结束…");
                        Delay(200);
                        continue;
                    }
                    _waitingForTurn = false;
                    if (Monitor.TryEnter(Engine.AutomationGate, 120))
                    {
                        got = true;
                        break;
                    }
                }
                if (!got) break;
                WorkOutcome outcome = WorkOutcome.Retry;
                try
                {
                    if (_cancel) break;
                    if (MainForm.MainLoopBusyNow || SoulstoneAutoOpen.Active || AutoCraftAuto.Active)
                    {
                        _waitingForTurn = true;
                        SetStatus("等待主循环/清灵魂石/自动制作结束…");
                        continue;
                    }
                    _waitingForTurn = false;
                    _active = true;
                    outcome = WorkOnce();
                }
                catch (Exception ex)
                {
                    SetStatus("已停止：异常 " + ex.Message);
                    Engine.Log("贸易船：异常：" + ex.Message);
                    outcome = WorkOutcome.Stop;
                }
                finally
                {
                    // 正常结束、报错或 F10 取消后，确保贸易船窗口不再挡住主循环的方块。
                    try { CloseTradeShipForCleanup(); } catch { }
                    _active = false;
                    Monitor.Exit(Engine.AutomationGate);
                }

                if (outcome == WorkOutcome.Stop)
                {
                    _cancel = true;
                    break;
                }
                if (outcome == WorkOutcome.Retry)
                {
                    SetStatus("等待游戏窗口…");
                    Delay(2000);
                    continue;
                }
                DateTime next = NextCheckUtc;
                while (!_cancel)
                {
                    TimeSpan left = next - DateTime.UtcNow;
                    if (left.TotalSeconds <= 0) break;
                    SetStatus("等待贸易船冷却，剩余 " + FormatSecs((int)Math.Min(left.TotalSeconds, int.MaxValue)));
                    Delay(250);
                }
                if (_cancel) break;
                // 到点后立即重新打开贸易船核对游戏倒计时。
            }
        }
        catch (Exception ex)
        {
            result = "失败：" + ex.Message;
            Engine.Log("贸易船：线程异常：" + ex.Message);
            SetStatus("已停止：" + ex.Message);
        }
        finally
        {
            bool stoppedBy = _cancel;
            _running = false;
            _active = false;
            _waitingForTurn = false;
            AppSettings.I.TradeShipRunning = false;
            AppSettings.Save(System.Windows.Forms.Application.StartupPath);
            if (stoppedBy)
            {
                string why = string.IsNullOrEmpty(_stopReason) ? "流程结束" : _stopReason;
                if (_status.StartsWith("已停止")) result = _status;
                else result = "已停止（" + why + "）";
                SetStatus(result);
            }
            else
            {
                SetStatus(result);
            }
            Engine.Log("贸易船：" + result + "；内部计时保留，下次启动先读取游戏倒计时校正。");
            // 仅清自己的取消态；不能 ResetStop/ClearHardStop，否则会影响 F9 其他流程。
            _cancel = false;
        }
    }

    private static void WaitForTurn()
    {
        _waitingForTurn = true;
        while (!_cancel && (MainForm.MainLoopBusyNow || SoulstoneAutoOpen.Active || AutoCraftAuto.Active))
        {
            SetStatus("等待主循环/清灵魂石/自动制作结束…");
            Delay(200);
        }
        _waitingForTurn = false;
    }

    private static void Delay(int ms)
    {
        DateTime until = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < until)
        {
            if (_cancel) return;
            int left = (int)(until - DateTime.Now).TotalMilliseconds;
            Thread.Sleep(Math.Max(10, Math.Min(80, left)));
        }
    }

    private static WorkOutcome WorkOnce()
    {
        string pageReason;
        if (!CheckTradePage(out pageReason))
        {
            SetStatus("已停止：" + pageReason);
            Engine.Log("贸易船：" + pageReason + "；流程停止。");
            return WorkOutcome.Stop;
        }
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero)
        {
            SetStatus("等待游戏窗口…");
            return WorkOutcome.Retry;
        }
        Rectangle client = Native.ClientOnScreen(game);
        using (InputSession sess = new InputSession(game))
        {
            if (_cancel) return WorkOutcome.Stop;
            if (!sess.Focus()) { SetStatus("已停止：无法聚焦游戏"); return WorkOutcome.Stop; }
            SetStatus("打开贸易船，检查倒计时…");
            ColorImage img = Capture(client);
            double f = UiGeometry.Factor;
            MatchHit title = FindTitle(img, client);
            string diag;
            if (title.Score < TitleThreshold)
            {
                if (!EnsureTradeShipOpen(sess, client, ref img, out title, out diag))
                {
                    if (_cancel) return WorkOutcome.Stop;
                    SetStatus("已停止：无法打开贸易船（" + diag + "）");
                    Engine.Log("贸易船：" + _status);
                    return WorkOutcome.Stop;
                }
            }
            if (_cancel) return WorkOutcome.Stop;
            title = FindTitle(img, client);
            int ox, oy; OriginFromTitle(title, out ox, out oy);
            int[] secs; bool[] occupied; string tdiag;
            SetStatus("读取贸易船倒计时…");
            int max = ReadSlotTimers(client, ox, oy, f, out secs, out occupied, out tdiag);
            if (_cancel) return WorkOutcome.Stop;
            int slotCount = SlotCountNow;
            int active = CountActiveSlots(occupied);
            if (active >= slotCount)
            {
                if (max <= 0) max = 8 * 3600;
                SaveNextCheck(DateTime.UtcNow.AddSeconds(max));
                CloseTradeShipIfOpen(sess, client, out diag);
                SetStatus("等待贸易船冷却，剩余 " + FormatSecs(max));
                Engine.Log("贸易船：全部 " + slotCount + " 格在冷却（" + tdiag + "），按当前最新倒计时 " + FormatSecs(max) + " 等待。");
                return WorkOutcome.Continue;
            }
            if (active > 0)
                Engine.Log("贸易船：当前 " + active + " 格在冷却，还有 " + (slotCount - active) + " 个空位，先补空位。");

            SetStatus("打开贸易库第" + AppSettings.I.TradeLibraryPage + "页…");
            CloseTradeShipIfOpen(sess, client, out diag);
            if (_cancel) return WorkOutcome.Stop;
            img = Capture(client);
            MatchHit wh = Engine.EnsureWarehouseViaMenu(sess, client, ref img);
            if (_cancel) return WorkOutcome.Stop;
            if (wh.Score < 0.6)
            {
                SetStatus("已停止：无法打开仓库");
                Engine.Log("贸易船：无法打开仓库；" + diag);
                return WorkOutcome.Stop;
            }
            string pdiag;
            if (!Engine.SelectWarehousePage(sess, client, wh, AppSettings.I.TradeLibraryPage, out pdiag))
            {
                if (_cancel) return WorkOutcome.Stop;
                SetStatus("已停止：无法打开贸易库第" + AppSettings.I.TradeLibraryPage + "页（" + pdiag + "）");
                Engine.Log("贸易船：" + _status);
                return WorkOutcome.Stop;
            }
            Thread.Sleep(350);
            if (_cancel) return WorkOutcome.Stop;
            img = Capture(client);
            if (!EnsureTradeShipOpen(sess, client, ref img, out title, out diag))
            {
                if (_cancel) return WorkOutcome.Stop;
                SetStatus("已停止：无法同时打开贸易船和仓库（" + diag + "）");
                Engine.Log("贸易船：" + _status);
                return WorkOutcome.Stop;
            }
            if (_cancel) return WorkOutcome.Stop;
            title = FindTitle(img, client);
            OriginFromTitle(title, out ox, out oy);
            SetStatus("整理已完成箱子…");
            int closed = CloseCompletedBoxes(sess, client, ox, oy, f);
            if (_cancel) return WorkOutcome.Stop;
            if (closed > 0) Engine.Log("贸易船：已关闭 " + closed + " 个已完成箱子，腾出交易格。");

            int[] secsNow; bool[] occupiedNow; string tdiagNow;
            int maxNow = ReadSlotTimers(client, ox, oy, f, out secsNow, out occupiedNow, out tdiagNow);
            if (_cancel) return WorkOutcome.Stop;
            int activeNow = CountActiveSlots(occupiedNow);
            int freeSlots = slotCount - activeNow;
            if (freeSlots <= 0)
            {
                if (maxNow <= 0) maxNow = 8 * 3600;
                SaveNextCheck(DateTime.UtcNow.AddSeconds(maxNow));
                CloseTradeShipIfOpen(sess, client, out diag);
                SetStatus("等待贸易船冷却，剩余 " + FormatSecs(maxNow));
                Engine.Log("贸易船：整理后 " + slotCount + " 格均在冷却（" + tdiagNow + "），按当前最新倒计时 " + FormatSecs(maxNow) + " 等待。");
                return WorkOutcome.Continue;
            }

            SetStatus(activeNow > 0
                ? "扫描贸易库并上船（空位 " + freeSlots + " 个）…"
                : "扫描贸易库并上船…");
            int attempted; string ldiag; int lastSlot; int lastTimerSec;
            int uploaded = LoadTradeItems(sess, client, wh, ox, oy, f, freeSlots, out attempted, out ldiag, out lastSlot, out lastTimerSec);
            if (_cancel) return WorkOutcome.Stop;
            if (uploaded < 0)
            {
                CloseTradeShipIfOpen(sess, client, out diag);
                SetStatus("已停止：" + ldiag);
                Engine.Log("贸易船：上船/打勾失败：" + ldiag);
                return WorkOutcome.Stop;
            }
            if (uploaded == 0 && activeNow == 0)
            {
                CloseTradeShipIfOpen(sess, client, out diag);
                SetStatus("已停止：贸易库没有可上传的物品（请手动整理后重新启动）");
                Engine.Log("贸易船：本轮没有可上传物品且没有冷却；尝试 " + attempted + " 件。已停止，需玩家手动整理后重新启动。");
                return WorkOutcome.Stop;
            }

            if (uploaded > 0)
            {
                // 用最后一件上船时已经确认的该格倒计时重新计时。
                // 最后一件补齐后游戏会自动收起贸易船窗口，不能再依赖上传后的全格补读。
                int waitSec = lastTimerSec > 0 ? lastTimerSec : 8 * 3600;
                string waitSource = lastTimerSec > 0
                    ? "最后上传的第" + (lastSlot + 1) + "格"
                    : "最后上传格倒计时读取失败，保守8小时";
                SaveNextCheck(DateTime.UtcNow.AddSeconds(waitSec));
                CloseTradeShipIfOpen(sess, client, out diag);
                SetStatus("已上传 " + uploaded + " 件；按" + waitSource + "等待冷却");
                Engine.Log("贸易船：本轮上传 " + uploaded + " 件（最后上船第 " + (lastSlot >= 0 ? (lastSlot + 1).ToString() : "?") + " 格），按" + waitSource + "倒计时 " + FormatSecs(waitSec) + " 重新计时。");
                return WorkOutcome.Continue;
            }

            // 本轮没有上传，但已有冷却：读取当前最新倒计时继续等待。
            SetStatus("读取现有冷却倒计时…");
            Thread.Sleep(400);
            if (_cancel) return WorkOutcome.Stop;
            int[] afterSecs; bool[] occupiedAfter; string adiag;
            int maxAfter = ReadSlotTimers(client, ox, oy, f, out afterSecs, out occupiedAfter, out adiag);
            if (_cancel) return WorkOutcome.Stop;
            int activeAfter = CountActiveSlots(occupiedAfter);
            if (activeAfter == 0)
            {
                CloseTradeShipIfOpen(sess, client, out diag);
                SetStatus("已停止：贸易库没有可上传的物品（请手动整理后重新启动）");
                Engine.Log("贸易船：本轮没有可上传物品，冷却也正好结束；尝试 " + attempted + " 件。已停止，需玩家手动整理后重新启动。");
                return WorkOutcome.Stop;
            }
            int latestWaitSec = maxAfter > 0 ? maxAfter : maxNow;
            string latestWaitSource = maxAfter > 0 ? "当前最新冷却" : (maxNow > 0 ? "当前最新冷却" : "倒计时读取失败，保守8小时");
            if (latestWaitSec <= 0) latestWaitSec = 8 * 3600;
            SaveNextCheck(DateTime.UtcNow.AddSeconds(latestWaitSec));
            CloseTradeShipIfOpen(sess, client, out diag);
            SetStatus("本轮无新增上传；按" + latestWaitSource + "等待 " + FormatSecs(latestWaitSec));
            Engine.Log("贸易船：有空闲格但本轮没有可上传物品；按" + latestWaitSource + "倒计时 " + FormatSecs(latestWaitSec) + " 继续等待（" + adiag + "）。");
            return WorkOutcome.Continue;
        }
    }

    // 悬停当前贸易船格子，找红色关闭/绿色确认图标；只悬停，不点击。
    private static void DetectSlotIcons(InputSession sess, Rectangle client, int ox, int oy, double f,
        int slot, out MatchHit check, out MatchHit close)
    {
        check = None(); close = None();
        if (_cancel) return;
        if (Native.GetForegroundWindow() != sess.Game) sess.Focus();
        double sl, st; GetSlotCell(slot, out sl, out st);
        int cx = ox + (int)Math.Round((sl + SlotSize / 2.0) * f);
        int cy = oy + (int)Math.Round((st + SlotSize / 2.0) * f);
        Native.HoverTo(client.X + cx, client.Y + cy);
        Delay(420);
        if (_cancel) return;
        ColorImage img = Capture(client);
        Rectangle reg = new Rectangle(
            ox + (int)Math.Round((sl - 8) * f),
            oy + (int)Math.Round((st - 70) * f),
            Math.Max(10, (int)Math.Round(64 * f)),
            Math.Max(10, (int)Math.Round(84 * f)));
        if (_tCheckIcon != null) check = Matcher.Find(img, _tCheckIcon, reg, new double[] { 1.0 }, 1, 1);
        if (_tCloseIcon != null) close = Matcher.Find(img, _tCloseIcon, reg, new double[] { 1.0 }, 1, 1);
    }

    private static int CloseCompletedBoxes(InputSession sess, Rectangle client, int ox, int oy, double f)
    {
        int closed = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int slot = 0; slot < SlotCountNow; slot++)
            {
                if (_cancel) return closed;
                MatchHit ck, cl;
                DetectSlotIcons(sess, client, ox, oy, f, slot, out ck, out cl);
                if (_cancel) return closed;
                if (cl.Score >= IconThreshold)
                {
                    if (!ClickIcon(sess, client, cl)) continue;
                    closed++;
                    Delay(650);
                    if (_cancel) return closed;
                }
            }
            // 第一次扫描没有发现任何可关闭箱子时（通常是空库测试），不必再空扫一遍。
            if (pass == 0 && closed == 0) break;
        }
        return closed;
    }

    private static bool ClickIcon(InputSession sess, Rectangle client, MatchHit hit)
    {
        if (hit.Score < IconThreshold) return false;
        int x = client.X + hit.X + hit.W / 2;
        int y = client.Y + hit.Y + hit.H / 2;
        sess.Click(x, y, false);
        Delay(150);
        return true;
    }

    // 扫描“贸易库”当前可见页，按行从左到右挑选合格物品。返回上传件数；-1 表示操作失败。
    private static int LoadTradeItems(InputSession sess, Rectangle client, MatchHit wh, int ox, int oy, double f,
        int maxUploads, out int attempted, out string diag, out int lastSlot, out int lastTimerSec)
    {
        attempted = 0; diag = ""; lastSlot = -1; lastTimerSec = -1;
        int uploaded = 0;
        HashSet<string> tried = new HashSet<string>();
        for (int guard = 0; guard < 80 && !_cancel; guard++)
        {
            ParkCursor(client);
            ColorImage img = Capture(client);
            List<WarehouseSlotInfo> slots = BagScanner.ScanWarehouse(img, wh);
            if (slots == null) { diag = "扫描贸易库失败"; return -1; }
            WarehouseSlotInfo pick = null;
            // 扫描结果已是行优先（从上到下、每行从左到右）。
            foreach (WarehouseSlotInfo s in slots)
            {
                if (!IsTradeCandidate(s)) continue;
                string key = s.Sprite + "|" + s.Grade + "|" + s.IconX + "," + s.IconY;
                if (tried.Contains(key)) continue;
                pick = s; break;
            }
            if (pick == null) break;
            string pkey = pick.Sprite + "|" + pick.Grade + "|" + pick.IconX + "," + pick.IconY;
            tried.Add(pkey);
            attempted++;
            double cs = wh.Scale * 2.0;
            int cx = client.X + pick.IconX + (int)Math.Round(18 * cs);
            int cy = client.Y + pick.IconY + (int)Math.Round(16 * cs);

            if (pick.Locked && AppSettings.I.TradeItemMode != "unlocked")
            {
                bool unlocked = false;
                for (int a = 0; a < 2 && !_cancel; a++)
                {
                    sess.ClickWithAlt(cx, cy);
                    Delay(450);
                    ColorImage ui = Capture(client);
                    List<WarehouseSlotInfo> now = BagScanner.ScanWarehouse(ui, wh);
                    WarehouseSlotInfo same = FindAt(now, pick.IconX, pick.IconY);
                    if (same != null && !same.Locked) { unlocked = true; break; }
                    if (same == null) break; // 已经离开原格
                }
                if (!unlocked)
                {
                    // 如果 Alt+左键把它移走/改变位置，不再继续右键，避免误操作。
                    if (!_cancel) Engine.Log("贸易船：未能解锁 " + pick.Sprite + "（" + pick.Category + "/" + pick.Grade + "），跳过。");
                    continue;
                }
            }
            if (_cancel) break;

            sess.Click(cx, cy, true);
            Delay(650);
            if (_cancel) break;
            ParkCursor(client);
            ColorImage after = Capture(client);
            List<WarehouseSlotInfo> afterSlots = BagScanner.ScanWarehouse(after, wh);
            WarehouseSlotInfo sourceAfter = FindAt(afterSlots, pick.IconX, pick.IconY);

            // 判断是否真的上船：看交易格是否出现绿色打勾（可交易右键后才有），
            // 不再只依赖“原格消失”，这样材料堆叠每次只拿走1个时也能继续工作。
            int checkedSlot;
            bool clickedCheck = TryClickCheckIcon(sess, client, ox, oy, f, out checkedSlot);
            if (_cancel) break;
            if (clickedCheck)
            {
                int uploadedTimer; string wdiag;
                if (!WaitForUploadSettled(client, ox, oy, f, checkedSlot, out uploadedTimer, out wdiag))
                {
                    diag = wdiag;
                    return -1;
                }
                uploaded++;
                lastSlot = checkedSlot;
                lastTimerSec = uploadedTimer;
                // 材料堆叠可能只拿走1个并留在原格；允许同一堆叠继续作为后续候选。
                if (sourceAfter != null) tried.Remove(pkey);
                if (uploaded >= maxUploads) break;
                continue;
            }
            if (sourceAfter == null)
            {
                diag = "物品已上船但未识别到绿色打勾图标（" + pick.Sprite + "）";
                return -1;
            }
            Engine.Log("贸易船：右键未上船，跳过 " + pick.Sprite + "（" + pick.Category + "/" + pick.Grade + "）。");
        }
        if (_cancel) return uploaded;
        return uploaded;
    }

    // 尝试在4个格子上找到绿色打勾并点击；不点红色关闭。
    private static bool TryClickCheckIcon(InputSession sess, Rectangle client, int ox, int oy, double f, out int slotFound)
    {
        slotFound = -1;
        for (int attempt = 0; attempt < 2 && !_cancel; attempt++)
        {
            for (int slot = 0; slot < SlotCountNow && !_cancel; slot++)
            {
                MatchHit ck, cl;
                DetectSlotIcons(sess, client, ox, oy, f, slot, out ck, out cl);
                if (_cancel) return false;
                if (ck.Score >= IconThreshold)
                {
                    if (!ClickIcon(sess, client, ck)) continue;
                    slotFound = slot;
                    Delay(700);
                    return true;
                }
            }
            if (!_cancel) Delay(400);
        }
        return false;
    }

    // 读取某一个格子的倒计时文本/秒数（只做 OCR，不操作）。
    // 把鼠标停到窗口上方空白处，清掉物品悬停提示/高亮，避免遮住仓库格子导致扫描漏物品。
    private static void ParkCursor(Rectangle client)
    {
        Native.HoverTo(client.X + client.Width / 2, client.Y + 4);
        Delay(350);
    }

    private static int ReadSingleSlotTimer(Rectangle client, int ox, int oy, double f, int slot, out string text)
    {
        text = "";
        try
        {
            using (Bitmap full = Native.Capture(client))
            {
                double sl, st; GetSlotCell(slot, out sl, out st);
                Rectangle cropRect = new Rectangle(
                    ox + (int)Math.Round((sl - 5) * f),
                    oy + (int)Math.Round((st + 3) * f),
                    Math.Max(4, (int)Math.Round(50 * f)),
                    Math.Max(4, (int)Math.Round(28 * f)));
                Rectangle safe = Rectangle.Intersect(cropRect, new Rectangle(0, 0, full.Width, full.Height));
                if (safe.Width <= 3 || safe.Height <= 3) return -1;
                using (Bitmap crop = full.Clone(safe, PixelFormat.Format24bppRgb))
                using (Bitmap up = Upscale(crop, 4))
                    text = (TradeOcr.ReadText(up) ?? "").Trim();
            }
        }
        catch (Exception ex) { text = "ERR:" + ex.Message; }
        return ParseTimerSeconds(text);
    }

    // 打勾后等待这一次上传真正开始（倒计时出现），再等待黑屏/联网过渡结束。
    private static bool WaitForUploadSettled(Rectangle client, int ox, int oy, double f, int slot, out int timerSec, out string diag)
    {
        timerSec = -1; diag = "";
        // 打勾后鼠标仍停在图标附近，物品提示可能遮住格子；先移开再轮询倒计时。
        ParkCursor(client);
        DateTime end = DateTime.UtcNow.AddMilliseconds(UploadTimerTimeoutMs);
        string last = "";
        while (!_cancel && DateTime.UtcNow < end)
        {
            int s = ReadSingleSlotTimer(client, ox, oy, f, slot, out last);
            if (_cancel) return false;
            if (s > 0) { timerSec = s; break; }
            Delay(500);
        }
        if (_cancel) return false;
        if (timerSec <= 0)
        {
            diag = "点击打勾后未等到该格倒计时（上传可能仍在联网/黑屏；最后OCR=" + last + "）";
            return false;
        }
        // 游戏上传 Steam 有网络延迟，倒计时先出来时点击仍可能落空；再留一段稳定时间。
        Delay(UploadSettleMs);
        if (_cancel) return false;
        // 再确认贸易船窗口仍然正常；若被黑屏/加载遮住，最多再等 15 秒。
        DateTime titleEnd = DateTime.UtcNow.AddSeconds(15);
        while (!_cancel && DateTime.UtcNow < titleEnd)
        {
            ColorImage img = Capture(client);
            if (FindTitle(img, client).Score >= TitleThreshold) break;
            Delay(500);
        }
        if (_cancel) return false;
        return true;
    }

    private static WarehouseSlotInfo FindAt(List<WarehouseSlotInfo> slots, int iconX, int iconY)
    {
        if (slots == null) return null;
        foreach (WarehouseSlotInfo s in slots)
            if (Math.Abs(s.IconX - iconX) <= 4 && Math.Abs(s.IconY - iconY) <= 4) return s;
        return null;
    }

    private static bool IsTradeCandidate(WarehouseSlotInfo s)
    {
        if (s == null) return false;
        if (s.Category != "equipment" && s.Category != "accessory" && s.Category != "material") return false;
        if (AppData.GradeIndex(s.Grade) < (int)ChangeTypeMinGrade) return false;
        string mode = AppSettings.I.TradeItemMode;
        if (mode == "unlocked" && s.Locked) return false;
        if (mode == "locked" && !s.Locked) return false;
        return true;
    }

    private static List<int> ReadSlotSeconds(Rectangle client, int ox, int oy, double f, out bool[] occupied, out string diag)
    {
        diag = "";
        occupied = new bool[SlotCountNow];
        ParkCursor(client);
        List<int> list = new List<int>();
        using (Bitmap full = Native.Capture(client))
        {
            StringBuilder db = new StringBuilder();
            for (int i = 0; i < SlotCountNow; i++)
            {
                if (_cancel) break;
                double sl, st; GetSlotCell(i, out sl, out st);
                Rectangle cropRect = new Rectangle(
                    ox + (int)Math.Round((sl - 5) * f),
                    oy + (int)Math.Round((st + 3) * f),
                    Math.Max(4, (int)Math.Round(50 * f)),
                    Math.Max(4, (int)Math.Round(28 * f)));
                string text = "";
                bool hasTimerText = false;
                try
                {
                    Rectangle safe = Rectangle.Intersect(cropRect, new Rectangle(0, 0, full.Width, full.Height));
                    if (safe.Width > 3 && safe.Height > 3)
                    {
                        using (Bitmap crop = full.Clone(safe, PixelFormat.Format24bppRgb))
                        {
                            // 占用判断不依赖OCR结果：倒计时数字是低饱和亮色，空格子没有这种亮字。
                            int bright = 0;
                            for (int yy = 0; yy < crop.Height; yy++)
                                for (int xx = 0; xx < crop.Width; xx++)
                                {
                                    Color c = crop.GetPixel(xx, yy);
                                    int mx = Math.Max(c.R, Math.Max(c.G, c.B));
                                    int mn = Math.Min(c.R, Math.Min(c.G, c.B));
                                    if ((c.R + c.G + c.B) / 3 > 150 && mx - mn < 55) bright++;
                                }
                            hasTimerText = bright >= Math.Max(8, (int)Math.Round(18 * f * f));
                            using (Bitmap up = Upscale(crop, 4))
                            {
                                text = TradeOcr.ReadText(up) ?? "";
                                text = text.Trim();
                            }
                        }
                    }
                }
                catch (Exception ex) { text = "ERR:" + ex.Message; }
                if (i < occupied.Length) occupied[i] = hasTimerText;
                int sec = ParseTimerSeconds(text);
                list.Add(sec);
                db.Append(i).Append("=").Append(sec >= 0 ? FormatSecs(sec) : "?").Append("(").Append(text.Replace("\r", "").Replace("\n", " ")).Append(") ");
            }
            diag = db.ToString().Trim() + " " + TradeOcr.Diagnostic;
        }
        return list;
    }

    private static int ReadSlotTimers(Rectangle client, int ox, int oy, double f, out int[] secs, out bool[] occupied, out string diag)
    {
        List<int> list = ReadSlotSeconds(client, ox, oy, f, out occupied, out diag);
        secs = list.ToArray();
        int max = 0;
        foreach (int s in secs) if (s > max) max = s;
        return max;
    }

    private static int ParseTimerSeconds(string text)
    {
        if (string.IsNullOrEmpty(text)) return -1;
        Match m = TimeRx.Match(text.Replace('O', '0').Replace('o', '0'));
        if (!m.Success) return -1;
        int h, mi;
        if (!int.TryParse(m.Groups[1].Value, out h) || !int.TryParse(m.Groups[2].Value, out mi)) return -1;
        if (h < 0 || h > 23 || mi < 0 || mi > 59) return -1;
        return h * 3600 + mi * 60;
    }

    private static string FormatSecs(int sec)
    {
        if (sec < 0) return "?";
        int h = sec / 3600, m = (sec % 3600) / 60, s = sec % 60;
        return h.ToString("00") + ":" + m.ToString("00") + ":" + s.ToString("00");
    }

    private static string FormatSecs(int[] secs)
    {
        if (secs == null) return "";
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < secs.Length; i++)
        {
            if (i > 0) sb.Append("/");
            sb.Append(secs[i] < 0 ? "?" : FormatSecs(secs[i]));
        }
        return sb.ToString();
    }

    private static Bitmap Upscale(Bitmap src, int factor)
    {
        int w = Math.Max(1, src.Width * factor), h = Math.Max(1, src.Height * factor);
        Bitmap dst = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(dst))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, w, h));
        }
        return dst;
    }

    // 强制清理：忽略取消标志，用于贸易船流程退出前确认窗口已关闭，避免挡住主循环打开方块。
    private static void CloseTradeShipForCleanup()
    {
        try
        {
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) return;
            Rectangle client = Native.ClientOnScreen(game);
            ColorImage img = Capture(client);
            MatchHit title = FindTitle(img, client);
            if (title.Score < TitleThreshold) return;
            using (InputSession sess = new InputSession(game))
            {
                if (!sess.Focus())
                {
                    Engine.Log("贸易船：退出清理时无法聚焦游戏，未能关闭贸易船窗口。");
                    return;
                }
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    img = Capture(client);
                    title = FindTitle(img, client);
                    if (title.Score < TitleThreshold)
                    {
                        Engine.Log("贸易船：已关闭贸易船窗口。");
                        return;
                    }
                    int ox, oy; OriginFromTitle(title, out ox, out oy);
                    double f = UiGeometry.Factor;
                    sess.Click(client.X + ox + (int)Math.Round(CloseBtnX * f),
                        client.Y + oy + (int)Math.Round(CloseBtnY * f), false);
                    Thread.Sleep(550);
                }
                img = Capture(client);
                title = FindTitle(img, client);
                if (title.Score >= TitleThreshold)
                    Engine.Log("贸易船：退出时未能关闭贸易船窗口（title=" + Score(title.Score) + "）。");
                else
                    Engine.Log("贸易船：已关闭贸易船窗口。");
            }
        }
        catch (Exception ex)
        {
            try { Engine.Log("贸易船：退出清理贸易船窗口异常：" + ex.Message); } catch { }
        }
    }

    private static bool EnsureTradeShipOpen(InputSession sess, Rectangle client, ref ColorImage img,
        out MatchHit title, out string diag)
    {
        diag = "";
        title = None();
        if (_cancel) return false;
        img = Capture(client);
        title = FindTitle(img, client);
        if (title.Score >= TitleThreshold) return true;
        if (_cancel) return false;
        // 方块和贸易船不能同时打开：方块开着时先关方块，否则贸易船图标点不开。
        bool cubeWasOpen; string cubeDiag;
        if (!Processor.EnsureCubeClosed(sess, client, out cubeWasOpen, out cubeDiag))
        {
            diag = cubeDiag;
            return false;
        }
        if (_cancel) return false;
        if (cubeWasOpen) Engine.Log("贸易船：检测到方块窗口已打开，已先关闭方块。");
        img = Capture(client);
        double lastIconScore = 0;
        for (int attempt = 0; attempt < 3 && !_cancel; attempt++)
        {
            title = FindTitle(img, client);
            if (title.Score >= TitleThreshold) return true;
            MatchHit icon = FindShipIcon(img, client);
            if (icon.Score < ShipIconThreshold)
            {
                if (!Engine.EnsureMenuOpen(sess, client, ref img))
                {
                    diag = "未找到英雄菜单（shipIcon=" + Score(icon.Score) + "）";
                    return false;
                }
                if (_cancel) return false;
                Delay(300);
                if (_cancel) return false;
                img = Capture(client);
                icon = FindShipIcon(img, client);
            }
            if (icon.Score < ShipIconThreshold)
            {
                diag = "未找到贸易船图标（score=" + Score(icon.Score) + "）";
                return false;
            }
            lastIconScore = icon.Score;
            sess.Click(client.X + icon.X + icon.W / 2, client.Y + icon.Y + icon.H / 2, false);
            Delay(900);
            if (_cancel) return false;
            img = Capture(client);
            title = FindTitle(img, client);
            if (title.Score >= TitleThreshold) return true;
            // 窗口打开动画/切页偶尔超过1秒：先多等一会儿再决定是否重试点击，避免把刚打开的窗口又点关。
            Delay(800);
            if (_cancel) return false;
            img = Capture(client);
            title = FindTitle(img, client);
            if (title.Score >= TitleThreshold) return true;
            Delay(800);
            if (_cancel) return false;
            img = Capture(client);
            title = FindTitle(img, client);
            if (title.Score >= TitleThreshold) return true;
        }
        if (_cancel) return false;
        diag = "多次点击贸易船图标后仍未看到窗口（title=" + Score(title.Score) + " icon=" + Score(lastIconScore) + "）";
        return false;
    }

    private static bool CloseTradeShipIfOpen(InputSession sess, Rectangle client, out string diag)
    {
        diag = "";
        if (_cancel) return false;
        ColorImage img = Capture(client);
        MatchHit title = FindTitle(img, client);
        if (title.Score < TitleThreshold) return true;
        int ox, oy; OriginFromTitle(title, out ox, out oy);
        double f = UiGeometry.Factor;
        int x = client.X + ox + (int)Math.Round(CloseBtnX * f);
        int y = client.Y + oy + (int)Math.Round(CloseBtnY * f);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (_cancel) return false;
            sess.Click(x, y, false);
            Delay(600);
            if (_cancel) return false;
            img = Capture(client);
            title = FindTitle(img, client);
            if (title.Score < TitleThreshold) return true;
        }
        diag = "贸易船窗口未能关闭（title=" + Score(title.Score) + "）";
        return false;
    }

    private static MatchHit FindTitle(ColorImage img, Rectangle client)
    {
        if (_tTitle == null || img == null) return None();
        Rectangle r = new Rectangle((int)(client.Width * 0.27), (int)(client.Height * 0.16),
            (int)(client.Width * 0.50), (int)(client.Height * 0.28));
        return Matcher.Find(img, _tTitle, r, new double[] { 1.0 }, 1, 1);
    }

    private static MatchHit FindShipIcon(ColorImage img, Rectangle client)
    {
        if (_tShipIcon == null || img == null) return None();
        Rectangle r = new Rectangle((int)(client.Width * 0.29), (int)(client.Height * 0.22),
            (int)(client.Width * 0.18), (int)(client.Height * 0.14));
        return Matcher.Find(img, _tShipIcon, r, new double[] { 1.0 }, 1, 1);
    }

    private static void OriginFromTitle(MatchHit title, out int ox, out int oy)
    {
        double f = UiGeometry.Factor;
        ox = title.X - (int)Math.Round(TitleOffsetX * f);
        oy = title.Y - (int)Math.Round(TitleOffsetY * f);
    }

    private static ColorImage Capture(Rectangle client)
    {
        using (Bitmap bmp = Native.Capture(client)) return ColorImage.FromBitmap(bmp);
    }

    private static MatchHit None()
    {
        MatchHit h = new MatchHit(); h.Score = -2; return h;
    }

    private static string Score(double v) { return v.ToString("0.00", CultureInfo.InvariantCulture); }

    private static bool LoadTemplates()
    {
        if (_tplLoaded) return _tTitle != null && _tShipIcon != null && _tCheckIcon != null && _tCloseIcon != null;
        try
        {
            string dir = Path.Combine(System.Windows.Forms.Application.StartupPath, "templates");
            _tTitle = Tpl.Load(Path.Combine(dir, "trade_title.png"));
            _tShipIcon = Tpl.Load(Path.Combine(dir, "trade_ship_icon.png"));
            _tCheckIcon = Tpl.Load(Path.Combine(dir, "trade_checkicon.png"));
            _tCloseIcon = Tpl.Load(Path.Combine(dir, "trade_closeicon.png"));
            _tplLoaded = true;
            return _tTitle != null && _tShipIcon != null && _tCheckIcon != null && _tCloseIcon != null;
        }
        catch (Exception ex)
        {
            TemplateDiag = ex.Message;
            Engine.Log("贸易船：模板加载失败 " + ex.Message);
            return false;
        }
    }

    private static string TemplateDiag = "";
}
