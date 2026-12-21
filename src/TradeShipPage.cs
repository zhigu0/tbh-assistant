using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

// 贸易船独立页面：贸易库页、选物品模式、启动/停止、状态与内部计时。
public sealed class TradeShipPage : UserControl
{
    private readonly List<GameTabButton> _tabs = new List<GameTabButton>();
    private ComboBox _modeCombo;
    private ReadableCheckBox _dlcCheck;
    private GoldBtn _btnStart, _btnStop;
    private Label _lblWarn, _lblStatus, _lblNext;
    private System.Windows.Forms.Timer _uiTimer;
    private bool _building, _loadingMode;

    private static readonly string[] ModeCodes = { "unlocked", "locked", "all" };
    private static readonly string[] ModeTexts = { "只拿未上锁", "只拿上锁（先解锁再右键）", "全都拿（已锁也先解锁）" };

    public TradeShipPage()
    {
        BackColor = Theme.Bg;
        Font = Theme.F(9.5f, FontStyle.Regular);
        ForeColor = Theme.Text;

        Label title = UiUtil.Label("贸易船", 13f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(16, 12);
        Controls.Add(title);

        Label desc = UiUtil.Label(
            "独立手动任务：只处理“装备 / 饰品 / 材料”里传奇(LEG)及以上品质的物品；圣物、圣物匣、污染物品不处理。\n" +
            "勾选“已购买贸易船DLC”后可启用额外5格（上排5格+下排4格，共9格）；不勾选为4格。有空位时先补空位，本轮填完后按最后上传那格的倒计时等待。\n" +
            "只扫描“贸易库”当前可见页，不滚动、不切页。可交易判断靠右键上船结果，不读取物品提示。\n" +
            "F9 不停止贸易船；F10 只停止贸易船，不影响主循环/清灵魂石。贸易船与主循环、清灵魂石互相排队。",
            8.5f, Theme.Sub, FontStyle.Regular);
        desc.Location = new Point(16, 44);
        desc.MaximumSize = new Size(950, 86);
        Controls.Add(desc);

        Label lpage = UiUtil.Label("贸易库页：", 9f, Theme.Text, FontStyle.Regular);
        lpage.Location = new Point(16, 128);
        Controls.Add(lpage);

        _lblWarn = UiUtil.Label("", 8.5f, Theme.Red, FontStyle.Bold);
        _lblWarn.Location = new Point(16, 168);
        _lblWarn.MaximumSize = new Size(950, 34);
        Controls.Add(_lblWarn);

        Label lmode = UiUtil.Label("物品选择：", 9f, Theme.Text, FontStyle.Regular);
        lmode.Location = new Point(16, 216);
        Controls.Add(lmode);

        _modeCombo = new ComboBox();
        _modeCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _modeCombo.Location = new Point(96, 208);
        _modeCombo.Size = new Size(238, 28);
        _modeCombo.BackColor = Theme.Card;
        _modeCombo.ForeColor = Theme.Text;
        _modeCombo.Font = Theme.F(9.5f, FontStyle.Regular);
        foreach (string m in ModeTexts) _modeCombo.Items.Add(m);
        _modeCombo.SelectedIndexChanged += delegate
        {
            if (_loadingMode) return;
            int idx = _modeCombo.SelectedIndex;
            if (idx < 0 || idx >= ModeCodes.Length) return;
            AppSettings.I.TradeItemMode = ModeCodes[idx];
            AppSettings.Save(Application.StartupPath);
            Engine.Log("贸易船：物品选择 = " + ModeTexts[idx] + "。");
        };
        Controls.Add(_modeCombo);

        Label fixedRule = UiUtil.Label("固定过滤：传奇及以上；仅装备/饰品/材料。", 8.5f, Theme.Sub, FontStyle.Regular);
        fixedRule.Location = new Point(352, 214);
        Controls.Add(fixedRule);

        _dlcCheck = new ReadableCheckBox();
        _dlcCheck.Text = "已购买贸易船DLC（+5格，共9格）";
        _dlcCheck.AutoSize = true;
        _dlcCheck.Location = new Point(620, 208);
        _dlcCheck.BackColor = Theme.Bg;
        _dlcCheck.ForeColor = Theme.Text;
        _dlcCheck.Font = Theme.F(9f, FontStyle.Regular);
        _dlcCheck.Checked = AppSettings.I.TradeShipDlcBought;
        _dlcCheck.CheckedChanged += delegate
        {
            if (_building) return;
            AppSettings.I.TradeShipDlcBought = _dlcCheck.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("贸易船：已购买贸易船DLC（+5格，共9格） = " + (_dlcCheck.Checked ? "是" : "否") + "。");
            RefreshUi();
        };
        Controls.Add(_dlcCheck);

        _btnStart = new GoldBtn();
        _btnStart.Text = "▶ 启动贸易船";
        _btnStart.Location = new Point(16, 254);
        _btnStart.Size = new Size(250, 38);
        _btnStart.Click += delegate
        {
            if (!TradeShipAuto.Start())
            {
                Engine.Log("贸易船：未能启动（" + TradeShipAuto.GetStatusText() + "）。");
                MessageBox.Show(this, TradeShipAuto.GetStatusText(), "贸易船", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            RefreshUi();
        };
        Controls.Add(_btnStart);

        _btnStop = new GoldBtn();
        _btnStop.Text = "■ 停止（也可按 F10）";
        _btnStop.Location = new Point(276, 254);
        _btnStop.Size = new Size(230, 38);
        _btnStop.Click += delegate { TradeShipAuto.Stop("手动停止"); RefreshUi(); };
        Controls.Add(_btnStop);

        _lblStatus = UiUtil.Label("未运行", 9.5f, Theme.Sub, FontStyle.Regular);
        _lblStatus.Location = new Point(16, 306);
        _lblStatus.MaximumSize = new Size(950, 40);
        Controls.Add(_lblStatus);

        _lblNext = UiUtil.Label("", 9.5f, Theme.Sub, FontStyle.Regular);
        _lblNext.Location = new Point(16, 348);
        _lblNext.MaximumSize = new Size(950, 30);
        Controls.Add(_lblNext);

        Label rules = UiUtil.Label(
            "说明：\n" +
            "· 只拿未上锁：跳过已锁物品；只拿上锁：先 Alt+左键解锁再右键；全都拿：已锁物品也先解锁。\n" +
            "· 有空位就先补空位；本轮填完后按最后上传那格的倒计时等待。仓库暂无物品但已有冷却时，按当前最新倒计时继续等待；只有既没有冷却、也没有可上传物品时才停止。\n" +
            "· 打勾后会立即占用一个格子并开始该格倒计时；等倒计时到点后关闭已完成箱子，再继续下一轮。\n" +
            "· 勾选“已购买贸易船DLC（+5格，共9格）”后启用上排第5格和下排4格；未勾选固定4格。\n" +
            "· 内部倒计时保存到 config.json；F10/手动停止只停自动流程并保留游戏内8小时冷却。重新启动或助手重开后，以游戏里读到的倒计时为准校正。",
            8.5f, Theme.Sub, FontStyle.Regular);
        rules.Location = new Point(16, 392);
        rules.MaximumSize = new Size(950, 150);
        Controls.Add(rules);

        _building = true;
        BuildPageTabs();
        _building = false;
        LoadMode();
        _uiTimer = new System.Windows.Forms.Timer();
        _uiTimer.Interval = 500;
        _uiTimer.Tick += delegate { RefreshUi(); };
        _uiTimer.Start();
        RefreshUi();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            _building = true;
            _dlcCheck.Checked = AppSettings.I.TradeShipDlcBought;
            BuildPageTabs();
            _building = false;
            LoadMode();
            RefreshUi();
        }
    }

    private int ActivePageIndex
    {
        get
        {
            int v = AppSettings.I.TradeLibraryPage;
            return v >= 1 && v <= AppSettings.I.PageCount ? v - 1 : -1;
        }
    }

    private void BuildPageTabs()
    {
        foreach (GameTabButton old in _tabs)
        {
            Controls.Remove(old);
            old.Dispose();
        }
        _tabs.Clear();
        int count = AppSettings.I.PageCount;
        if (count < 1) count = 1;
        for (int i = 0; i < count; i++)
        {
            GameTabButton tab = new GameTabButton();
            tab.Text = (i + 1).ToString();
            tab.Tag = i;
            tab.AccessibleName = "贸易库第" + (i + 1) + "页";
            tab.Location = new Point(96 + i * 50, 120);
            tab.Size = new Size(46, 30);
            tab.Active = (i == ActivePageIndex);
            GameTabButton captured = tab;
            tab.Click += delegate { OnTradePageTabClick(captured); };
            _tabs.Add(tab);
            Controls.Add(tab);
        }
    }

    private void OnTradePageTabClick(GameTabButton tab)
    {
        if (_building || TradeShipAuto.Running || tab == null) return;
        int idx = tab.Tag is int ? (int)tab.Tag : -1;
        if (idx < 0 || idx >= AppSettings.I.PageCount) return;
        AppSettings.I.TradeLibraryPage = idx + 1;
        AppSettings.Save(Application.StartupPath);
        Engine.Log("贸易船：贸易库页 = 第" + (idx + 1) + "页。");
        _building = true;
        BuildPageTabs();
        _building = false;
        RefreshUi();
    }

    private void LoadMode()
    {
        _loadingMode = true;
        try
        {
            int idx = 0;
            for (int i = 0; i < ModeCodes.Length; i++)
                if (ModeCodes[i] == AppSettings.I.TradeItemMode) { idx = i; break; }
            _modeCombo.SelectedIndex = idx;
        }
        finally { _loadingMode = false; }
    }

    private void RefreshUi()
    {
        if (_btnStart == null) return;
        bool running = TradeShipAuto.Running;
        int pc = AppSettings.I.PageCount;
        bool pageOk = AppSettings.I.TradeLibraryPage >= 1 && AppSettings.I.TradeLibraryPage <= pc;
        _btnStart.Enabled = !running && pageOk;
        _btnStop.Enabled = running;
        foreach (GameTabButton tab in _tabs) tab.Enabled = !running;
        _modeCombo.Enabled = !running;
        _dlcCheck.Enabled = !running;
        if (!pageOk)
            _lblWarn.Text = "当前贸易库第" + AppSettings.I.TradeLibraryPage + "页不可用（未勾选仓库DLC时仅1~4页）；请改选页面或勾选仓库DLC。";
        else
            _lblWarn.Text = "";
        string st = TradeShipAuto.GetStatusText();
        _lblStatus.Text = st;
        _lblStatus.ForeColor = st.StartsWith("已停止") || st.StartsWith("未启动")
            ? Color.FromArgb(255, 173, 102) : Theme.Sub;
        _lblNext.Text = TradeShipAuto.GetNextCheckText();
    }
}
