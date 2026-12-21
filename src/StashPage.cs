using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using System.Threading;

// 仓库存放规则：每页可多选存放类型，每种类型有独立品质勾选。
// 仓库页数由“已购买仓库DLC”决定：未勾选 4 页，勾选后 7 页。
public sealed class StashPage : UserControl
{
    private static readonly string[] Types = { "Gear", "Accessory", "Material", "Relic", "Reliquary" };
    private static readonly string[] TypeLabels = { "装备", "饰品", "材料", "圣物", "圣物匣" };

    private CheckBox _chkWarehouseDlc;
    private Label _pageInfo;
    private Panel _editor;
    private readonly List<GameTabButton> _pageTabs = new List<GameTabButton>();
    private Label _hint;
    private Panel _qualityHost;
    private Dictionary<string, CheckBox> _typeChecks = new Dictionary<string, CheckBox>();
    private Dictionary<string, Panel> _columns = new Dictionary<string, Panel>();
    private Dictionary<string, CheckedListBox> _gradeLists = new Dictionary<string, CheckedListBox>();
    private int _activePage;
    private bool _loading;

    private System.Windows.Forms.Timer _storeTimer;
    private GoldBtn _btnStoreRun, _btnStoreLoop;
    private Label _lblStoreState;
    private NumericUpDown _storeInterval;
    private volatile bool _storeBusy, _storeLooping;

