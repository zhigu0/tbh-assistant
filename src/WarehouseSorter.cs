using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

// 功能二：按规则把背包物品右键存入对应仓库页（只从背包往仓库放，不取走/不重分类仓库已有物品）
public static class WarehouseSorter
{
    public static string LastDiag = "";
    private static string _tplDir;

    private static Tpl L(string n) { return Tpl.Load(Path.Combine(_tplDir, n)); }

    private static MatchHit FindWh(ColorImage img, Rectangle client)
    {
        double cached = AppSettings.I.UiScale;
        Rectangle reg = new Rectangle(0, (int)(client.Height * 0.2), (int)(client.Width * 0.75), (int)(client.Height * 0.8));
        double[] sc = cached > 0.1 ? new double[] { cached } : new double[] { 0.4, 0.45, 0.5, 0.55, 0.6, 0.9, 1.0, 1.05, 1.1 };
        MatchHit m = Matcher.Find(img, Engine.TplWhBtn, reg, sc, 3, 2);
        if (m.Score < 0.7 && cached > 0.1)
            m = Matcher.Find(img, Engine.TplWhBtn, reg, new double[] { 0.4, 0.45, 0.5, 0.55, 0.6, 0.9, 1.0, 1.05, 1.1 }, 3, 2);
        return m;
    }

    private static MatchHit FindBagTab(ColorImage img)
    {
        Rectangle reg = new Rectangle(0, (int)(img.H * 0.25), (int)(img.W * 0.8), (int)(img.H * 0.75));
        MatchHit m = Matcher.Find(img, L("bag_tab.png"), reg, new double[] { 1.0 }, 3, 2);
        if (m.Score < 0.7) m = Matcher.Find(img, L("bag_tab.png"), reg, new double[] { 0.5, 2.0 }, 3, 2);
        return m;
    }

    private static HashSet<string> _lostGearSprites;
    private static readonly object _lostGearLock = new object();

    // 失落的装备/饰品：当前图鉴共 100 个独占图标。这里从已加载的物品表按名字识别，
    // 游戏更新后只要物品表同步了新条目就跟着生效；不依赖丢失物品的等级/品质。
    private static bool IsLostGear(BagTile t)
    {
        if (t == null || string.IsNullOrEmpty(t.Sprite)) return false;
        if (_lostGearSprites == null)
        {
            lock (_lostGearLock)
            {
                if (_lostGearSprites == null)
                {
                    HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (KeyValuePair<string, ItemInfo> kv in AppData.Items)
                    {
                        ItemInfo it = kv.Value;
                        if (it == null) continue;
                        if (it.Category != "equipment" && it.Category != "accessory") continue;
                        bool lost = (it.Name != null && it.Name.IndexOf("失落", StringComparison.Ordinal) >= 0)
                            || (it.NameEn != null && it.NameEn.IndexOf("Lost", StringComparison.OrdinalIgnoreCase) >= 0);
                        if (lost && !string.IsNullOrEmpty(it.Sprite)) set.Add(it.Sprite);
                    }
                    _lostGearSprites = set;
                }
            }
        }
        return _lostGearSprites.Contains(t.Sprite);
    }

    // 背包/仓库类别 → 存放类型
    public static string TypeForCategory(string category)
    {
        if (category == "equipment") return "Gear";
        if (category == "accessory") return "Accessory";
        if (category == "material" || category == "contaminated") return "Material";
        if (category == "relic") return "Relic";
        if (category == "reliquary") return "Reliquary";
        return null;
    }

    private static bool RuleAccepts(StashRule r, string type, string grade)
    {
        List<string> gs = r.GradesFor(type);
        if (gs == null) return false;
        return gs.Count == 0 || gs.Contains(grade);
    }

    // 返回所有匹配的仓库页（按页号顺序）；DLC 绿色材料页不在其中（Run 中优先处理）。
    private static List<int> DestinationPages(BagTile t)
    {
        List<int> res = new List<int>();
        string want = TypeForCategory(t.Category);
        if (want == null) return res;
        for (int i = 0; i < AppSettings.I.PageCount; i++)
            if (RuleAccepts(AppSettings.I.Pages[i], want, t.Grade)) res.Add(i + 1);
        return res;
    }

    private const int WarehousePageCapacity = 49; // 7×7；第3页实测满页 slots=49

