using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

// 自动制作页面：左侧大方案，右侧小方案编辑；独立手动启动。
public sealed class AutoCraftPage : UserControl
{
    private PlanTileList _planList;
    private Label _planHeader;
    private Label _status;
    private GoldBtn _btnNew, _btnRename, _btnDelete;
    private GoldBtn _btnAddStep, _btnSave;
    private GoldBtn _btnStart, _btnStop;
    private CheckBox _chkStore, _chkProcess;
    private System.Windows.Forms.Timer _uiTimer;
    private Label[] _rowNumbers = new Label[AutoCraftPlanStore.MaxSteps];
    private Panel[] _rowPanels = new Panel[AutoCraftPlanStore.MaxSteps];
    private ComboBox[] _kinds = new ComboBox[AutoCraftPlanStore.MaxSteps];
    private ComboBox[] _opt1 = new ComboBox[AutoCraftPlanStore.MaxSteps];
    private ComboBox[] _opt2 = new ComboBox[AutoCraftPlanStore.MaxSteps];
    private ComboBox[] _counts = new ComboBox[AutoCraftPlanStore.MaxSteps];
    private GoldBtn[] _deletes = new GoldBtn[AutoCraftPlanStore.MaxSteps];
    private bool _loading;
    private bool _runningUi;
    private string _localStatus = "";
    private int _current = -1;

    private static readonly Color ListBg = Theme.PanelBg;

