using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

public sealed class InputDialog : Form
{
    private TextBox _tb;
    public string Value { get { return _tb.Text.Trim(); } }

    public InputDialog(string title, string prompt, string initial)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(380, 130);
        BackColor = Theme.PanelBg;
        ForeColor = Theme.Text;
        Font = Theme.F(9.5f, FontStyle.Regular);
        MaximizeBox = false; MinimizeBox = false;

        Label l = UiUtil.Label(prompt, 9.5f, Theme.Text, FontStyle.Regular);
        l.Location = new Point(16, 14);
        Controls.Add(l);

        _tb = new TextBox();
        _tb.Text = initial;
        _tb.Location = new Point(16, 44);
        _tb.Size = new Size(348, 26);
        _tb.BackColor = Theme.Card;
        _tb.ForeColor = Theme.Text;
        _tb.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(_tb);

        GoldBtn ok = new GoldBtn();
        ok.Text = "确定";
        ok.Location = new Point(196, 84);
        ok.Size = new Size(78, 32);
        ok.DialogResult = DialogResult.OK;
        Controls.Add(ok);

        GoldBtn cancel = new GoldBtn();
        cancel.Text = "取消";
        cancel.Location = new Point(286, 84);
        cancel.Size = new Size(78, 32);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }
}

public sealed class CalculatorPage : UserControl
{
    private PlanTileList _planList;
    private Label _planTitle;
    private FlowLayoutPanel _gradePanel;
    private FlowLayoutPanel _typePanel;
    private ComboBox _tierCombo, _matCombo, _prodCombo;
    private CheckBox _enabledBox;
    private Panel _distPanel;
    private Label _distInfo;
    private Label _pageWarn;
    private HashSet<string> _collapsed = new HashSet<string>();
    private List<GoldBtn> _gradeBtns = new List<GoldBtn>();
    private List<GoldBtn> _typeBtns = new List<GoldBtn>();
    private bool _loading;
    private int _current = -1;
    public Label StatusLabel;

    private static readonly string[] Types = { "Gear", "Accessory", "Material" };

    public event Action PlansChanged;