    // 满页顺延的起点：物品按原勾选规则命中的第一页。顺延过程中不再看后续页的类型/品质勾选。
    private static int FirstRulePage(BagTile t)
    {
        List<int> pages = DestinationPages(t);
        return pages.Count > 0 ? pages[0] : 0;
    }

    // 装备/饰品不能通过合并堆叠存入一个满页，可先用满页扫描提前跳过；
    // 材料/圣物/圣物匣满页时仍可能合并到已有堆叠，所以先实际尝试，由存入失败再触发顺延。
    private static bool CanPreSkipFullBySlots(BagTile t)
    {
        return t != null && (t.Category == "equipment" || t.Category == "accessory");
    }

    private static int CountSameBagItems(List<BagTile> tiles, BagTile pick)
    {
        int n = 0;
        if (tiles == null || pick == null) return 0;
        foreach (BagTile t in tiles)
            if (t.Sprite == pick.Sprite && t.Category == pick.Category && t.Grade == pick.Grade) n++;
        return n;
    }

    // 仓库页满页扫描：0.5 倍仓库存放锚点下共 7×7=49 格；只有49格都识别到物品才提前判定满页。
    // 若页面中有无法识别的物品导致数量不足49，会继续实际尝试，由存入失败判定兜底。
    private static bool WarehousePageHasNoFreeSlot(Rectangle client, MatchHit wh, out int slotsCount)
    {
        slotsCount = -1;
        try
        {
            Native.MoveTo(client.X + 20, client.Y + 20);
            Thread.Sleep(150);
            ColorImage wimg;
            using (Bitmap bmp = Native.Capture(client)) wimg = ColorImage.FromBitmap(bmp);
            List<WarehouseSlotInfo> slots = BagScanner.ScanWarehouse(wimg, wh);
            if (slots == null) return false;
            slotsCount = slots.Count;
            return slotsCount >= WarehousePageCapacity;
        }
        catch { return false; }
    }

    // 供合成产物检查：该类别/品质是否落在任一仓库存放页的规则内
    public static bool MatchesStorage(string category, string grade)
    {
        if (string.IsNullOrEmpty(category) || string.IsNullOrEmpty(grade)) return false;
        string want = TypeForCategory(category);
        if (want == null) return false;
        for (int i = 0; i < AppSettings.I.PageCount; i++)
            if (RuleAccepts(AppSettings.I.Pages[i], want, grade)) return true;
        return false;
    }