    public AutoCraftPage()
    {
        BackColor = Theme.Bg;
        Font = Theme.F(9.5f, FontStyle.Regular);
        ForeColor = Theme.Text;
        DoubleBuffered = true;

        AutoCraftPlanStore.Load(Application.StartupPath);

        Label title = UiUtil.Label("自动制作", 13f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(16, 8);
        Controls.Add(title);

        Label hint = UiUtil.Label(
            "大方案独立手动启动；小方案按顺序执行。某个小方案材料不足时转到下一个小方案；出现背包/宝箱满提示时结束整个大方案。",
            8.5f, Theme.Sub, FontStyle.Regular);
        hint.Location = new Point(16, 36);
        hint.MaximumSize = new Size(960, 34);
        Controls.Add(hint);

        // 左侧方案列表
        Label planLabel = UiUtil.Label("制作方案（最多 10 个）", 10.5f, Theme.Gold, FontStyle.Bold);
        planLabel.Location = new Point(16, 78);
        Controls.Add(planLabel);

        _planList = new PlanTileList();
        _planList.Location = new Point(16, 104);
        _planList.Size = new Size(190, 370);
        _planList.BackColor = ListBg;
        _planList.ForeColor = Theme.Text;
        _planList.Font = Theme.F(9.5f, FontStyle.Regular);
        _planList.SelectedIndexChanged += delegate { OnPlanSelected(); };
        Controls.Add(_planList);

        _btnNew = SmallButton("新建方案", 16, 482, 60);
        _btnNew.Click += delegate { NewPlan(); };
        Controls.Add(_btnNew);
        _btnRename = SmallButton("重命名", 80, 482, 60);
        _btnRename.Click += delegate { RenamePlan(); };
        Controls.Add(_btnRename);
        _btnDelete = SmallButton("删除", 144, 482, 62);
        _btnDelete.Click += delegate { DeletePlan(); };
        Controls.Add(_btnDelete);

        // 右侧编辑区
        _planHeader = UiUtil.Label("请选择或新建制作方案", 10.5f, Theme.Gold, FontStyle.Bold);
        _planHeader.Location = new Point(220, 78);
        _planHeader.MaximumSize = new Size(740, 22);
        Controls.Add(_planHeader);

        _btnAddStep = SmallButton("添加小方案", 220, 102, 110);
        _btnAddStep.Click += delegate { AddStep(); };
        Controls.Add(_btnAddStep);
        _btnSave = SmallButton("保存方案", 338, 102, 90);
        _btnSave.Click += delegate { SavePlans(); _localStatus = "已保存方案。"; };
        Controls.Add(_btnSave);

        Label h1 = UiUtil.Label("类型", 8.5f, Theme.Sub, FontStyle.Regular);
        h1.Location = new Point(248, 137);
        Controls.Add(h1);
        Label h2 = UiUtil.Label("等级段 / 灵魂石", 8.5f, Theme.Sub, FontStyle.Regular);
        h2.Location = new Point(340, 137);
        Controls.Add(h2);
        Label h3 = UiUtil.Label("类别 / 难度", 8.5f, Theme.Sub, FontStyle.Regular);
        h3.Location = new Point(520, 137);
        Controls.Add(h3);
        Label h4 = UiUtil.Label("次数", 8.5f, Theme.Sub, FontStyle.Regular);
        h4.Location = new Point(673, 137);
        Controls.Add(h4);

        for (int i = 0; i < AutoCraftPlanStore.MaxSteps; i++)
        {
            CreateRow(i);
        }

        _btnStart = new GoldBtn();
        _btnStart.Text = "开始自动制作";
        _btnStart.Location = new Point(220, 470);
        _btnStart.Size = new Size(160, 34);
        _btnStart.Font = Theme.F(9.5f, FontStyle.Bold);
        _btnStart.Click += delegate { StartSelected(); };
        Controls.Add(_btnStart);

        _btnStop = new GoldBtn();
        _btnStop.Text = "停止流程";
        _btnStop.Location = new Point(392, 470);
        _btnStop.Size = new Size(110, 34);
        _btnStop.Font = Theme.F(9.5f, FontStyle.Bold);
        _btnStop.Click += delegate { StopRun(); };
        Controls.Add(_btnStop);

        _status = UiUtil.Label("未运行", 8.5f, Theme.Sub, FontStyle.Regular);
        _status.Location = new Point(220, 510);
        _status.MaximumSize = new Size(760, 42);
        Controls.Add(_status);

        _chkStore = new CheckBox();
        _chkStore.Text = "自动制作结束后自动清理（执行一次仓库存放）";
        _chkStore.AutoSize = true;
        _chkStore.Location = new Point(220, 558);
        _chkStore.BackColor = Theme.Bg;
        _chkStore.ForeColor = Theme.Text;
        _chkStore.Font = Theme.F(9.5f, FontStyle.Regular);
        _chkStore.Checked = AppSettings.I.AutoCraftAfterFullStore;
        _chkStore.CheckedChanged += delegate
        {
            AppSettings.I.AutoCraftAfterFullStore = _chkStore.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("自动制作：结束后仓库存放 = " + (_chkStore.Checked ? "开" : "关") + "。");
        };
        Controls.Add(_chkStore);

        _chkProcess = new CheckBox();
        _chkProcess.Text = "剩余物品处理（勾选后在仓库存放之后执行）";
        _chkProcess.AutoSize = true;
        _chkProcess.Location = new Point(220, 586);
        _chkProcess.BackColor = Theme.Bg;
        _chkProcess.ForeColor = Theme.Text;
        _chkProcess.Font = Theme.F(9.5f, FontStyle.Regular);
        _chkProcess.Checked = AppSettings.I.AutoCraftAfterFullProcess;
        _chkProcess.CheckedChanged += delegate
        {
            AppSettings.I.AutoCraftAfterFullProcess = _chkProcess.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("自动制作：剩余物品处理（存放后） = " + (_chkProcess.Checked ? "开" : "关") + "。");
        };
        Controls.Add(_chkProcess);

        Label note1 = UiUtil.Label("装备：先选等级段，再选武器/副武器/头盔/盔甲/手套/鞋子/饰品。灵魂石：先选材料或金币（不含公会），再选普通/噩梦/地狱/折磨。",
            8.5f, Theme.Sub, FontStyle.Regular);
        note1.Location = new Point(220, 618);
        note1.MaximumSize = new Size(760, 36);
        Controls.Add(note1);

        Label note2 = UiUtil.Label("与主循环、贸易船按现有规则排队；与清灵魂石互斥。F9 可停止。",
            8.5f, Theme.Sub, FontStyle.Regular);
        note2.Location = new Point(220, 650);
        note2.MaximumSize = new Size(760, 22);
        Controls.Add(note2);

        RefreshPlanList(AutoCraftPlanStore.Plans.Count > 0 ? 0 : -1);
        RefreshRunUi();

        _uiTimer = new System.Windows.Forms.Timer();
        _uiTimer.Interval = 250;
        _uiTimer.Tick += delegate { RefreshRunUi(); };
        _uiTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_uiTimer != null) { _uiTimer.Stop(); _uiTimer.Dispose(); _uiTimer = null; }
        }
        base.Dispose(disposing);
    }

    private static GoldBtn SmallButton(string text, int x, int y, int w)
    {
        GoldBtn b = new GoldBtn();
        b.Text = text;
        b.Location = new Point(x, y);
        b.Size = new Size(w, 30);
        b.Font = Theme.F(8.5f, FontStyle.Bold);
        return b;
    }

    private void CreateRow(int i)
    {
        Panel row = new Panel();
        row.Location = new Point(220, 158 + i * 30);
        row.Size = new Size(700, 28);
        row.BackColor = Theme.Bg;
        row.Visible = false;
        Controls.Add(row);

        Label num = UiUtil.Label((i + 1).ToString(), 8.5f, Theme.Sub, FontStyle.Regular);
        num.Location = new Point(2, 5);
        num.Size = new Size(20, 18);
        row.Controls.Add(num);

        _kinds[i] = MakeCombo(28, 2, 82);
        _kinds[i].Items.Add("装备");
        _kinds[i].Items.Add("灵魂石");
        _kinds[i].SelectedIndex = 0;
        int idx = i;
        _kinds[i].SelectedIndexChanged += delegate { OnRowKindChanged(idx); };
        row.Controls.Add(_kinds[i]);

        _opt1[i] = MakeCombo(116, 2, 174);
        _opt1[i].SelectedIndexChanged += delegate { OnRowEdited(idx); };
        row.Controls.Add(_opt1[i]);

        _opt2[i] = MakeCombo(298, 2, 145);
        _opt2[i].SelectedIndexChanged += delegate { OnRowEdited(idx); };
        row.Controls.Add(_opt2[i]);

        _counts[i] = MakeCombo(451, 2, 145);
        _counts[i].Items.AddRange(AutoCraftCatalog.CountLabels);
        _counts[i].SelectedIndex = 0;
        _counts[i].SelectedIndexChanged += delegate { OnRowEdited(idx); };
        row.Controls.Add(_counts[i]);

        _deletes[i] = SmallButton("删", 604, 1, 46);
        _deletes[i].Font = Theme.F(8f, FontStyle.Bold);
        _deletes[i].Click += delegate { DeleteStep(idx); };
        row.Controls.Add(_deletes[i]);

        _rowPanels[i] = row;
        _rowNumbers[i] = num;
    }

    private static ComboBox MakeCombo(int x, int y, int w)
    {
        ComboBox c = new ComboBox();
        c.DropDownStyle = ComboBoxStyle.DropDownList;
        c.Location = new Point(x, y);
        c.Size = new Size(w, 26);
        c.BackColor = Theme.Card;
        c.ForeColor = Theme.Text;
        c.Font = Theme.F(8.5f, FontStyle.Regular);
        c.FlatStyle = FlatStyle.Flat;
        return c;
    }

    public void ReloadPlans()
    {
        int sel = _current;
        if (sel < 0 || sel >= AutoCraftPlanStore.Plans.Count) sel = AutoCraftPlanStore.Plans.Count > 0 ? 0 : -1;
        RefreshPlanList(sel);
    }

