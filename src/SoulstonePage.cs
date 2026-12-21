using System;
using System.Drawing;
using System.Windows.Forms;

// 清灵魂石自动开箱页面：独立手动运行，不纳入主循环。
public sealed class SoulstonePage : UserControl
{
    private static readonly string[] SoulTypeValues = new string[] { "normal", "polluted", "material", "gold" };
    private ComboBox _typeCombo;
    private ComboBox _chapterCombo;
    private Label _chapterLabel;
    private Label _chapterHint;
    private CheckBox _chkStore;
    private CheckBox _chkProcess;
    private GoldBtn _btnStart;
    private GoldBtn _btnStop;
    private Label _lblStatus;
    private System.Windows.Forms.Timer _uiTimer;

    public SoulstonePage()
    {
        BackColor = Theme.Bg;
        Font = Theme.F(9.5f, FontStyle.Regular);
        ForeColor = Theme.Text;

        Label title = UiUtil.Label("清灵魂石自动开箱", 13f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(16, 12);
        Controls.Add(title);

        // 醒目的“必须拉到最顶”提示；不提供自动滚动。
        Panel topWarnPanel = new Panel();
        topWarnPanel.Location = new Point(16, 40);
        topWarnPanel.Size = new Size(900, 52);
        topWarnPanel.BackColor = Color.FromArgb(80, 31, 26);
        topWarnPanel.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(topWarnPanel);

        Label topWarn1 = UiUtil.Label("⚠ 普通/污染：先把地图滚到每章第10关；材料/金币：用最右紫色“地下城”页，固定单关卡、无章节", 9.5f, Color.FromArgb(255, 173, 102), FontStyle.Bold);
        topWarn1.Location = new Point(10, 4);
        topWarn1.AutoSize = true;
        topWarnPanel.Controls.Add(topWarn1);

        Label topWarn2 = UiUtil.Label("识别不到第10关幕首领会终止，助手不会自动滚动；地下城页会先切换再识别节点。", 8.5f, Theme.Text, FontStyle.Regular);
        topWarn2.Location = new Point(10, 27);
        topWarn2.AutoSize = true;
        topWarnPanel.Controls.Add(topWarn2);

        Label tip = UiUtil.Label(
            "独立手动：打开传送门并核对“折磨”难度；普通/污染默认第3→2→1章，未解锁回退，指定章节只试该章。\n" +
            "材料/金币：传送门最右紫色“地下城”页，材料→资源圣所、金币→黄金冶炼厂（点紫色圆球，固定单关卡、无章节）。\n" +
            "进入后每2秒空格；普通/污染看红球，材料/金币看蓝球（回普通关卡变灰），直到背包满或球消失且无“重新进入”。\n" +
            "进入失败或游戏失去前台焦点会停止；运行与主循环互斥排队；不跑自动合成方案。",
            9f, Theme.Sub, FontStyle.Regular);
        tip.Location = new Point(16, 100);
        tip.MaximumSize = new Size(950, 90);
        Controls.Add(tip);

        Label typeLabel = UiUtil.Label("灵魂石类型：", 9.5f, Theme.Text, FontStyle.Regular);
        typeLabel.Location = new Point(16, 188);
        typeLabel.AutoSize = true;
        Controls.Add(typeLabel);

        _typeCombo = new ComboBox();
        _typeCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _typeCombo.Location = new Point(108, 184);
        _typeCombo.Size = new Size(160, 28);
        _typeCombo.BackColor = Theme.Card;
        _typeCombo.ForeColor = Theme.Text;
        _typeCombo.Font = Theme.F(9.5f, FontStyle.Regular);
        _typeCombo.Items.Add("普通灵魂石");
        _typeCombo.Items.Add("污染灵魂石");
        _typeCombo.Items.Add("材料灵魂石");
        _typeCombo.Items.Add("金币灵魂石");
        int savedType = Array.IndexOf(SoulTypeValues, (AppSettings.I.SoulType ?? "normal").ToLowerInvariant());
        if (savedType < 0) savedType = 0;
        _typeCombo.SelectedIndex = savedType;
        _typeCombo.SelectedIndexChanged += delegate
        {
            AppSettings.I.SoulType = CurrentSoulType();
            AppSettings.Save(Application.StartupPath);
            Engine.Log("清灵魂石自动开箱：灵魂石类型 = " + _typeCombo.SelectedItem + "。");
            RefreshUi();
        };
        Controls.Add(_typeCombo);

        _chapterLabel = UiUtil.Label("首领章节：", 9.5f, Theme.Text, FontStyle.Regular);
        _chapterLabel.Location = new Point(288, 188);
        _chapterLabel.AutoSize = true;
        Controls.Add(_chapterLabel);

        _chapterCombo = new ComboBox();
        _chapterCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _chapterCombo.Location = new Point(380, 184);
        _chapterCombo.Size = new Size(190, 28);
        _chapterCombo.BackColor = Theme.Card;
        _chapterCombo.ForeColor = Theme.Text;
        _chapterCombo.Font = Theme.F(9.5f, FontStyle.Regular);
        _chapterCombo.Items.Add("默认（3→2→1）");
        _chapterCombo.Items.Add("第1章");
        _chapterCombo.Items.Add("第2章");
        _chapterCombo.Items.Add("第3章");
        int savedChapter = AppSettings.I.SoulChapter;
        if (savedChapter < 0 || savedChapter > 3) savedChapter = 0;
        _chapterCombo.SelectedIndex = savedChapter;
        _chapterCombo.SelectedIndexChanged += delegate
        {
            AppSettings.I.SoulChapter = Math.Max(0, _chapterCombo.SelectedIndex);
            AppSettings.Save(Application.StartupPath);
            Engine.Log("清灵魂石自动开箱：首领章节 = " + _chapterCombo.SelectedItem + "。");
        };
        Controls.Add(_chapterCombo);

        _chapterHint = UiUtil.Label("默认按第3章→第2章→第1章，未解锁就回退；指定章节后只打该章，不换章。", 8.5f, Theme.Sub, FontStyle.Regular);
        _chapterHint.Location = new Point(16, 218);
        _chapterHint.MaximumSize = new Size(950, 24);
        Controls.Add(_chapterHint);

        _chkStore = new CheckBox();
        _chkStore.Text = "开箱结束后自动清理（执行一次仓库存放）";
        _chkStore.AutoSize = true;
        _chkStore.Location = new Point(16, 250);
        _chkStore.BackColor = Theme.Bg;
        _chkStore.ForeColor = Theme.Text;
        _chkStore.Font = Theme.F(9.5f, FontStyle.Regular);
        _chkStore.Checked = AppSettings.I.SoulAfterFullStore;
        _chkStore.CheckedChanged += delegate
        {
            AppSettings.I.SoulAfterFullStore = _chkStore.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("清灵魂石自动开箱：开箱结束后自动清理（仓库存放） = " + (_chkStore.Checked ? "开" : "关") + "。");
        };
        Controls.Add(_chkStore);

        _chkProcess = new CheckBox();
        _chkProcess.Text = "剩余物品处理（勾选后在仓库存放之后执行）";
        _chkProcess.AutoSize = true;
        _chkProcess.Location = new Point(16, 280);
        _chkProcess.BackColor = Theme.Bg;
        _chkProcess.ForeColor = Theme.Text;
        _chkProcess.Font = Theme.F(9.5f, FontStyle.Regular);
        _chkProcess.Checked = AppSettings.I.SoulAfterFullProcess;
        _chkProcess.CheckedChanged += delegate
        {
            AppSettings.I.SoulAfterFullProcess = _chkProcess.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("清灵魂石自动开箱：剩余物品处理（存放后） = " + (_chkProcess.Checked ? "开" : "关") + "。");
        };
        Controls.Add(_chkProcess);

        Label note = UiUtil.Label("两个勾选相互独立；都不勾选时，开箱结束后流程直接结束，不执行存放/处理。", 8.5f, Theme.Sub, FontStyle.Regular);
        note.Location = new Point(16, 311);
        note.MaximumSize = new Size(950, 36);
        Controls.Add(note);

        _btnStart = new GoldBtn();
        _btnStart.Text = "▶ 开始清灵魂石开箱";
        _btnStart.Location = new Point(16, 346);
        _btnStart.Size = new Size(250, 38);
        _btnStart.Click += delegate
        {
            if (!SoulstoneAutoOpen.Start())
                Engine.Log("清灵魂石自动开箱：未能启动（已在运行中）。");
            RefreshUi();
        };
        Controls.Add(_btnStart);

        _btnStop = new GoldBtn();
        _btnStop.Text = "■ 停止流程";
        _btnStop.Location = new Point(276, 346);
        _btnStop.Size = new Size(180, 38);
        _btnStop.Click += delegate { SoulstoneAutoOpen.Stop(); RefreshUi(); };
        Controls.Add(_btnStop);

        _lblStatus = UiUtil.Label("未运行", 9.5f, Theme.Sub, FontStyle.Regular);
        _lblStatus.Location = new Point(16, 398);
        _lblStatus.MaximumSize = new Size(950, 40);
        Controls.Add(_lblStatus);

        Label rules = UiUtil.Label(
            "正常结束有两种：背包满并出现 INVEN FULL；或灵魂球消失（灵魂石耗尽；普通/污染看红球，材料/金币看蓝球）。\n" +
            "两种正常结束都会接上面的勾选：执行仓库存放，或存放后再执行剩余物品处理；都不勾选则直接停止。\n" +
            "普通灵魂石打各章幕首领；污染灵魂石打各章顶部的绿色污染首领；材料灵魂石进地下城“资源圣所”，金币灵魂石进“黄金冶炼厂”（点紫色圆球，固定单关卡、无章节）。\n" +
            "章节选择仅用于普通/污染：默认按第3→2→1章寻找并跳过未解锁/未开放首领；指定第1/2/3章后只打该章，失败即停止。\n" +
            "地下城战斗球为蓝色，回到普通关卡变灰；每轮结束球也会消失/变灰，助手只在没有“重新进入”提示且持续看不到对应球时才按耗尽结束。\n" +
            "进入失败或重新进入未成功时会停止，不会在原关卡继续空按空格。\n" +
            "按 F9 可中断流程各阶段；排队时点“停止流程”只取消清灵魂石，不会中止主循环。",
            8.5f, Theme.Sub, FontStyle.Regular);
        rules.Location = new Point(16, 444);
        rules.MaximumSize = new Size(950, 200);
        Controls.Add(rules);

        RefreshUi();
        _uiTimer = new System.Windows.Forms.Timer();
        _uiTimer.Interval = 500;
        _uiTimer.Tick += delegate { RefreshUi(); };
        _uiTimer.Start();
    }

    private string CurrentSoulType()
    {
        if (_typeCombo == null || _typeCombo.SelectedIndex < 0 || _typeCombo.SelectedIndex >= SoulTypeValues.Length)
            return "normal";
        return SoulTypeValues[_typeCombo.SelectedIndex];
    }

    private void RefreshUi()
    {
        bool running = SoulstoneAutoOpen.Running;
        bool dungeon = SoulstoneAutoOpen.IsDungeonType(CurrentSoulType());
        _btnStart.Enabled = !running;
        _btnStop.Enabled = running;
        _typeCombo.Enabled = !running;
        _chapterCombo.Enabled = !running && !dungeon;
        _chapterLabel.ForeColor = dungeon ? Theme.Sub : Theme.Text;
        _chapterHint.Text = dungeon
            ? "材料/金币灵魂石使用传送门最右侧紫色“地下城”页；地下城为固定单关卡，无章节可选。"
            : "默认按第3章→第2章→第1章，未解锁就回退；指定章节后只打该章，不换章。";
        string st = SoulstoneAutoOpen.GetStatusText();
        _lblStatus.Text = st;
        _lblStatus.ForeColor = st.Contains("最顶") ? Color.FromArgb(255, 173, 102) : Theme.Sub;
    }
}