    public StashPage()
    {
        BackColor = Theme.Bg;
        Font = Theme.F(9.5f, FontStyle.Regular);
        ForeColor = Theme.Text;
        _loading = true;

        Label title = UiUtil.Label("仓库存放设置", 13f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(16, 12);
        Controls.Add(title);

        Label tip = UiUtil.Label("每页可多选类型/品质，材料页（DLC）优先；目标页满时按页号顺延到下一有空位页（可绕回），忽略后续页勾选。只从背包往仓库放。", 8.5f, Theme.Sub, FontStyle.Regular);
        tip.Location = new Point(16, 46);
        tip.MaximumSize = new Size(950, 40);
        Controls.Add(tip);

        _chkWarehouseDlc = new CheckBox();
        _chkWarehouseDlc.Text = "已购买仓库DLC（勾选后启用第5~7页；未购买请勿勾选）";
        _chkWarehouseDlc.AutoSize = true;
        _chkWarehouseDlc.Location = new Point(16, 70);
        _chkWarehouseDlc.BackColor = Theme.Bg;
        _chkWarehouseDlc.ForeColor = Theme.Text;
        _chkWarehouseDlc.Font = Theme.F(9f, FontStyle.Regular);
        _chkWarehouseDlc.Checked = AppSettings.I.WarehouseDlcBought;
        _chkWarehouseDlc.CheckedChanged += delegate { OnWarehouseDlcChanged(); };
        Controls.Add(_chkWarehouseDlc);

        _editor = new Panel();
        _editor.Location = new Point(16, 104);
        _editor.Size = new Size(920, 420);
        _editor.BackColor = Theme.PanelBg;
        Controls.Add(_editor);

        _pageInfo = UiUtil.Label("", 8.5f, Theme.Sub, FontStyle.Regular);
        _pageInfo.Location = new Point(12, 12);
        _editor.Controls.Add(_pageInfo);

        Label lt = UiUtil.Label("存放类型（可多选；勾选几个类型就显示几列品质）", 8.5f, Theme.Sub, FontStyle.Regular);
        lt.Location = new Point(12, 44);
        _editor.Controls.Add(lt);

        for (int i = 0; i < Types.Length; i++)
        {
            CheckBox cb = new CheckBox();
            cb.Text = TypeLabels[i];
            cb.AutoSize = true;
            cb.Location = new Point(12 + i * 140, 70);
            cb.BackColor = Theme.PanelBg;
            cb.ForeColor = Theme.Text;
            cb.Font = Theme.F(9.5f, FontStyle.Regular);
            cb.CheckedChanged += delegate { if (_loading) return; BuildQualityColumns(); SaveActivePage(); UpdateHint(); };
            _editor.Controls.Add(cb);
            _typeChecks[Types[i]] = cb;
        }

        _qualityHost = new Panel();
        _qualityHost.Location = new Point(12, 104);
        _qualityHost.Size = new Size(896, 236);
        _qualityHost.BackColor = Theme.PanelBg;
        _editor.Controls.Add(_qualityHost);

        _hint = UiUtil.Label("", 8.5f, Theme.Sub, FontStyle.Regular);
        _hint.Location = new Point(12, 344);
        _hint.MaximumSize = new Size(892, 32);
        _editor.Controls.Add(_hint);

        Panel warn = new Panel();
        warn.Location = new Point(16, 526);
        warn.Size = new Size(960, 48);
        warn.BackColor = Color.FromArgb(76, 32, 24);
        Controls.Add(warn);
        Label manualTop = UiUtil.Label("⚠ 重要：运行仓库存放前，请手动点击游戏窗口，用键盘方向键↑把背包滚到顶部。\n助手无法自动把背包归顶；背包停在下方时会漏存。", 9.2f, Theme.Gold, FontStyle.Bold);
        manualTop.Location = new Point(10, 5);
        manualTop.MaximumSize = new Size(940, 38);
        warn.Controls.Add(manualTop);

        // 仓库存放：立即执行 / 循环
        _btnStoreRun = new GoldBtn();
        _btnStoreRun.Text = "立即执行一次（仓库存放）";
        _btnStoreRun.Location = new Point(16, 580);
        _btnStoreRun.Size = new Size(230, 38);
        _btnStoreRun.Click += delegate { Engine.ResetStop(); Engine.ClearHardStop(); StoreOnce(); };
        Controls.Add(_btnStoreRun);

        _btnStoreLoop = new GoldBtn();
        _btnStoreLoop.Text = "▶ 开始 / 停止存放循环";
        _btnStoreLoop.Location = new Point(256, 580);
        _btnStoreLoop.Size = new Size(230, 38);
        _btnStoreLoop.Click += delegate { ToggleStoreLoop(); };
        Controls.Add(_btnStoreLoop);

        _lblStoreState = UiUtil.Label("存放：未运行", 9f, Theme.Sub, FontStyle.Regular);
        _lblStoreState.Location = new Point(496, 590);
        Controls.Add(_lblStoreState);

        _storeTimer = new System.Windows.Forms.Timer();
        _storeTimer.Interval = Math.Max(1, AppSettings.I.StoreIntervalMinutes) * 60000;

        Label stInt = UiUtil.Label("存放循环间隔（分钟）：", 9f, Theme.Sub, FontStyle.Regular);
        stInt.Location = new Point(16, 634);
        Controls.Add(stInt);
        _storeInterval = new NumericUpDown();
        _storeInterval.Minimum = 1; _storeInterval.Maximum = 720;
        _storeInterval.Value = Math.Max(1, Math.Min(720, AppSettings.I.StoreIntervalMinutes));
        _storeInterval.Location = new Point(176, 631);
        _storeInterval.Size = new Size(70, 26);
        _storeInterval.BackColor = Theme.Card;
        _storeInterval.ForeColor = Theme.Text;
        _storeInterval.ValueChanged += delegate
        {
            AppSettings.I.StoreIntervalMinutes = (int)_storeInterval.Value;
            AppSettings.Save(Application.StartupPath);
            if (_storeTimer != null) _storeTimer.Interval = AppSettings.I.StoreIntervalMinutes * 60000;
        };
        Controls.Add(_storeInterval);
        Label tipKey = UiUtil.Label("随时按 F9 可停止当前存放/处理操作。", 8.5f, Theme.Sub, FontStyle.Regular);
        tipKey.Location = new Point(260, 634);
        Controls.Add(tipKey);
        _storeTimer.Tick += delegate
        {
            if (_storeLooping && !_storeBusy) StoreOnce();
        };
        _storeTimer.Start();

        _activePage = 0;
        BuildPageTabs();
        LoadActivePage();
        _loading = false;
    }

    // 游戏风格的仓库页签：1~4 或 1~7，按 DLC 勾选情况重建。
    private void BuildPageTabs()
    {
        bool was = _loading;
        _loading = true;
        try
        {
            foreach (GameTabButton old in _pageTabs)
            {
                _editor.Controls.Remove(old);
                old.Dispose();
            }
            _pageTabs.Clear();
            _activePage = Math.Max(0, Math.Min(_activePage, AppSettings.I.PageCount - 1));
            for (int i = 0; i < AppSettings.I.PageCount; i++)
            {
                GameTabButton tab = new GameTabButton();
                tab.Text = (i + 1).ToString();
                tab.Tag = i;
                tab.AccessibleName = "仓库第" + (i + 1) + "页";
                tab.Location = new Point(12 + i * 50, 8);
                tab.Size = new Size(46, 30);
                tab.Active = (i == _activePage);
                GameTabButton captured = tab;
                tab.Click += delegate { OnPageTabClick(captured); };
                _pageTabs.Add(tab);
                _editor.Controls.Add(tab);
            }
            if (_pageInfo != null)
            {
                _pageInfo.Text = "当前共 " + AppSettings.I.PageCount + " 页";
                _pageInfo.Location = new Point(12 + _pageTabs.Count * 50 + 8, 12);
            }
        }
        finally { _loading = was; }
    }

    private void OnPageTabClick(GameTabButton tab)
    {
        if (_loading || tab == null) return;
        int index = tab.Tag is int ? (int)tab.Tag : -1;
        if (index < 0 || index == _activePage || index >= AppSettings.I.PageCount) return;
        SaveActivePage();
        _activePage = index;
        LoadActivePage();
    }

    private void OnWarehouseDlcChanged()
    {
        if (_loading) return;
        SaveActivePage();
        AppSettings.I.WarehouseDlcBought = _chkWarehouseDlc.Checked;
        AppSettings.Save(Application.StartupPath);
        BuildPageTabs();
        LoadActivePage();
    }

    private CheckedListBox MakeGradeList(string type)
    {
        Panel col = new Panel();
        col.BackColor = Theme.PanelBg;
        col.Size = new Size(132, 228);
        Label lt = UiUtil.Label(TypeLabel(type) + " 品质", 9f, Theme.Gold, FontStyle.Bold);
        lt.Location = new Point(4, 2);
        col.Controls.Add(lt);
        CheckedListBox clb = new CheckedListBox();
        clb.Location = new Point(4, 26);
        clb.Size = new Size(120, 194);
        clb.BackColor = Theme.Card;
        clb.ForeColor = Theme.Text;
        clb.BorderStyle = BorderStyle.FixedSingle;
        clb.CheckOnClick = true;
        clb.Font = Theme.F(9f, FontStyle.Regular);
        for (int g = 0; g < AppData.GradeOrder.Length; g++)
            clb.Items.Add(AppData.Grade(AppData.GradeOrder[g]).Zh, false);
        clb.ItemCheck += delegate
        {
            if (_loading) return;
            try { BeginInvoke(new Action(delegate { SaveActivePage(); UpdateHint(); })); } catch { }
        };
        col.Controls.Add(clb);
        _columns[type] = col;
        _gradeLists[type] = clb;
        _qualityHost.Controls.Add(col);
        return clb;
    }

    private void BuildQualityColumns()
    {
        if (_qualityHost == null) return;
        // 移除已取消勾选类型的列
        List<string> remove = new List<string>();
        foreach (string t in new List<string>(_columns.Keys))
        {
            CheckBox cb;
            if (_typeChecks.TryGetValue(t, out cb) && !cb.Checked) remove.Add(t);
        }
        foreach (string t in remove)
        {
            Panel col = _columns[t];
            _qualityHost.Controls.Remove(col);
            col.Dispose();
            _columns.Remove(t);
            _gradeLists.Remove(t);
        }
        int idx = 0;
        foreach (string t in Types)
        {
            CheckBox cb;
            if (!_typeChecks.TryGetValue(t, out cb) || !cb.Checked) continue;
            if (!_columns.ContainsKey(t)) MakeGradeList(t);
            _columns[t].Location = new Point(idx * 142, 0);
            idx++;
        }
    }

    private static string TypeLabel(string type)
    {
        for (int i = 0; i < Types.Length; i++) if (Types[i] == type) return TypeLabels[i];
        return type;
    }

    private void LoadActivePage()
    {
        bool was = _loading;
        _loading = true;
        try
        {
            if (_activePage < 0) _activePage = 0;
            if (_activePage >= AppSettings.I.PageCount) _activePage = AppSettings.I.PageCount - 1;
            StashRule r = AppSettings.I.Pages[_activePage];
            for (int i = 0; i < _pageTabs.Count; i++) _pageTabs[i].Active = (i == _activePage);
            foreach (KeyValuePair<string, Panel> kv in _columns)
            {
                _qualityHost.Controls.Remove(kv.Value);
                kv.Value.Dispose();
            }
            _columns.Clear();
            _gradeLists.Clear();
            _typeChecks["Gear"].Checked = r.HasType("Gear");
            _typeChecks["Accessory"].Checked = r.HasType("Accessory");
            _typeChecks["Material"].Checked = r.HasType("Material");
            _typeChecks["Relic"].Checked = r.HasType("Relic");
            _typeChecks["Reliquary"].Checked = r.HasType("Reliquary");
            BuildQualityColumns();
            for (int g = 0; g < AppData.GradeOrder.Length; g++)
            {
                string code = AppData.GradeOrder[g];
                foreach (KeyValuePair<string, CheckedListBox> kv in _gradeLists)
                {
                    List<string> gs = r.GradesFor(kv.Key);
                    kv.Value.SetItemChecked(g, gs != null && gs.Contains(code));
                }
            }
            UpdateHint();
        }
        finally { _loading = was; }
    }

    private void SaveActivePage()
    {
        if (_activePage < 0 || _activePage >= AppSettings.I.Pages.Length) return;
        try
        {
            StashRule r = AppSettings.I.Pages[_activePage];
            r.TypeGrades.Clear();
            foreach (string t in Types)
            {
                CheckBox cb;
                if (!_typeChecks.TryGetValue(t, out cb) || !cb.Checked) continue;
                List<string> gs = new List<string>();
                CheckedListBox clb;
                if (_gradeLists.TryGetValue(t, out clb))
                {
                    for (int g = 0; g < AppData.GradeOrder.Length; g++)
                        if (clb.GetItemChecked(g)) gs.Add(AppData.GradeOrder[g]);
                }
                r.TypeGrades[t] = gs;
            }
            AppSettings.Save(Application.StartupPath);
        }
        catch { }
    }

    private void UpdateHint()
    {
        if (_hint == null) return;
        List<string> sel = new List<string>();
        foreach (string t in Types)
        {
            CheckBox cb;
            if (_typeChecks.TryGetValue(t, out cb) && cb.Checked) sel.Add(TypeLabel(t));
        }
        if (sel.Count == 0) { _hint.Text = "此页不使用。"; return; }
        _hint.Text = "此页存放：" + string.Join("、", sel.ToArray()) + "。每种类型按各自品质列勾选（某列全不勾=该类型所有品质）。";
    }

    // 供隐藏测试命令验证界面事件；正常用户点击走同一控件/事件。
    public void DebugSetWarehouseDlc(bool v)
    {
        if (_chkWarehouseDlc.Checked != v) _chkWarehouseDlc.Checked = v;
    }

    public void DebugSetType(string type, bool on)
    {
        CheckBox cb;
        if (_typeChecks.TryGetValue(type, out cb)) cb.Checked = on;
    }

    public void DebugSelectPage(int index)
    {
        if (index < 0) index = 0;
        if (index >= _pageTabs.Count) index = _pageTabs.Count - 1;
        if (index >= 0 && index < _pageTabs.Count) _pageTabs[index].PerformClick();
    }

    public string DebugReport()
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("pages=").Append(AppSettings.I.PageCount);
        sb.Append(" tabs=").Append(_pageTabs.Count);
        sb.Append(" active=").Append(_activePage + 1);
        sb.Append(" dlc=").Append(_chkWarehouseDlc.Checked ? "1" : "0");
        sb.Append(" types=");
        bool first = true;
        foreach (string t in Types)
        {
            CheckBox cb;
            if (!_typeChecks.TryGetValue(t, out cb) || !cb.Checked) continue;
            if (!first) sb.Append("+");
            first = false;
            sb.Append(t);
            sb.Append("[");
            CheckedListBox clb;
            if (_gradeLists.TryGetValue(t, out clb))
            {
                bool gf = true;
                for (int g = 0; g < AppData.GradeOrder.Length; g++)
                {
                    if (!clb.GetItemChecked(g)) continue;
                    if (!gf) sb.Append(",");
                    gf = false;
                    sb.Append(AppData.GradeOrder[g]);
                }
            }
            sb.Append("]");
        }
        sb.Append(" columns=").Append(_columns.Count);
        return sb.ToString();
    }