#if SOULTEST
    public void DebugStartSelected() { StartSelected(); }
    public void DebugStop() { StopRun(); }
#endif

    private AutoCraftPlan CurrentPlan
    {
        get
        {
            if (_current < 0 || _current >= AutoCraftPlanStore.Plans.Count) return null;
            return AutoCraftPlanStore.Plans[_current];
        }
    }

    private void OnPlanSelected()
    {
        if (_loading) return;
        int idx = _planList.SelectedIndex;
        if (idx < 0 || idx >= AutoCraftPlanStore.Plans.Count)
        {
            _current = -1;
            ClearEditor();
            return;
        }
        _current = idx;
        LoadPlan(AutoCraftPlanStore.Plans[idx]);
    }

    private void RefreshPlanList(int select)
    {
        _loading = true;
        _planList.Items.Clear();
        for (int i = 0; i < AutoCraftPlanStore.Plans.Count; i++)
        {
            AutoCraftPlan p = AutoCraftPlanStore.Plans[i];
            _planList.Items.Add(p.Name + "  [" + p.Steps.Count + "个小方案]");
        }
        if (select < 0 || select >= AutoCraftPlanStore.Plans.Count) select = -1;
        if (select >= 0)
        {
            _current = select;
            _planList.SelectedIndex = select;
        }
        else
        {
            _current = -1;
        }
        _loading = false;
        if (_current >= 0) LoadPlan(AutoCraftPlanStore.Plans[_current]);
        else ClearEditor();
    }

    private void UpdateCurrentListLine()
    {
        if (_current < 0 || _current >= AutoCraftPlanStore.Plans.Count) return;
        if (_current >= _planList.Items.Count) return;
        AutoCraftPlan p = AutoCraftPlanStore.Plans[_current];
        string text = p.Name + "  [" + p.Steps.Count + "个小方案]";
        if (_planList.Items[_current].ToString() == text) return;
        _loading = true;
        _planList.Items[_current] = text;
        _planList.SelectedIndex = _current;
        _loading = false;
    }