    public CalculatorPage()
    {
        BackColor = Theme.Bg;
        Font = Theme.F(9.5f, FontStyle.Regular);
        ForeColor = Theme.Text;

        // ---------- 左：方案列表 ----------
        Label lt = UiUtil.Label("合成方案（最多 10 个）", 10.5f, Theme.Gold, FontStyle.Bold);
        lt.Location = new Point(8, 4);
        Controls.Add(lt);

        _planList = new PlanTileList();
        _planList.Location = new Point(8, 36);
        _planList.Size = new Size(196, 560);
        _planList.BackColor = Theme.PanelBg;
        _planList.ForeColor = Theme.Text;
        _planList.Font = Theme.F(10f, FontStyle.Regular);
        _planList.SelectedIndexChanged += delegate { OnPlanSelected(); };
        Controls.Add(_planList);

        GoldBtn add = MakeSmallBtn("新建方案", 8, 604);
        add.Click += delegate { NewPlan(); };
        GoldBtn ren = MakeSmallBtn("重命名", 74, 604);
        ren.Click += delegate { RenamePlan(); };
        GoldBtn del = MakeSmallBtn("删除", 140, 604);
        del.Click += delegate { DeletePlan(); };

        StatusLabel = UiUtil.Label("", 8.5f, Theme.Sub, FontStyle.Regular);
        StatusLabel.Location = new Point(8, 646);
        StatusLabel.MaximumSize = new Size(196, 80);
        Controls.Add(StatusLabel);

        // ---------- 右：编辑器 ----------
        int rx = 220;
        Label l1 = UiUtil.Label("输入品质（9 件相同的作为素材）", 9f, Theme.Sub, FontStyle.Regular);
        l1.Location = new Point(rx, 4);
        Controls.Add(l1);

        _gradePanel = new FlowLayoutPanel();
        _gradePanel.Location = new Point(rx, 26);
        _gradePanel.Size = new Size(790, 36);
        _gradePanel.BackColor = Theme.Bg;
        _gradePanel.WrapContents = false;
        Controls.Add(_gradePanel);

        for (int i = 0; i < AppData.InputGrades.Length; i++)
        {
            string code = AppData.InputGrades[i];
            GradeInfo g = AppData.Grade(code);
            GoldBtn b = new GoldBtn();
            b.Text = g.Zh;
            b.Size = new Size(82, 32);
            b.Tag = code;
            // 品质按钮沿用游戏物品品质配色：暗色同色底 + 品质色边框，选中时底色更明显、文字改白。
            b.OffColor = BlendColor(Color.FromArgb(52, 43, 26), g.BgColor, 0.30f);
            b.OffBorder = g.BgColor;
            b.HoverColor = BlendColor(Color.FromArgb(58, 48, 28), g.BgColor, 0.38f);
            b.HoverBorder = BlendColor(g.BgColor, Color.White, 0.15f);
            b.OnColor = BlendColor(Color.FromArgb(52, 43, 26), g.BgColor, 0.45f);
            b.OnBorder = BlendColor(g.BgColor, Color.White, 0.30f);
            b.OnText = Color.White;
            b.Click += delegate { OnGradeClick(b); };
            _gradePanel.Controls.Add(b);
            _gradeBtns.Add(b);
        }

        Label l2 = UiUtil.Label("类型", 9f, Theme.Sub, FontStyle.Regular);
        l2.Location = new Point(rx, 72);
        Controls.Add(l2);

        _typePanel = new FlowLayoutPanel();
        _typePanel.Location = new Point(rx + 46, 66);
        _typePanel.Size = new Size(260, 36);
        _typePanel.BackColor = Theme.Bg;
        _typePanel.WrapContents = false;
        Controls.Add(_typePanel);

        foreach (string tp in Types)
        {
            GoldBtn b = new GoldBtn();
            b.Text = AppData.TypeZh(tp);
            b.Size = new Size(74, 32);
            b.Tag = tp;
            b.Click += delegate { OnTypeClick(b); };
            _typePanel.Controls.Add(b);
            _typeBtns.Add(b);
        }

        Label l3 = UiUtil.Label("合成配方（等级段）", 9f, Theme.Sub, FontStyle.Regular);
        l3.Location = new Point(rx + 300, 72);
        Controls.Add(l3);

        _tierCombo = MakeCombo(rx + 425, 66, 110);
        foreach (string t in AppData.TierNames) _tierCombo.Items.Add(t);
        _tierCombo.SelectedIndexChanged += delegate { OnTierChanged(); };
        Controls.Add(_tierCombo);

        Label l4 = UiUtil.Label("素材仓库", 9f, Theme.Sub, FontStyle.Regular);
        l4.Location = new Point(rx + 548, 72);
        Controls.Add(l4);

        _matCombo = MakeCombo(rx + 606, 66, 52);
        _matCombo.Items.AddRange(new object[] { "1", "2", "3", "4", "5", "6", "7" });
        _matCombo.SelectedIndexChanged += delegate { OnPageChanged(_matCombo, true); };
        Controls.Add(_matCombo);

        Label l5 = UiUtil.Label("产物仓库", 9f, Theme.Sub, FontStyle.Regular);
        l5.Location = new Point(rx + 672, 72);
        Controls.Add(l5);

        _prodCombo = MakeCombo(rx + 730, 66, 52);
        _prodCombo.Items.AddRange(new object[] { "1", "2", "3", "4", "5", "6", "7" });
        _prodCombo.SelectedIndexChanged += delegate { OnPageChanged(_prodCombo, false); };
        Controls.Add(_prodCombo);

        _enabledBox = new CheckBox();
        _enabledBox.Text = "在「自动合成方案」中启用此方案";
        _enabledBox.Location = new Point(rx, 108);
        _enabledBox.AutoSize = true;
        _enabledBox.ForeColor = Theme.Text;
        _enabledBox.BackColor = Color.Transparent;
        _enabledBox.CheckedChanged += delegate
        {
            if (_loading || _current < 0) return;
            PlanStore.Plans[_current].Enabled = _enabledBox.Checked;
            PlanStore.Save();
            RefreshPlanList();
            if (PlansChanged != null) PlansChanged();
        };
        Controls.Add(_enabledBox);

        _pageWarn = UiUtil.Label("", 8.5f, Theme.Red, FontStyle.Bold);
        _pageWarn.Location = new Point(rx + 300, 112);
        _pageWarn.MaximumSize = new Size(470, 30);
        Controls.Add(_pageWarn);

        // 产出分布按钮行
        GoldBtn showBtn = new GoldBtn();
        showBtn.Text = "查看产出分布";
        showBtn.Location = new Point(rx, 142);
        showBtn.Size = new Size(140, 34);
        showBtn.Click += delegate { RefreshDistribution(); };
        Controls.Add(showBtn);

        GoldBtn allBtn = new GoldBtn();
        allBtn.Text = "全部保留";
        allBtn.Location = new Point(rx + 156, 142);
        allBtn.Size = new Size(100, 34);
        allBtn.Click += delegate { SetAllKeep(true); };
        Controls.Add(allBtn);

        GoldBtn noneBtn = new GoldBtn();
        noneBtn.Text = "全部取消";
        noneBtn.Location = new Point(rx + 262, 142);
        noneBtn.Size = new Size(100, 34);
        noneBtn.Click += delegate { SetAllKeep(false); };
        Controls.Add(noneBtn);

        _distInfo = UiUtil.Label("", 9f, Theme.Sub, FontStyle.Regular);
        _distInfo.Location = new Point(rx + 378, 150);
        Controls.Add(_distInfo);

        _distPanel = new Panel();
        _distPanel.Location = new Point(rx, 184);
        _distPanel.Size = new Size(790, 540);
        _distPanel.BackColor = Theme.PanelBg;
        _distPanel.AutoScroll = true;
        _distPanel.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(_distPanel);

        PlanStore.Load(Application.StartupPath);
    }