    private void StoreOnce()
    {
        if (_storeBusy) return;
        Engine.ResetStop();
        _storeBusy = true;
        if (_lblStoreState != null) _lblStoreState.Text = "存放：执行中…";
        ThreadPool.QueueUserWorkItem(delegate
        {
            int moved = 0; string proc = "";
            try
            {
                moved = WarehouseSorter.Run();
                if (AppSettings.I.ProcessAfterStore && !Engine.ShouldStop())
                {
                    proc = Processor.RunConfiguredDestroy();
                    Engine.Log("仓库存放后处理：" + proc + "；" + Processor.LastDiag);
                }
            }
            catch (Exception ex) { Engine.Log("仓库存放异常: " + ex.Message); }
            finally { _storeBusy = false; }
            if (MainForm.Instance != null) MainForm.Instance.Log("仓库存放（手动）：移动 " + moved + " 件" + (proc == "" ? "" : "；处理：" + proc) + "；" + WarehouseSorter.LastDiag);
            try { BeginInvoke(new Action(delegate { if (_lblStoreState != null) _lblStoreState.Text = "存放：上次移动 " + moved + " 件（" + DateTime.Now.ToString("HH:mm:ss") + "）"; })); } catch { }
        });
    }

    // F9 全部停止时由主窗体在 UI 线程调用：只关闭存放循环的排程，当前正在执行的一次由停止标记收尾。
    public bool IsStoreLoopActive { get { return _storeLooping || _storeBusy; } }