#if SOULTEST
    public string DebugSelectPlan(int idx)
    {
        if (idx < 0 || idx >= AutoCraftPlanStore.Plans.Count) return "invalid count=" + AutoCraftPlanStore.Plans.Count;
        _planList.SelectedIndex = idx;
        return "selected=" + _planList.SelectedIndex + " current=" + _current + " name=" + (CurrentPlan != null ? CurrentPlan.Name : "");
    }
#endif

    private void ClearEditor()
    {
        _planHeader.Text = "请选择或新建制作方案";
        _loading = true;
        for (int i = 0; i < AutoCraftPlanStore.MaxSteps; i++)
        {
            _rowPanels[i].Visible = false;
        }
        _loading = false;
    }

    private void LoadPlan(AutoCraftPlan p)
    {
        _planHeader.Text = "当前方案：" + p.Name + "（" + p.Steps.Count + "/" + AutoCraftPlanStore.MaxSteps + " 个小方案）";
        _loading = true;
        for (int i = 0; i < AutoCraftPlanStore.MaxSteps; i++)
        {
            if (i >= p.Steps.Count)
            {
                _rowPanels[i].Visible = false;
                continue;
            }
            AutoCraftStep s = p.Steps[i];
            _rowPanels[i].Visible = true;
            _kinds[i].SelectedIndex = s.Kind == "Soulstone" ? 1 : 0;
            PopulateOptionCombos(i, s);
            _counts[i].SelectedIndex = AutoCraftCatalog.CountSlot(s.Count);
        }
        _loading = false;
    }

    private void PopulateOptionCombos(int i, AutoCraftStep s)
    {
        bool soul = s.Kind == "Soulstone";
        _opt1[i].Items.Clear();
        _opt2[i].Items.Clear();
        if (!soul)
        {
            _opt1[i].Items.AddRange(AutoCraftCatalog.Levels);
            _opt2[i].Items.AddRange(AutoCraftCatalog.Categories);
            _opt1[i].SelectedIndex = Math.Max(0, Math.Min(AutoCraftCatalog.Levels.Length - 1, s.LevelIndex));
            _opt2[i].SelectedIndex = Math.Max(0, Math.Min(AutoCraftCatalog.Categories.Length - 1, s.CategoryIndex));
        }
        else
        {
            _opt1[i].Items.AddRange(AutoCraftCatalog.SoulTypes);
            _opt2[i].Items.AddRange(AutoCraftCatalog.Difficulties);
            _opt1[i].SelectedIndex = Math.Max(0, Math.Min(AutoCraftCatalog.SoulTypes.Length - 1, s.SoulTypeIndex));
            _opt2[i].SelectedIndex = Math.Max(0, Math.Min(AutoCraftCatalog.Difficulties.Length - 1, s.DifficultyIndex));
        }
    }

    private void OnRowKindChanged(int i)
    {
        if (_loading) return;
        AutoCraftPlan p = CurrentPlan;
        if (p == null || i >= p.Steps.Count) return;
        AutoCraftStep s = p.Steps[i];
        string newKind = _kinds[i].SelectedIndex == 1 ? "Soulstone" : "Gear";
        if (newKind != s.Kind)
        {
            s.Kind = newKind;
            _loading = true;
            PopulateOptionCombos(i, s);
            _loading = false;
        }
        OnRowEdited(i);
    }

    private void OnRowEdited(int i)
    {
        if (_loading) return;
        AutoCraftPlan p = CurrentPlan;
        if (p == null || i >= p.Steps.Count) return;
        AutoCraftStep s = p.Steps[i];
        s.Kind = _kinds[i].SelectedIndex == 1 ? "Soulstone" : "Gear";
        if (s.Kind == "Gear")
        {
            s.LevelIndex = _opt1[i].SelectedIndex >= 0 ? _opt1[i].SelectedIndex : s.LevelIndex;
            s.CategoryIndex = _opt2[i].SelectedIndex >= 0 ? _opt2[i].SelectedIndex : s.CategoryIndex;
        }
        else
        {
            s.SoulTypeIndex = _opt1[i].SelectedIndex >= 0 ? _opt1[i].SelectedIndex : s.SoulTypeIndex;
            s.DifficultyIndex = _opt2[i].SelectedIndex >= 0 ? _opt2[i].SelectedIndex : s.DifficultyIndex;
        }
        int ci = _counts[i].SelectedIndex;
        if (ci >= 0 && ci < AutoCraftCatalog.Counts.Length) s.Count = AutoCraftCatalog.Counts[ci];
        AutoCraftPlanStore.ClampStep(s);
        SavePlans();
    }

    private void SavePlans()
    {
        AutoCraftPlanStore.Save();
    }

    private void NewPlan()
    {
        if (AutoCraftAuto.Running) return;
        if (AutoCraftPlanStore.Plans.Count >= AutoCraftPlanStore.MaxPlans)
        {
            _localStatus = "制作方案已达上限（最多 10 个）。";
            return;
        }
        string def = "方案 " + (AutoCraftPlanStore.Plans.Count + 1);
        string name = PromptName("新建制作方案", "请输入大方案名称：", def);
        if (name == null) return;
        AutoCraftPlan p = new AutoCraftPlan();
        p.Name = name;
        AutoCraftPlanStore.Plans.Add(p);
        AutoCraftPlanStore.Save();
        _localStatus = "已新建大方案「" + name + "」。";
        RefreshPlanList(AutoCraftPlanStore.Plans.Count - 1);
    }

    private void RenamePlan()
    {
        if (AutoCraftAuto.Running) return;
        AutoCraftPlan p = CurrentPlan;
        if (p == null) { _localStatus = "请先选择要重命名的方案。"; return; }
        string name = PromptName("重命名制作方案", "请输入新名称：", p.Name);
        if (name == null) return;
        p.Name = name;
        AutoCraftPlanStore.Save();
        _localStatus = "已重命名方案为「" + name + "」。";
        UpdateCurrentListLine();
        _planHeader.Text = "当前方案：" + p.Name + "（" + p.Steps.Count + "/" + AutoCraftPlanStore.MaxSteps + " 个小方案）";
    }

    private void DeletePlan()
    {
        if (AutoCraftAuto.Running) return;
        AutoCraftPlan p = CurrentPlan;
        if (p == null) { _localStatus = "请先选择要删除的方案。"; return; }
        if (MessageBox.Show("确定删除大方案「" + p.Name + "」？", "自动制作", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        int idx = _current;
        AutoCraftPlanStore.Plans.RemoveAt(idx);
        AutoCraftPlanStore.Save();
        _localStatus = "已删除大方案「" + p.Name + "」。";
        int sel = idx < AutoCraftPlanStore.Plans.Count ? idx : AutoCraftPlanStore.Plans.Count - 1;
        RefreshPlanList(sel);
    }

    private string PromptName(string title, string prompt, string initial)
    {
        using (InputDialog dlg = new InputDialog(title, prompt, initial))
        {
            if (dlg.ShowDialog(ParentForm) != DialogResult.OK) return null;
            string name = dlg.Value;
            if (name == null) return null;
            name = name.Trim();
            if (name.Length == 0) return null;
            if (name.Length > 40) name = name.Substring(0, 40);
            return name;
        }
    }

    private void AddStep()
    {
        if (AutoCraftAuto.Running) return;
        AutoCraftPlan p = CurrentPlan;
        if (p == null) { _localStatus = "请先新建或选择一个大方案。"; return; }
        if (p.Steps.Count >= AutoCraftPlanStore.MaxSteps)
        {
            _localStatus = "小方案已达上限（每个大方案最多 10 个）。";
            return;
        }
        p.Steps.Add(AutoCraftCatalog.NewStep());
        AutoCraftPlanStore.Save();
        LoadPlan(p);
        UpdateCurrentListLine();
        _planHeader.Text = "当前方案：" + p.Name + "（" + p.Steps.Count + "/" + AutoCraftPlanStore.MaxSteps + " 个小方案）";
    }

    private void DeleteStep(int i)
    {
        if (AutoCraftAuto.Running) return;
        AutoCraftPlan p = CurrentPlan;
        if (p == null || i < 0 || i >= p.Steps.Count) return;
        p.Steps.RemoveAt(i);
        AutoCraftPlanStore.Save();
        LoadPlan(p);
        UpdateCurrentListLine();
        _planHeader.Text = "当前方案：" + p.Name + "（" + p.Steps.Count + "/" + AutoCraftPlanStore.MaxSteps + " 个小方案）";
    }

    private void StartSelected()
    {
        if (AutoCraftAuto.Running)
        {
            _localStatus = "自动制作已经在运行。";
            RefreshRunUi();
            return;
        }
        AutoCraftPlan p = CurrentPlan;
        if (p == null) { _localStatus = "请先选择一个大方案。"; RefreshRunUi(); return; }
        if (p.Steps.Count == 0) { _localStatus = "请先添加至少一个小方案。"; RefreshRunUi(); return; }
        string msg;
        if (!AutoCraftAuto.Start(p, out msg))
        {
            _localStatus = "未能启动：" + msg;
            Engine.Log("自动制作：未能启动：" + msg);
            RefreshRunUi();
            return;
        }
        _localStatus = "";
        RefreshRunUi();
    }

    private void StopRun()
    {
        AutoCraftAuto.Stop();
        _localStatus = "";
        RefreshRunUi();
    }

    private void SetEditing(bool enabled)
    {
        _planList.Enabled = enabled;
        _btnNew.Enabled = enabled;
        _btnRename.Enabled = enabled;
        _btnDelete.Enabled = enabled;
        _btnAddStep.Enabled = enabled;
        _btnSave.Enabled = enabled;
        for (int i = 0; i < AutoCraftPlanStore.MaxSteps; i++)
        {
            _kinds[i].Enabled = enabled;
            _opt1[i].Enabled = enabled;
            _opt2[i].Enabled = enabled;
            _counts[i].Enabled = enabled;
            _deletes[i].Enabled = enabled;
        }
    }

    private void RefreshRunUi()
    {
        bool running = AutoCraftAuto.Running;
        if (running != _runningUi)
        {
            _runningUi = running;
            SetEditing(!running);
        }
        _btnStart.Enabled = !running;
        _btnStop.Enabled = running;
        string text = running ? AutoCraftAuto.GetStatusText() : (_localStatus.Length > 0 ? _localStatus : AutoCraftAuto.GetStatusText());
        if (text == null) text = "";
        if (_status.Text != text) _status.Text = text;
    }
}
