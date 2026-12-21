using System;
using System.Drawing;
using System.Windows.Forms;

// 闪耀裂隙检测页面：独立检测 + 可选纳入主循环最后一步。
public sealed class RiftPage : UserControl
{
    private CheckBox _chkInclude;
    private CheckBox _chkLostProtect;
    private NumericUpDown _numDuration;
    private GoldBtn _btnStart;
    private GoldBtn _btnStop;
    private GoldBtn _btnOnce;
    private Label _lblStatus;
    private System.Windows.Forms.Timer _uiTimer;

    public RiftPage()
    {
        BackColor = Theme.Bg;
        Font = Theme.F(9.5f, FontStyle.Regular);
        ForeColor = Theme.Text;

        Label title = UiUtil.Label("闪耀裂隙检测", 13f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(16, 12);
        Controls.Add(title);

        Label tip = UiUtil.Label("闪耀裂隙入口出现在战斗画面左下角：亮青色漩涡 + 金色闪电。检测到入口后点击一次，并确认闪电消失。\n存储上限随天赋增加（最高 6 次）；不读取具体次数，也不需要等上限；出现就点击消耗。", 9f, Theme.Sub, FontStyle.Regular);
        tip.Location = new Point(16, 46);
        tip.MaximumSize = new Size(950, 52);
        Controls.Add(tip);

        _chkInclude = new CheckBox();
        _chkInclude.Text = "纳入主循环（勾选后主循环每轮最后一步只检测一次并点击；不勾选则仅独立运行）";
        _chkInclude.AutoSize = true;
        _chkInclude.Location = new Point(16, 118);
        _chkInclude.BackColor = Theme.Bg;
        _chkInclude.ForeColor = Theme.Text;
        _chkInclude.Font = Theme.F(9.5f, FontStyle.Regular);
        _chkInclude.Checked = AppSettings.I.RiftInMainLoop;
        _chkInclude.CheckedChanged += delegate
        {
            AppSettings.I.RiftInMainLoop = _chkInclude.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("裂隙检测：纳入主循环 = " + (_chkInclude.Checked ? "开" : "关") + "。");
        };
        Controls.Add(_chkInclude);

        _chkLostProtect = new CheckBox();
        _chkLostProtect.Text = "裂隙装备饰品保护";
        _chkLostProtect.AutoSize = true;
        _chkLostProtect.Location = new Point(16, 148);
        _chkLostProtect.BackColor = Theme.Bg;
        _chkLostProtect.ForeColor = Theme.Text;
        _chkLostProtect.Font = Theme.F(9.5f, FontStyle.Regular);
        _chkLostProtect.Checked = AppSettings.I.RiftLostProtection;
        _chkLostProtect.CheckedChanged += delegate
        {
            AppSettings.I.RiftLostProtection = _chkLostProtect.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("裂隙检测：裂隙装备饰品保护 = " + (_chkLostProtect.Checked ? "开" : "关") + "。");
        };
        Controls.Add(_chkLostProtect);
        Label lostNote = UiUtil.Label("仓库存放时，识别到失落的装备/饰品先上锁，再按原装备-品质规则存入对应仓库页。", 8.5f, Theme.Sub, FontStyle.Regular);
        lostNote.Location = new Point(200, 152);
        lostNote.MaximumSize = new Size(740, 36);
        Controls.Add(lostNote);

        Label ld = UiUtil.Label("独立检测时长（分钟）：", 9f, Theme.Text, FontStyle.Regular);
        ld.Location = new Point(16, 192);
        Controls.Add(ld);
        _numDuration = new NumericUpDown();
        _numDuration.Minimum = 1;
        _numDuration.Maximum = 1440;
        _numDuration.Value = Math.Max(1, Math.Min(1440, AppSettings.I.RiftDurationMinutes));
        _numDuration.Location = new Point(180, 188);
        _numDuration.Size = new Size(70, 26);
        _numDuration.BackColor = Theme.Card;
        _numDuration.ForeColor = Theme.Text;
        _numDuration.ValueChanged += delegate
        {
            AppSettings.I.RiftDurationMinutes = (int)_numDuration.Value;
            AppSettings.Save(Application.StartupPath);
        };
        Controls.Add(_numDuration);
        Label ldNote = UiUtil.Label("仅独立检测使用；纳入主循环时每轮只检查一次，不等待这个时长。", 8.5f, Theme.Sub, FontStyle.Regular);
        ldNote.Location = new Point(266, 192);
        ldNote.MaximumSize = new Size(700, 36);
        Controls.Add(ldNote);

        _btnStart = new GoldBtn();
        _btnStart.Text = "▶ 开始独立检测";
        _btnStart.Location = new Point(16, 232);
        _btnStart.Size = new Size(200, 38);
        _btnStart.Click += delegate
        {
            int mins = Math.Max(1, (int)_numDuration.Value);
            AppSettings.I.RiftDurationMinutes = mins;
            AppSettings.Save(Application.StartupPath);
            RiftDetector.StartIndependent(mins);
        };
        Controls.Add(_btnStart);

        _btnStop = new GoldBtn();
        _btnStop.Text = "■ 停止独立检测";
        _btnStop.Location = new Point(226, 232);
        _btnStop.Size = new Size(180, 38);
        _btnStop.Click += delegate { RiftDetector.StopIndependent(); };
        Controls.Add(_btnStop);

        _btnOnce = new GoldBtn();
        _btnOnce.Text = "立即检测一次（有就点）";
        _btnOnce.Location = new Point(416, 232);
        _btnOnce.Size = new Size(200, 38);
        _btnOnce.Click += delegate
        {
            Engine.ResetStop();
            Engine.ClearHardStop();
            if (!RiftDetector.QueueImmediate("立即检测按钮"))
                Engine.Log("裂隙检测：立即检测上一次尚未结束，已忽略。");
        };
        Controls.Add(_btnOnce);

        _lblStatus = UiUtil.Label("独立检测：未运行", 9.5f, Theme.Sub, FontStyle.Regular);
        _lblStatus.Location = new Point(16, 284);
        Controls.Add(_lblStatus);

        Label rules = UiUtil.Label("独立检测会按上面设定的时长持续检测，到时间自动停止；主循环正在运行时，独立检测暂停等待，等主循环结束后再继续（勾选“纳入主循环”时由主循环每轮最后一步检查一次）。\n独立检测时请保持游戏画面可见，不要被其他窗口完全遮住；发现裂隙后助手会临时聚焦游戏并点击。按 F9 可停止独立检测。", 8.5f, Theme.Sub, FontStyle.Regular);
        rules.Location = new Point(16, 326);
        rules.MaximumSize = new Size(950, 76);
        Controls.Add(rules);

        _uiTimer = new System.Windows.Forms.Timer();
        _uiTimer.Interval = 500;
        _uiTimer.Tick += delegate { RefreshUi(); };
        _uiTimer.Start();
    }

    private void RefreshUi()
    {
        bool running = RiftDetector.IndependentRunning;
        _btnStart.Enabled = !running && !RiftDetector.ImmediateRunning;
        _btnStop.Enabled = running;
        _numDuration.Enabled = !running;
        _lblStatus.Text = RiftDetector.GetStatusText();
        if (RiftDetector.ImmediateRunning) _lblStatus.Text = "立即检测一次：执行中…";
        _btnOnce.Enabled = !running && !RiftDetector.ImmediateRunning && !MainForm.MainLoopActiveNow;
    }
}