    public void ReloadPlans()
    {
        RefreshPlanList();
        if (PlanStore.Plans.Count > 0)
        {
            int idx = _current;
            if (idx < 0) idx = 0;
            if (idx >= PlanStore.Plans.Count) idx = PlanStore.Plans.Count - 1;
            _planList.SelectedIndex = idx;
        }
        else
        {
            _current = -1;
            ClearEditor();
        }
    }

#if SOULTEST
    public string DebugSelectPlan(int idx)
    {
        if (idx < 0 || idx >= PlanStore.Plans.Count) return "invalid count=" + PlanStore.Plans.Count;
        _planList.SelectedIndex = idx;
        return "selected=" + _planList.SelectedIndex + " current=" + _current + " name=" + PlanStore.Plans[idx].Name;
    }
#endif

    private GoldBtn MakeSmallBtn(string text, int x, int y)
    {
        GoldBtn b = new GoldBtn();
        b.Text = text;
        b.Font = Theme.F(8.5f, FontStyle.Bold);
        b.Location = new Point(x, y);
        b.Size = new Size(60, 32);
        Controls.Add(b);
        return b;
    }

    private ComboBox MakeCombo(int x, int y, int w)
    {
        ComboBox c = new ComboBox();
        c.DropDownStyle = ComboBoxStyle.DropDownList;
        c.FlatStyle = FlatStyle.Flat;
        c.BackColor = Theme.Card;
        c.ForeColor = Theme.Text;
        c.Location = new Point(x, y);
        c.Size = new Size(w, 26);
        return c;
    }

    private void RefreshPlanList()
    {
        _planList.Items.Clear();
        for (int i = 0; i < PlanStore.Plans.Count; i++)
        {
            Plan p = PlanStore.Plans[i];
            _planList.Items.Add((p.Enabled ? "● " : "○ ") + p.Name + "  [" + AppData.Grade(p.InputGrade).Zh + " " + AppData.TypeZh(p.Type) + " " + AppData.TierNames[Math.Max(0, Math.Min(8, p.Tier - 1))] + "]");
        }
        _planList.SelectedIndex = _current;
    }

    private void ClearEditor()
    {
        _loading = true;
        _gradeBtns.ForEach(delegate (GoldBtn b) { b.Toggled = false; });
        _typeBtns.ForEach(delegate (GoldBtn b) { b.Toggled = false; });
        _tierCombo.SelectedIndex = -1;
        _matCombo.SelectedIndex = -1;
        _prodCombo.SelectedIndex = -1;
        _enabledBox.Checked = false;
        _distPanel.Controls.Clear();
        _distInfo.Text = "";
        if (_pageWarn != null) _pageWarn.Text = "";
        _loading = false;
    }

    private void OnPlanSelected()
    {
        if (_loading) return;
        int idx = _planList.SelectedIndex;
        if (idx < 0 || idx >= PlanStore.Plans.Count) { _current = -1; ClearEditor(); return; }
        _current = idx;
        LoadPlan(PlanStore.Plans[idx]);
    }