    private static int _running;
    public static int Run()
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) { LastDiag = "busy"; return 0; }
        try { return RunInner(); } finally { Interlocked.Exchange(ref _running, 0); }
    }
    private static string _onlyCategory;
    private static string _onlyGrade;
    private static string _onlySprite;
    private static int _forcePage;
    private static bool _lockFiltered;
    private static bool _sortOnly;

    // 只存放指定类别/品质/图标的物品（用于合成产物）；其他背包物品不动
    public static int RunFiltered(string category, string grade, string sprite)
    {
        _onlyCategory = category; _onlyGrade = grade; _onlySprite = sprite;
        try { return Run(); }
        finally { _onlyCategory = null; _onlyGrade = null; _onlySprite = null; }
    }

    // 功能五产物：只把这个匹配产物存到方案指定的仓库页，并可在存放前 Alt+左键上锁
    public static int RunFilteredTo(string category, string grade, string sprite, int page, bool lockFirst)
    {
        if (page < 1 || page > AppSettings.I.PageCount)
        {
            LastDiag = "target page " + page + " requires warehouse DLC (current " + AppSettings.I.PageCount + " pages)";
            Engine.Log("存放产物：第" + page + "页需要仓库DLC（当前仅" + AppSettings.I.PageCount + "页，DLC" + (AppSettings.I.WarehouseDlcBought ? "已勾选" : "未勾选") + "），已中止，未移动物品。");
            return 0;
        }
        _onlyCategory = category; _onlyGrade = grade; _onlySprite = sprite;
        _forcePage = page; _lockFiltered = lockFirst;
        try { return Run(); }
        finally { _onlyCategory = null; _onlyGrade = null; _onlySprite = null; _forcePage = 0; _lockFiltered = false; }
    }

    // 只打开仓库/背包并点击背包排序、滚到顶部，不移动任何物品。
    // 自动合成用它把新产物排到第一格后，按背包前后差异确认真正的产物身份。
    public static int SortBagOnly()
    {
        _sortOnly = true;
        try { return Run(); } finally { _sortOnly = false; }
    }

    private static int RunInner()
    {
        _tplDir = Path.Combine(System.Windows.Forms.Application.StartupPath, "templates");
        BagScanner.Init(System.Windows.Forms.Application.StartupPath, _tplDir);
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) { LastDiag = "no game"; return 0; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { LastDiag = "focus failed"; sess.Dispose(); return 0; }
        int moved = 0;
        try
        {
            Engine.Log("仓库存放：检查面板…");
            ColorImage img;
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            MatchHit wh = Engine.EnsureWarehouseViaMenu(sess, client, ref img);
            // 鼠标停在主界面按钮上时，游戏会弹出“仓库”等提示，遮住背包页签，必须先移开再重新截图。
            Native.MoveTo(client.X + 20, client.Y + 20);
            Thread.Sleep(250);
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            MatchHit bt = FindBagTab(img);
            if (bt.Score < 0.7)
            {
                // 有时仓库面板开着但英雄/背包面板被关闭（背包页签不可见）：先按 Tab 打开英雄面板，再确认仓库。
                Engine.Log("仓库存放：背包页签不可见，尝试打开英雄/背包面板后重试。");
                Engine.EnsureMenuOpen(sess, client, ref img);
                wh = Engine.EnsureWarehouseViaMenu(sess, client, ref img);
                Native.MoveTo(client.X + 20, client.Y + 20);
                Thread.Sleep(250);
                using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
                bt = FindBagTab(img);
            }
            if (wh.Score < 0.7 || bt.Score < 0.7)
            {
                LastDiag = "panels not open: wh=" + wh.Score.ToString("0.00") + " bagTab=" + bt.Score.ToString("0.00");
                Engine.Log("仓库存放：无法打开仓库/背包面板（仓库按钮 " + wh.Score.ToString("0.00") + "，背包页签 " + bt.Score.ToString("0.00") + "）。");
                return 0;
            }
            AppSettings.I.UiScale = UiGeometry.ToBaseScale(wh.Scale);
            AppSettings.Save(System.Windows.Forms.Application.StartupPath);
            double ws = wh.Scale;

            // 确保魔方关闭（魔方打开时右键优先入魔方）
            MatchHit ct = Matcher.Find(img, L("cube_title2.png"), new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55)), new double[] { 1.0 }, 3, 2);
            int closeTries = 0;
            while (ct.Score >= 0.7 && closeTries < 4)
            {
                int x = client.X + ct.X + (int)Math.Round(198 * ct.Scale);
                int y = client.Y + ct.Y + (int)Math.Round(34 * ct.Scale);
                sess.Click(x, y, false);
                Thread.Sleep(500);
                using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
                ct = Matcher.Find(img, L("cube_title2.png"), new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55)), new double[] { 1.0 }, 3, 2);
                closeTries++;
            }
            if (ct.Score >= 0.7)
            {
                Engine.Log("仓库存放：魔方面板未能关闭（已尝试 " + closeTries + " 次），已中止。");
                LastDiag = "cube still open";
                return 0;
            }

            // DLC 材料页：使用「仓库<背包」一次性移入全部材料（右键入材料页不可靠）
            if (!_sortOnly && AppSettings.I.DlcBought)
            {
                bool dlcMoved = Engine.MoveDlcMaterials(sess, client, wh);
                if (!dlcMoved)
                    Engine.Log("仓库存放：DLC 材料页未能确认全部移入；剩余可见材料将按普通材料页规则尝试存放。");
            }
            // 先点「背包」右侧排序按钮：按品质从高到低排序（位置取 背包页签锚点 + 偏移）
            sess.Click(client.X + bt.X + (int)Math.Round(78 * bt.Scale), client.Y + bt.Y + (int)Math.Round(13 * bt.Scale), false);
            Thread.Sleep(350);
            // 先把背包滚到顶部
            int bagCx = bt.X + (int)Math.Round(60 * ws);
            int bagCy = bt.Y - (int)Math.Round(80 * ws);
            Native.MoveTo(client.X + bagCx, client.Y + bagCy);
            Thread.Sleep(120);
            for (int i = 0; i < 12; i++) { Native.Wheel(120); Thread.Sleep(80); }
            Thread.Sleep(250);
            if (_sortOnly) return moved;
            string lastSig = ""; int noMoveScrolls = 0; int totalMovedAtThisScroll = 0;
            int curPage = -1;
            Dictionary<int, int> fails = new Dictionary<int, int>();
            bool needScan = true;
            int guard = 0;
            while (guard++ < 120)
            {
                if (Engine.ShouldStop()) { Engine.Log("仓库存放：收到停止键（F9），已停止。"); LastDiag += " stopped"; break; }
                // 每轮重新点排序：让次高行上移，然后检查第一格
                sess.Click(client.X + bt.X + (int)Math.Round(78 * bt.Scale), client.Y + bt.Y + (int)Math.Round(13 * bt.Scale), false);
                Thread.Sleep(300);
                if (needScan)
                {
                    using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
                    double s; int tx, ty; string diag;
                    List<BagTile> tiles = BagScanner.Scan(img, out diag, out s, out tx, out ty);
                    if (tiles == null) { LastDiag = "bag scan: " + diag; Engine.Log("仓库存放：读取背包失败（" + diag + "）。"); break; }
                    // 只看背包区域（排除上方英雄装备栏）：低于 背包页签 -135px 的才算背包格子
                    int topLimit = bt.Y - (int)Math.Round(135 * bt.Scale);
                    List<BagTile> vis = new List<BagTile>();
                    foreach (BagTile t in tiles)
                    {
                        if (t.IconY < topLimit) continue;
                        vis.Add(t);
                    }
                    // 排序后的第一格（按行、列最靠前）
                    BagTile first = null;
                    foreach (BagTile t in vis)
                        if (first == null || t.Row < first.Row || (t.Row == first.Row && t.Col < first.Col)) first = t;
                    if (first == null)
                    {
                        LastDiag = "stop(empty) moved=" + moved;
                        Engine.Log("仓库存放：背包区域没有读到物品，停止本次存放。");
                        break;
                    }
                    BagTile pick = null; int dest = 0; int primaryDest = 0;
                    foreach (BagTile t in vis)
                    {
                        if (!string.IsNullOrEmpty(_onlySprite) && (t.Sprite != _onlySprite || t.Grade != _onlyGrade || t.Category != _onlyCategory)) continue;
                        if (_forcePage > 0 && !string.IsNullOrEmpty(_onlySprite))
                        {
                            int fd = _forcePage;
                            if (fd <= 0 || (fails.ContainsKey(fd) && fails[fd] >= 2)) continue;
                            pick = t; dest = fd; primaryDest = fd; break;
                        }
                        // 先从原勾选规则命中的第一页开始；该页满/存不进去后，
                        // 按仓库页号物理顺序向后顺延（忽略后续页勾选），到末尾绕回前面。
                        int start = FirstRulePage(t);
                        if (start <= 0) continue;
                        primaryDest = start;
                        for (int step = 0; step < AppSettings.I.PageCount; step++)
                        {
                            int d = ((start - 1 + step) % AppSettings.I.PageCount) + 1;
                            if (fails.ContainsKey(d) && fails[d] >= 2) continue;
                            pick = t; dest = d; break;
                        }
                        if (pick != null) break;
                    }
                    if (pick == null)
                    {
                        bool anyRuleMatch = false;
                        foreach (BagTile t in vis)
                        {
                            if (!string.IsNullOrEmpty(_onlySprite) && (t.Sprite != _onlySprite || t.Grade != _onlyGrade || t.Category != _onlyCategory)) continue;
                            if (_forcePage > 0 && !string.IsNullOrEmpty(_onlySprite)) { anyRuleMatch = true; break; }
                            if (FirstRulePage(t) > 0) { anyRuleMatch = true; break; }
                        }
                        if (anyRuleMatch && _forcePage <= 0)
                        {
                            LastDiag = "stop(all pages full/unavailable) moved=" + moved;
                            Engine.Log("仓库存放：所有仓库页都已满或无法存入（已按页序顺延并绕回，仍无空位），停止本次存放。");
                        }
                        else
                        {
                            LastDiag = "stop(no eligible visible) moved=" + moved;
                            Engine.Log("仓库存放：当前可见范围已没有可存物品，停止本次存放。第一格识别为 " + first.Sprite + " / " + first.Category + " / " + first.Grade + "（若与实际不符，请检查图鉴图标）。");
                        }
                        break;
                    }
                    totalMovedAtThisScroll++;
                    if (curPage != dest)
                    {
                        string pdiag;
                        if (!Engine.SelectWarehousePage(sess, client, wh, dest, out pdiag))
                        {
                            Engine.Log("仓库存放：无法选择第 " + dest + " 页（" + pdiag + "），停止本次存放。");
                            LastDiag += " page select failed;";
                            break;
                        }
                        curPage = dest;
                        // 进入新页时扫描它是否已满（装备/饰品不能靠合并堆叠存入满页）。
                        // 材料/圣物/圣物匣不提前跳过，先实际尝试，允许合并到已有堆叠。
                        if (_forcePage <= 0 && CanPreSkipFullBySlots(pick))
                        {
                            int slotsCount;
                            if (WarehousePageHasNoFreeSlot(client, wh, out slotsCount))
                            {
                                fails[dest] = 2;
                                Engine.Log("仓库存放：第" + dest + "页已满（" + slotsCount + "/" + WarehousePageCapacity
                                    + "），按页号顺序自动顺延到下一个有空位的页（忽略后续页类型/品质勾选）。");
                                LastDiag += " page" + dest + " full;";
                                needScan = true;
                                continue;
                            }
                        }
                    }
                    int beforeCount = CountSameBagItems(vis, pick);
                    // 右键物品（图标中心）
                    int cx = client.X + pick.IconX + (int)Math.Round(16 * s);
                    int cy = client.Y + pick.IconY + (int)Math.Round(16 * s);
                    string key = pick.Sprite + "|" + pick.Grade + "|" + pick.IconX + "," + pick.IconY;
                    bool lostProtect = AppSettings.I.RiftLostProtection && IsLostGear(pick);
                    if (_lockFiltered)
                    {
                        sess.ClickWithAlt(cx, cy);
                        Thread.Sleep(350);
                        if (lostProtect)
                            Engine.Log("仓库存放：失落的装备/饰品保护，已先上锁 " + pick.Sprite + " (" + pick.Category + "/" + pick.Grade + ")。");
                    }
                    else if (lostProtect)
                    {
                        if (!pick.Locked)
                        {
                            sess.ClickWithAlt(cx, cy);
                            Thread.Sleep(350);
                            Engine.Log("仓库存放：失落的装备/饰品保护，已先上锁 " + pick.Sprite + " (" + pick.Category + "/" + pick.Grade + ")。");
                        }
                        else
                        {
                            Engine.Log("仓库存放：失落的装备/饰品 " + pick.Sprite + " 已锁定，保持锁定后存入。");
                        }
                    }
                    sess.Click(cx, cy, true);
                    Thread.Sleep(600);
                    // 右键失败后的选中/提示会让物品短暂从背包识别中消失，旧逻辑因此误判成功。
                    // 先点一次排序清掉选中并稳定列表，再按“同一物品的背包数量是否减少”判断。
                    sess.Click(client.X + bt.X + (int)Math.Round(78 * bt.Scale), client.Y + bt.Y + (int)Math.Round(13 * bt.Scale), false);
                    Thread.Sleep(350);
                    Native.MoveTo(client.X + 20, client.Y + 20);
                    Thread.Sleep(150);
                    using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
                    double s2; int tx2, ty2; string diag2;
                    List<BagTile> tiles2 = BagScanner.Scan(img, out diag2, out s2, out tx2, out ty2);
                    bool stored = false;
                    if (tiles2 != null)
                    {
                        List<BagTile> vis2 = new List<BagTile>();
                        foreach (BagTile t2 in tiles2)
                            if (t2.IconY >= topLimit) vis2.Add(t2);
                        int afterCount = CountSameBagItems(vis2, pick);
                        stored = afterCount < beforeCount;
                    }
                    if (!stored)
                    {
                        if (!fails.ContainsKey(dest)) fails[dest] = 0;
                        fails[dest]++;
                        Engine.Log("仓库存放：第 " + dest + " 页可能已满或无法存入（" + pick.Sprite + " 未被移动）。");
                        if (fails[dest] >= 2) { LastDiag += " page" + dest + " maybe full;"; }
                    }
                    else
                    {
                        moved++;
                        fails.Remove(dest);
                        string extra = "";
                        if (_forcePage <= 0 && primaryDest > 0 && dest != primaryDest)
                            extra = "（第" + primaryDest + "页不可用，自动顺延）";
                        Engine.Log("仓库存放：已将 " + pick.Sprite + " (" + pick.Category + "/" + pick.Grade + ") 存入第" + dest + "页" + extra + "。");
                    }
                    needScan = true;
                }
            }
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            LastDiag += " moved=" + moved;
            return moved;
        }
        catch (Exception ex) { LastDiag = "err: " + ex.Message; Engine.Log("仓库存放异常: " + ex.Message); return moved; }
        finally { sess.Dispose(); }
    }
}