    public bool StopLoopForAllStop()
    {
        bool wasLooping = _storeLooping;
        _storeLooping = false;
        try { if (_storeTimer != null) _storeTimer.Stop(); } catch { }
        if (wasLooping)
        {
            if (_btnStoreLoop != null) _btnStoreLoop.Text = "▶ 开始 / 停止存放循环";
            if (_lblStoreState != null) _lblStoreState.Text = "存放：已停止";
            Engine.Log("F9：仓库存放循环已停止。");
        }
        return wasLooping;
    }

    private void ToggleStoreLoop()
    {
        _storeLooping = !_storeLooping;
        if (_storeLooping)
        {
            Engine.ResetStop();
            Engine.ClearHardStop();
            _storeTimer.Interval = Math.Max(1, AppSettings.I.StoreIntervalMinutes) * 60000;
            _storeTimer.Start();
            StoreOnce();
            _btnStoreLoop.Text = "■ 停止存放循环";
            _lblStoreState.Text = "存放：循环中（每 " + AppSettings.I.StoreIntervalMinutes + " 分钟）";
            Engine.Log("仓库存放循环已启动（每 " + AppSettings.I.StoreIntervalMinutes + " 分钟）。");
        }
        else
        {
            _btnStoreLoop.Text = "▶ 开始 / 停止存放循环";
            _lblStoreState.Text = "存放：已停止";
            Engine.Log("仓库存放循环已停止。");
        }
    }
}