    private void LoadPlan(Plan p)
    {
        _loading = true;
        foreach (GoldBtn b in _gradeBtns) b.Toggled = (string)b.Tag == p.InputGrade;
        foreach (GoldBtn b in _typeBtns) b.Toggled = (string)b.Tag == p.Type;
        foreach (GoldBtn b in _gradeBtns) b.Invalidate();
        foreach (GoldBtn b in _typeBtns) b.Invalidate();
        _tierCombo.SelectedIndex = Math.Max(0, Math.Min(8, p.Tier - 1));
        _matCombo.SelectedIndex = Math.Max(0, Math.Min(6, p.MaterialPage - 1));
        _prodCombo.SelectedIndex = Math.Max(0, Math.Min(6, p.ProductPage - 1));
        _enabledBox.Checked = p.Enabled;
        _loading = false;
        RefreshDlcPageWarning();
        RefreshDistribution();
    }

    // 当前方案是否用到未启用的仓库页（通常是未勾选仓库DLC时的第5~7页）。
    private void RefreshDlcPageWarning()
    {
        if (_pageWarn == null) return;
        if (_current < 0 || _current >= PlanStore.Plans.Count) { _pageWarn.Text = ""; return; }
        Plan p = PlanStore.Plans[_current];
        int pc = AppSettings.I.PageCount;
        List<int> bad = new List<int>();
        if (p.MaterialPage < 1 || p.MaterialPage > pc) bad.Add(p.MaterialPage);
        if (p.ProductPage < 1 || p.ProductPage > pc)
        {
            if (!bad.Contains(p.ProductPage)) bad.Add(p.ProductPage);
        }
        if (bad.Count == 0) { _pageWarn.Text = ""; return; }
        bad.Sort();
        List<string> parts = new List<string>();
        foreach (int x in bad) parts.Add(x.ToString());
        string why = AppSettings.I.WarehouseDlcBought
            ? ("当前仓库仅 " + pc + " 页")
            : ("未勾选仓库DLC（仅 " + pc + " 页）");
        _pageWarn.Text = "⚠ " + why + "：本方案使用第" + string.Join("、", parts.ToArray()) + "页，自动合成会跳过。";
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) RefreshDlcPageWarning();
    }

    private static Color BlendColor(Color a, Color b, float t)
    {
        if (t < 0f) t = 0f;
        if (t > 1f) t = 1f;
        return Color.FromArgb(
            (int)Math.Round(a.A * (1f - t) + b.A * t),
            (int)Math.Round(a.R * (1f - t) + b.R * t),
            (int)Math.Round(a.G * (1f - t) + b.G * t),
            (int)Math.Round(a.B * (1f - t) + b.B * t));
    }

    private void OnGradeClick(GoldBtn b)
    {
        if (_current < 0) return;
        Plan p = PlanStore.Plans[_current];
        p.InputGrade = (string)b.Tag;
        foreach (GoldBtn x in _gradeBtns) { x.Toggled = (x == b); x.Invalidate(); }
        PlanStore.Save();
        RefreshPlanList();
        RefreshDistribution();
    }

    private void OnTypeClick(GoldBtn b)
    {
        if (_current < 0) return;
        Plan p = PlanStore.Plans[_current];
        p.Type = (string)b.Tag;
        foreach (GoldBtn x in _typeBtns) { x.Toggled = (x == b); x.Invalidate(); }
        PlanStore.Save();
        RefreshPlanList();
        RefreshDistribution();
    }

    private void OnTierChanged()
    {
        if (_loading || _current < 0) return;
        Plan p = PlanStore.Plans[_current];
        p.Tier = _tierCombo.SelectedIndex + 1;
        PlanStore.Save();
        RefreshPlanList();
        RefreshDistribution();
    }

    private void OnPageChanged(ComboBox c, bool material)
    {
        if (_loading || _current < 0) return;
        Plan p = PlanStore.Plans[_current];
        int page = c.SelectedIndex + 1;
        int pc = AppSettings.I.PageCount;
        if (page > pc)
        {
            MessageBox.Show(this, "当前未勾选“已购买仓库DLC”，仓库只有 " + pc + " 页，不能选择第 " + page + " 页。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _loading = true;
            c.SelectedIndex = (material ? p.MaterialPage : p.ProductPage) - 1;
            _loading = false;
            return;
        }
        if (material)
        {
            if (page == p.ProductPage)
            {
                MessageBox.Show(this, "素材仓库和产物仓库不能选择同一页。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _loading = true;
                c.SelectedIndex = p.MaterialPage - 1;
                _loading = false;
                return;
            }
            p.MaterialPage = page;
        }
        else
        {
            if (page == p.MaterialPage)
            {
                MessageBox.Show(this, "素材仓库和产物仓库不能选择同一页。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _loading = true;
                c.SelectedIndex = p.ProductPage - 1;
                _loading = false;
                return;
            }
            p.ProductPage = page;
        }
        PlanStore.Save();
        RefreshDlcPageWarning();
    }

    private void SetAllKeep(bool keep)
    {
        if (_current < 0) return;
        Plan p = PlanStore.Plans[_current];
        SynthResult res = AppData.GetSynth(p.InputGrade, p.Type, p.Tier);
        foreach (SynthOutput o in res.Outputs)
        {
            foreach (string id in o.Items)
            {
                if (keep) { if (!p.Keep.Contains(id)) p.Keep.Add(id); }
                else p.Keep.Remove(id);
            }
        }
        PlanStore.Save();
        RefreshDistribution();
    }

    private void RefreshDistribution()
    {
        if (_current < 0) { return; }
        Plan p = PlanStore.Plans[_current];
        SynthResult res = AppData.GetSynth(p.InputGrade, p.Type, p.Tier);
        _distPanel.SuspendLayout();
        _distPanel.Controls.Clear();
        _distPanel.AutoScrollMinSize = new Size(0, 0);
        _distPanel.AutoScrollPosition = new Point(0, 0);
        Panel content = new Panel();
        content.BackColor = Theme.PanelBg;
        content.Location = new Point(0, 0);
        int width = _distPanel.ClientSize.Width - 28;
        int y = 8;
        int totalItems = 0;

        if (res.Outputs.Count == 0)
        {
            Label none = UiUtil.Label("该品质 / 类型 / 等级段没有合成配方（宇宙品质无法作为素材）。", 9.5f, Theme.Sub, FontStyle.Regular);
            none.Location = new Point(12, 12);
            content.Controls.Add(none);
        }
        else
        {
            List<SynthOutput> outs = res.OrderByGrade(new List<string>(AppData.GradeOrder));
            foreach (SynthOutput o in outs)
            {
                GradeInfo g = AppData.Grade(o.Grade);
                bool collapsed = _collapsed.Contains(_current + ":" + o.Grade);
                Panel head = new Panel();
                head.Location = new Point(8, y);
                head.Size = new Size(width, 30);
                head.BackColor = Theme.PanelBg;
                Label dot = UiUtil.Label(collapsed ? "▶" : "■", 10f, g.BgColor, FontStyle.Bold);
                dot.Location = new Point(0, 2);
                head.Controls.Add(dot);
                Label title = UiUtil.Label(g.Zh + "（" + g.En + "）", 11f, g.BgColor, FontStyle.Bold);
                title.Location = new Point(20, 2);
                head.Controls.Add(title);
                Label prob = UiUtil.Label((o.Probability * 100.0).ToString("0.0") + "% 概率    共 " + o.Items.Count + " 件物品", 9.5f, Theme.Text, FontStyle.Regular);
                prob.Location = new Point(180, 5);
                head.Controls.Add(prob);
                SynthOutput oo = o;
                GoldBtn keepAll = new GoldBtn();
                keepAll.Text = "全选本品质";
                keepAll.Font = Theme.F(7.5f, FontStyle.Bold);
                keepAll.Size = new Size(92, 22);
                keepAll.Location = new Point(width - 58 - 196, 3);
                keepAll.Click += delegate
                {
                    Plan pl = PlanStore.Plans[_current];
                    foreach (string id in oo.Items) if (!pl.Keep.Contains(id)) pl.Keep.Add(id);
                    PlanStore.Save();
                    RefreshDistribution();
                };
                head.Controls.Add(keepAll);
                GoldBtn noneAll = new GoldBtn();
                noneAll.Text = "全不选本品质";
                noneAll.Font = Theme.F(7.5f, FontStyle.Bold);
                noneAll.Size = new Size(100, 22);
                noneAll.Location = new Point(width - 58 - 100, 3);
                noneAll.Click += delegate
                {
                    Plan pl = PlanStore.Plans[_current];
                    foreach (string id in oo.Items) pl.Keep.Remove(id);
                    PlanStore.Save();
                    RefreshDistribution();
                };
                head.Controls.Add(noneAll);
                GoldBtn collapse = new GoldBtn();
                collapse.Text = collapsed ? "展开" : "收起";
                collapse.Font = Theme.F(7.5f, FontStyle.Bold);
                collapse.Size = new Size(54, 22);
                collapse.Location = new Point(width - 58, 3);
                collapse.Click += delegate
                {
                    string key = _current + ":" + oo.Grade;
                    if (_collapsed.Contains(key)) _collapsed.Remove(key); else _collapsed.Add(key);
                    RefreshDistribution();
                };
                head.Controls.Add(collapse);
                content.Controls.Add(head);
                y += 34;
                if (collapsed) continue;

                int cardW = 148, cardH = 46, gap = 6;
                int avail = width - 24;
                int cols = Math.Max(1, (avail + gap) / (cardW + gap));
                int rows = (o.Items.Count + cols - 1) / cols;
                FlowLayoutPanel flow = new FlowLayoutPanel();
                flow.Location = new Point(8, y);
                flow.Size = new Size(avail, rows * (cardH + gap) + 4);
                flow.BackColor = Theme.PanelBg;
                flow.WrapContents = true;
                flow.Padding = new Padding(0);
                List<string> items = new List<string>(o.Items);
                items.Sort(delegate (string a, string b)
                {
                    ItemInfo ia, ib;
                    AppData.Items.TryGetValue(a, out ia);
                    AppData.Items.TryGetValue(b, out ib);
                    int la = ia != null ? ia.Level : 0;
                    int lb = ib != null ? ib.Level : 0;
                    if (la != lb) return la.CompareTo(lb);
                    return AppData.ItemName(a).CompareTo(AppData.ItemName(b));
                });
                foreach (string id in items)
                {
                    ItemCard card = new ItemCard();
                    card.ItemId = id;
                    card.Size = new Size(cardW, cardH);
                    card.Margin = new Padding(0, 0, gap, gap);
                    card.Selected = p.Keep.Contains(id);
                    ItemCard cap = card;
                    card.OnToggle += delegate
                    {
                        Plan pl = PlanStore.Plans[_current];
                        if (cap.Selected) { if (!pl.Keep.Contains(cap.ItemId)) pl.Keep.Add(cap.ItemId); }
                        else pl.Keep.Remove(cap.ItemId);
                        PlanStore.Save();
                    };
                    flow.Controls.Add(card);
                    totalItems++;
                }
                content.Controls.Add(flow);
                y += flow.Height + 10;
            }
        }
        int maxBottom = 0;
        foreach (Control c in content.Controls) if (c.Bottom > maxBottom) maxBottom = c.Bottom;
        content.Size = new Size(_distPanel.ClientSize.Width, maxBottom + 16);
        _distPanel.Controls.Add(content);
        _distPanel.AutoScrollMinSize = new Size(0, content.Height);
        _distPanel.AutoScrollPosition = new Point(0, 0);
        _distPanel.ResumeLayout();

        _distInfo.Text = "合计 " + res.Outputs.Count + " 个品质 / " + totalItems + " 件可能产物；点击物品=保留（上锁并存入产物仓库）";
    }

    public void RefreshForExternalChange()
    {
        RefreshPlanList();
        LoadPlan(PlanStore.Plans[_current]);
    }

    private void NewPlan()
    {
        if (PlanStore.Plans.Count >= PlanStore.MaxPlans)
        {
            MessageBox.Show(this, "最多只能创建 10 个方案。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        InputDialog dlg = new InputDialog("新建方案", "输入方案名称：", "方案" + (PlanStore.Plans.Count + 1));
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string name = dlg.Value;
        if (name.Length == 0) name = "方案" + (PlanStore.Plans.Count + 1);
        Plan p = new Plan();
        p.Name = name;
        PlanStore.Plans.Add(p);
        PlanStore.Save();
        _current = PlanStore.Plans.Count - 1;
        RefreshPlanList();
        LoadPlan(p);
        if (PlansChanged != null) PlansChanged();
    }

    private void RenamePlan()
    {
        if (_current < 0) return;
        Plan p = PlanStore.Plans[_current];
        InputDialog dlg = new InputDialog("重命名方案", "输入新的方案名称：", p.Name);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (dlg.Value.Length == 0) return;
        p.Name = dlg.Value;
        PlanStore.Save();
        RefreshPlanList();
        LoadPlan(p);
        if (PlansChanged != null) PlansChanged();
    }

    private void DeletePlan()
    {
        if (_current < 0) return;
        Plan p = PlanStore.Plans[_current];
        if (MessageBox.Show(this, "确定删除方案「" + p.Name + "」吗？", "删除", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        PlanStore.Plans.RemoveAt(_current);
        PlanStore.Save();
        _current = PlanStore.Plans.Count > 0 ? 0 : -1;
        RefreshPlanList();
        if (_current >= 0) LoadPlan(PlanStore.Plans[0]); else ClearEditor();
        if (PlansChanged != null) PlansChanged();
    }
}

