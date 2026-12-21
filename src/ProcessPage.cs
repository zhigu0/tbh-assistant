using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;

// 剩余物品处理（功能三）：装备、饰品、材料、圣物匣、圣物可分别设置不同处理方式
// 1.4.0：炼金术/腐蚀为主使用新版连续模式，品质由游戏内齿轮设置控制；旧版逐件品质模式在设置页保留。
public sealed class ProcessPage : UserControl
{
    private const int CardW = 185;
    private ComboBox _gearMode, _accMode, _matMode, _relqMode, _relicMode;
    private ComboBox _gearTier, _accTier, _matTier, _relqTier, _relicTier;
    private Label[] _gearHints = new Label[2], _accHints = new Label[2], _matHints = new Label[2];
    private Label[] _relqHints = new Label[2], _relicHints = new Label[2];
    private bool _loading;
    private CheckBox _afterStore;
    private GoldBtn _runNow;
    private Label _runState;
    private volatile bool _runBusy;

    public ProcessPage()
    {
        BackColor = Theme.Bg;
        Font = Theme.F(9.5f, FontStyle.Regular);
        ForeColor = Theme.Text;

        Label title = UiUtil.Label("剩余物品处理（魔方）", 13f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(16, 12);
        Controls.Add(title);

        Label tip = UiUtil.Label("只处理背包物品：先确认公文包为只背包，助手不会使用仓库里的物品。装备/饰品/材料/圣物匣/圣物可分别设置处理方式；每类处理前会通过小三角切换游戏类别。合成等级段仅装备/饰品使用，材料/圣物匣/圣物没有等级段。炼金术/腐蚀使用连续模式，品质由游戏内齿轮设置控制。旧版逐件品质模式已保留在设置页。", 8.5f, Theme.Sub, FontStyle.Regular);
        tip.Location = new Point(16, 44);
        tip.MaximumSize = new Size(950, 44);
        Controls.Add(tip);

        BuildCard(16, "装备", AppSettings.I.GearProcess, true, out _gearMode, out _gearTier, out _gearHints);
        BuildCard(208, "饰品", AppSettings.I.AccProcess, true, out _accMode, out _accTier, out _accHints);
        BuildCard(400, "材料", AppSettings.I.MaterialProcess, false, out _matMode, out _matTier, out _matHints);
        BuildCard(592, "圣物匣", AppSettings.I.ReliquaryProcess, false, out _relqMode, out _relqTier, out _relqHints);
        BuildCard(784, "圣物", AppSettings.I.RelicProcess, false, out _relicMode, out _relicTier, out _relicHints);

        Label foot = UiUtil.Label("说明：装备/饰品可选择合成等级段；材料/圣物匣/圣物没有等级段。助手按装备→饰品→材料→圣物匣→圣物顺序分别处理，处理前通过小三角选择对应类别并复核选中状态。新版合成/炼金/腐蚀按连续模式执行，助手只确认公文包、等级锁、执行和结果弹窗。旧版逐件品质处理可在“设置”页启用。", 8.5f, Theme.Sub, FontStyle.Regular);
        foot.Location = new Point(16, 462);
        foot.MaximumSize = new Size(950, 40);
        Controls.Add(foot);

        _afterStore = new CheckBox();
        _afterStore.Text = "仓库存放后自动处理背包中剩余物品";
        _afterStore.Location = new Point(16, 516);
        _afterStore.AutoSize = true;
        _afterStore.ForeColor = Theme.Text;
        _afterStore.BackColor = Color.Transparent;
        _afterStore.Checked = AppSettings.I.ProcessAfterStore;
        _afterStore.CheckedChanged += delegate
        {
            AppSettings.I.ProcessAfterStore = _afterStore.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("剩余物品处理：仓库存放后自动处理 = " + (_afterStore.Checked ? "开" : "关") + "。");
        };
        Controls.Add(_afterStore);

        _runNow = new GoldBtn();
        _runNow.Text = "立即运行一次（剩余物品处理）";
        _runNow.Location = new Point(16, 556);
        _runNow.Size = new Size(230, 38);
        _runNow.Click += delegate { RunProcessNow(); };
        Controls.Add(_runNow);

        _runState = UiUtil.Label("处理：未运行", 9f, Theme.Sub, FontStyle.Regular);
        _runState.Location = new Point(260, 566);
        Controls.Add(_runState);

        Label tipRun = UiUtil.Label("按 F9 停止。新版合成/炼金术/腐蚀不读取背包品质，直接使用游戏内齿轮自动填充设置；助手先确认只背包，切到对应类别，切连续后点执行，并处理警告/结果/无材料提示。装备、饰品、材料、圣物匣、圣物会按各自处理方式依次执行。", 8.5f, Theme.Sub, FontStyle.Regular);
        tipRun.Location = new Point(16, 608);
        tipRun.MaximumSize = new Size(930, 40);
        Controls.Add(tipRun);

        LoadUI();
    }

    private void BuildCard(int x, string name, ProcessRule rule, bool hasTier, out ComboBox mode, out ComboBox tier, out Label[] hints)
    {
        Panel card = new Panel();
        card.Location = new Point(x, 92);
        card.Size = new Size(CardW, 350);
        card.BackColor = Theme.PanelBg;
        Controls.Add(card);

        Label t = UiUtil.Label(name, 11f, Theme.Gold, FontStyle.Bold);
        t.Location = new Point(12, 8);
        card.Controls.Add(t);

        Label lm = UiUtil.Label("处理方式", 8.5f, Theme.Sub, FontStyle.Regular);
        lm.Location = new Point(12, 44);
        card.Controls.Add(lm);

        mode = new ComboBox();
        mode.DropDownStyle = ComboBoxStyle.DropDownList;
        mode.FlatStyle = FlatStyle.Flat;
        mode.BackColor = Theme.Card;
        mode.ForeColor = Theme.Text;
        mode.Location = new Point(12, 66);
        mode.Size = new Size(CardW - 24, 26);
        mode.Items.AddRange(new object[] { "不处理", "合成", "炼金术", "腐蚀" });
        mode.SelectedIndexChanged += delegate { OnChanged(); };
        card.Controls.Add(mode);

        tier = null;
        if (hasTier)
        {
            Label lt = UiUtil.Label("合成等级段（仅合成用）", 8.5f, Theme.Sub, FontStyle.Regular);
            lt.Location = new Point(12, 106);
            card.Controls.Add(lt);

            tier = new ComboBox();
            tier.DropDownStyle = ComboBoxStyle.DropDownList;
            tier.FlatStyle = FlatStyle.Flat;
            tier.BackColor = Theme.Card;
            tier.ForeColor = Theme.Text;
            tier.Location = new Point(12, 128);
            tier.Size = new Size(CardW - 24, 26);
            foreach (string s in AppData.TierNames) tier.Items.Add(s);
            tier.SelectedIndexChanged += delegate { OnChanged(); };
            card.Controls.Add(tier);

            Label tierNote = UiUtil.Label("注：游戏新版连续合成等级段不适用，游戏内会自行更改。", 8f, Theme.Sub, FontStyle.Regular);
            tierNote.Location = new Point(12, 158);
            tierNote.MaximumSize = new Size(CardW - 24, 34);
            card.Controls.Add(tierNote);
        }

        hints = new Label[2];
        hints[0] = UiUtil.Label("", 8.5f, Theme.Sub, FontStyle.Regular);
        hints[0].Location = new Point(12, hasTier ? 196 : 110);
        hints[0].MaximumSize = new Size(CardW - 24, 60);
        card.Controls.Add(hints[0]);
        hints[1] = UiUtil.Label("如公文包为包含仓库，助手会尝试切回只背包；无法确认时会中止。", 8f, Theme.Sub, FontStyle.Regular);
        hints[1].Location = new Point(12, hasTier ? 258 : 190);
        hints[1].MaximumSize = new Size(CardW - 24, 60);
        card.Controls.Add(hints[1]);
    }

    private void LoadUI()
    {
        _loading = true;
        LoadCard(AppSettings.I.GearProcess, _gearMode, _gearTier);
        LoadCard(AppSettings.I.AccProcess, _accMode, _accTier);
        LoadCard(AppSettings.I.MaterialProcess, _matMode, null);
        LoadCard(AppSettings.I.ReliquaryProcess, _relqMode, null);
        LoadCard(AppSettings.I.RelicProcess, _relicMode, null);
        _loading = false;
        UpdateEnabled();
    }

    private void LoadCard(ProcessRule r, ComboBox mode, ComboBox tier)
    {
        int mi = 0;
        if (r.Mode == "合成") mi = 1; else if (r.Mode == "炼金术") mi = 2; else if (r.Mode == "腐蚀") mi = 3;
        mode.SelectedIndex = mi;
        if (tier != null) tier.SelectedIndex = Math.Max(0, Math.Min(8, r.Tier - 1));
    }

    private void OnChanged()
    {
        if (_loading) return;
        SaveCard(AppSettings.I.GearProcess, _gearMode, _gearTier);
        SaveCard(AppSettings.I.AccProcess, _accMode, _accTier);
        SaveCard(AppSettings.I.MaterialProcess, _matMode, null);
        SaveCard(AppSettings.I.ReliquaryProcess, _relqMode, null);
        SaveCard(AppSettings.I.RelicProcess, _relicMode, null);
        AppSettings.Save(Application.StartupPath);
        UpdateEnabled();
    }

    private void SaveCard(ProcessRule r, ComboBox mode, ComboBox tier)
    {
        r.Mode = mode.SelectedIndex <= 0 ? "" : (string)mode.SelectedItem;
        if (tier != null) r.Tier = Math.Max(1, tier.SelectedIndex + 1);
    }

    private void UpdateEnabled()
    {
        SetCardEnabled(_gearMode, _gearTier, 0);
        SetCardEnabled(_accMode, _accTier, 1);
        SetCardEnabled(_matMode, null, 2);
        SetCardEnabled(_relqMode, null, 3);
        SetCardEnabled(_relicMode, null, 4);
    }

    private void SetCardEnabled(ComboBox mode, ComboBox tier, int card)
    {
        string m = mode.SelectedIndex <= 0 ? "" : (string)mode.SelectedItem;
        if (tier != null) tier.Enabled = (m == "合成");
        Label[] hs = card == 0 ? _gearHints : (card == 1 ? _accHints : (card == 2 ? _matHints : (card == 3 ? _relqHints : _relicHints)));
        Label hint = hs[0];
        if (m == "") hint.Text = card == 1 ? "不处理此类别；仓库存放仍会按第3页饰品品质规则存放符合品质的饰品，不符合的留在背包。" : "不处理此类别；仓库存放设置仍会按页规则处理。";
        else if (tier == null) hint.Text = "没有等级段；" + m + " 使用游戏内连续合成/炼金/腐蚀流程，处理前会自动切换到对应类别。";
        else if (m == "合成") hint.Text = "新版连续合成由游戏内齿轮设置自动处理，助手切连续并执行；不再按9格单次流程。";
        else hint.Text = m + "：新版连续模式使用游戏内齿轮品质设置自动处理；每类分别执行。旧版逐件品质模式在设置页启用。";
    }

    private void RunProcessNow()
    {
        if (_runBusy) return;
        Engine.ResetStop();
        Engine.ClearHardStop();
        _runBusy = true;
        if (_runState != null) _runState.Text = "处理：执行中…（F9 停止）";
        ThreadPool.QueueUserWorkItem(delegate
        {
            string res = "none";
            try { res = Processor.RunConfiguredDestroy(); }
            catch (Exception ex) { Engine.Log("剩余物品处理异常: " + ex.Message); res = "err: " + ex.Message; }
            finally { _runBusy = false; }
            if (MainForm.Instance != null) MainForm.Instance.Log("剩余物品处理（手动）：" + res + "；" + Processor.LastDiag);
            try { BeginInvoke(new Action(delegate { if (_runState != null) _runState.Text = "处理：上次结果 " + res + "（" + DateTime.Now.ToString("HH:mm:ss") + "）"; })); } catch { }
        });
    }

}
