using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.IO;
using System.Text;

public sealed class MainForm : Form
{
    private Panel _content;
    private readonly List<GoldBtn> _nav = new List<GoldBtn>();
    private readonly List<Control> _pages = new List<Control>();
    private CalculatorPage _calc;
    private Label _statusBar;
    private GoldBtn _btnDetectResolution;
    private Label _lblResolutionHint;
    private volatile bool _resolutionCheckBusy;
    public static MainForm Instance;
    public TextBox LogBox;

    public MainForm()
    {
        Instance = this;
        GlobalStopKey.Start();
        Text = "TBH 游戏助手";
        ClientSize = new Size(1160, 760);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimumSize = new Size(760, 520);
        AutoScroll = true;
        AutoScrollMinSize = new Size(1160, 760);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.F(9.5f, FontStyle.Regular);

        // 顶部标题
        Panel top = new Panel();
        top.Location = new Point(0, 0);
        top.Size = new Size(1160, 54);
        top.BackColor = Color.FromArgb(46, 36, 18);
        Controls.Add(top);
        Label title = UiUtil.Label("TBH 游戏助手", 16f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(18, 8);
        top.Controls.Add(title);
        Label sub = UiUtil.Label("Task Bar Hero · 识图 + 鼠键模拟 · 不修改游戏文件/存档/内存", 8.5f, Theme.Sub, FontStyle.Regular);
        sub.Location = new Point(20, 34);
        top.Controls.Add(sub);
        Label author = UiUtil.Label("作者：弥子吃大鱼", 10f, Theme.Sub, FontStyle.Regular);
        author.Location = new Point(top.Width - author.PreferredWidth - 24, (top.Height - author.PreferredHeight) / 2);
        author.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        top.Controls.Add(author);

        // 左侧导航
        Panel nav = new Panel();
        nav.Location = new Point(0, 54);
        nav.Size = new Size(150, 706);
        nav.BackColor = Color.FromArgb(26, 22, 15);
        Controls.Add(nav);

        string[] names = { "运行 / 自动开箱", "仓库存放设置", "剩余物品处理", "合成计算器", "自动合成方案", "物品图鉴", "设置", "日志", "裂隙检测", "清灵魂石", "贸易船", "自动制作" };
        // 导航显示顺序与页面内部编号分离：页面内容仍按下标0..11保持不变，只调整左侧按钮的位置。
        // 设置(6)、日志(7)固定到最底部；其余10个功能页放上面。下方页面顺序沿用原页面编号。
        int[] navOrder = { 0, 1, 2, 3, 4, 5, 8, 9, 10, 11, 6, 7 };
        int bottomCount = 2;
        int topCount = navOrder.Length - bottomCount;
        int[] slotOfPage = new int[names.Length];
        for (int slot = 0; slot < navOrder.Length; slot++)
            slotOfPage[navOrder[slot]] = slot;
        for (int i = 0; i < names.Length; i++)
        {
            int slot = slotOfPage[i];
            int y;
            if (slot < topCount)
            {
                y = 12 + slot * 46;
            }
            else
            {
                // 最底部两个按钮对齐导航面板底部，和上方功能页组之间留出间隔。
                y = nav.Height - 12 - 38 - (navOrder.Length - 1 - slot) * 46;
            }
            GoldBtn b = new GoldBtn();
            b.Text = names[i];
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.Location = new Point(10, y);
            b.Size = new Size(130, 38);
            b.Font = Theme.F(9.5f, FontStyle.Bold);
            b.TabIndex = slot;
            int idx = i;
            b.Click += delegate { ShowPage(idx); };
            nav.Controls.Add(b);
            _nav.Add(b);
        }

        // 内容区
        _content = new Panel();
        _content.Location = new Point(150, 54);
        _content.Size = new Size(1010, 680);
        _content.BackColor = Theme.Bg;
        Controls.Add(_content);

        // 底部状态栏
        _statusBar = new Label();
        _statusBar.Location = new Point(160, 737);
        _statusBar.Size = new Size(990, 18);
        _statusBar.ForeColor = Theme.Sub;
        _statusBar.BackColor = Theme.Bg;
        _statusBar.Font = Theme.F(8.5f, FontStyle.Regular);
        _statusBar.Text = "就绪";
        Controls.Add(_statusBar);

        // 页面
        _pages.Add(BuildRunPage());
        _pages.Add(new StashPage());
        _pages.Add(new ProcessPage());
        _calc = new CalculatorPage();
        _calc.Dock = DockStyle.Fill;
        _pages.Add(_calc);
        _pages.Add(BuildAutoSynthPage());
        _pages.Add(new EncyclopediaPage());
        _pages.Add(BuildSettingsPage());
        _pages.Add(BuildLogPage());
        _pages.Add(new RiftPage());
        _pages.Add(new SoulstonePage());
        _pages.Add(new TradeShipPage());
        _pages.Add(new AutoCraftPage());

        foreach (Control p in _pages)
        {
            p.Dock = DockStyle.Fill;
            p.Visible = false;
            _content.Controls.Add(p);
        }

        _calc.PlansChanged += delegate { RefreshAutoSynthPage(); };
        _calc.ReloadPlans();
        RefreshAutoSynthPage();
        ShowPage(3);

        ApplyInitialWindowSize();
        HandleCreated += delegate { ApplyMaximumWindowSize(); };
        Shown += delegate { ClampWindowToWorkingArea(); };
        FormClosing += delegate
        {
            if (_skipSaveOnClose) return;
            RememberWindowState();
            PlanStore.Save();
            AutoCraftPlanStore.Save();
        };
        StartCmdWatcher();
        // 上次退出时贸易船若处于运行状态，自动恢复；首次检查以游戏倒计时为准校正。
        TradeShipAuto.ResumeIfNeeded();
    }

    // 主窗口尺寸：页面内部按 1160×760 固定布局。
    // 窗口允许缩小（内部用 AutoScroll 滚动），但最大不超过设计尺寸；否则拉大后右侧/下方只会出现空白。
    private void ApplyInitialWindowSize()
    {
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        int w = AppSettings.I.WindowWidth;
        int h = AppSettings.I.WindowHeight;
        if (w < 760) w = 1160;
        if (h < 520) h = 760;
        // 初始留出标题栏/边框余量，精确尺寸可在启动后用“适配当前屏幕”调整。
        int maxW = Math.Min(1160, Math.Max(760, wa.Width - 48));
        int maxH = Math.Min(760, Math.Max(520, wa.Height - 96));
        w = Math.Min(w, maxW);
        h = Math.Min(h, maxH);
        ClientSize = new Size(w, h);
        AppSettings.I.WindowMaximized = false;
        ApplyMaximumWindowSize();
    }

    private void ApplyMaximumWindowSize()
    {
        // MaximumSize 是含标题栏/边框的总尺寸；按当前 DPI/边框换算成设计客户区上限。
        MaximumSize = SizeFromClientSize(new Size(1160, 760));
    }

    private void ClampWindowToWorkingArea()
    {
        if (WindowState != FormWindowState.Normal) return;
        Rectangle wa = Screen.FromControl(this).WorkingArea;
        if (Width > wa.Width) Width = wa.Width;
        if (Height > wa.Height) Height = wa.Height;
        if (Left < wa.Left) Left = wa.Left;
        if (Top < wa.Top) Top = wa.Top;
        if (Right > wa.Right) Left = Math.Max(wa.Left, wa.Right - Width);
        if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
    }

    private void SetWindowClientSize(int w, int h)
    {
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        Rectangle wa = Screen.FromControl(this).WorkingArea;
        int ncW = Width - ClientSize.Width;
        int ncH = Height - ClientSize.Height;
        int maxW = Math.Min(1160, Math.Max(760, wa.Width - ncW - 8));
        int maxH = Math.Min(760, Math.Max(520, wa.Height - ncH - 8));
        w = Math.Min(Math.Max(w, 760), maxW);
        h = Math.Min(Math.Max(h, 520), maxH);
        ClientSize = new Size(w, h);
        Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
        Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
        AppSettings.I.WindowWidth = w;
        AppSettings.I.WindowHeight = h;
        AppSettings.I.WindowMaximized = false;
        AppSettings.Save(Application.StartupPath);
    }

    private void FitWindowToScreen()
    {
        SetWindowClientSize(int.MaxValue, int.MaxValue);
    }

    private void ResetWindowSize()
    {
        SetWindowClientSize(1160, 760);
    }

    private void RememberWindowState()
    {
        if (WindowState == FormWindowState.Maximized)
        {
            AppSettings.I.WindowMaximized = true;
        }
        else if (WindowState == FormWindowState.Normal)
        {
            AppSettings.I.WindowMaximized = false;
            AppSettings.I.WindowWidth = ClientSize.Width;
            AppSettings.I.WindowHeight = ClientSize.Height;
        }
        AppSettings.Save(Application.StartupPath);
    }

    public void SetStatus(string s)
    {
        if (_statusBar != null) _statusBar.Text = s;
    }

    private void ShowPage(int idx)
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].Visible = (i == idx);
            _nav[Math.Min(i, _nav.Count - 1)].Toggled = (i == idx);
            _nav[Math.Min(i, _nav.Count - 1)].Invalidate();
        }
        if (idx == 4) RefreshAutoSynthPage();
    }

    // ---------------- 占位页面（自动化后续接入） ----------------
    private CheckBox _chkChestDetect, _chkDlcBought, _chkDlcStore, _chkStoreInLoop;
    private NumericUpDown _numInterval;
    private GoldBtn _btnRunToggle;
    private Label _lblNext;
    private System.Windows.Forms.Timer _runTimer;
    private volatile bool _running;
    private DateTime _nextRun = DateTime.MinValue;
    private volatile bool _busy;
    private bool _skipSaveOnClose;
    private bool _waitingForSoul;
    private bool _waitingForTrade;
    private bool _waitingForCraft;

    // 独立裂隙检测等后台任务用：主循环自动循环开着，或正执行一轮时，都算主循环活动。
    public static bool MainLoopActiveNow
    {
        get
        {
            MainForm f = Instance;
            return f != null && (f._running || f._busy);
        }
    }

    // 主循环“这一轮是否正在执行”。自动循环开着但只在倒计时时不算忙。
    // 清灵魂石启动时用 MainLoopActiveNow 判断：自动循环开着也算主循环在跑，需要排队。
    public static bool MainLoopBusyNow
    {
        get
        {
            MainForm f = Instance;
            return f != null && f._busy;
        }
    }

    private Panel BuildRunPage()
    {
        Panel p = new Panel();
        p.BackColor = Theme.Bg;

        Label l = UiUtil.Label("自动开箱 / DLC 材料仓自动存", 13f, Theme.Gold, FontStyle.Bold);
        l.Location = new Point(16, 14);
        p.Controls.Add(l);

        Label tip = UiUtil.Label("运行时会临时把游戏切到前台几秒（真实鼠键），结束后切回原窗口并恢复光标。", 9f, Theme.Sub, FontStyle.Regular);
        tip.Location = new Point(16, 50);
        p.Controls.Add(tip);

        Label chestMode = UiUtil.Label("开箱方式：主循环每轮直接按空格开箱（不检测宝箱；旧检测已移至「设置」）。", 9.5f, Theme.Sub, FontStyle.Regular);
        chestMode.Location = new Point(16, 96);
        p.Controls.Add(chestMode);

        Label li = UiUtil.Label("主循环间隔（分钟）：", 10f, Theme.Text, FontStyle.Regular);
        li.Location = new Point(44, 134);
        p.Controls.Add(li);
        _numInterval = new NumericUpDown();
        _numInterval.Minimum = 1; _numInterval.Maximum = 720;
        _numInterval.Value = Math.Max(1, Math.Min(720, AppSettings.I.IntervalMinutes));
        _numInterval.Location = new Point(190, 131);
        _numInterval.Size = new Size(70, 26);
        _numInterval.BackColor = Theme.Card;
        _numInterval.ForeColor = Theme.Text;
        _numInterval.ValueChanged += delegate { AppSettings.I.IntervalMinutes = (int)_numInterval.Value; AppSettings.Save(Application.StartupPath); };
        p.Controls.Add(_numInterval);

        Label ld = UiUtil.Label("（每隔这个分钟数运行一轮主循环；每轮直接按空格开箱）", 8.5f, Theme.Sub, FontStyle.Regular);
        ld.Location = new Point(272, 136);
        p.Controls.Add(ld);

        _chkDlcBought = MakeCheck("已购买 DLC 材料仓库（使用材料自动存前必须勾选）", 16, 176);
        _chkDlcBought.Checked = AppSettings.I.DlcBought;
        _chkDlcBought.CheckedChanged += delegate
        {
            AppSettings.I.DlcBought = _chkDlcBought.Checked;
            AppSettings.Save(Application.StartupPath);
            _chkDlcStore.Enabled = _chkDlcBought.Checked;
            if (!_chkDlcBought.Checked) { _chkDlcStore.Checked = false; }
        };
        p.Controls.Add(_chkDlcBought);

        _chkDlcStore = MakeCheck("开箱后自动把材料存入 DLC 材料页（点击仓库→绿色材料页→仓库<背包）", 44, 214);
        _chkDlcStore.Checked = AppSettings.I.DlcMaterialAutoStore;
        _chkDlcStore.Enabled = AppSettings.I.DlcBought;
        _chkDlcStore.CheckedChanged += delegate { AppSettings.I.DlcMaterialAutoStore = _chkDlcStore.Checked; AppSettings.Save(Application.StartupPath); };
        p.Controls.Add(_chkDlcStore);

        _chkStoreInLoop = MakeCheck("仓库存放跟随主循环（取消后主循环跳过仓库存放）", 16, 244);
        _chkStoreInLoop.Checked = AppSettings.I.StoreInMainLoop;
        _chkStoreInLoop.CheckedChanged += delegate { AppSettings.I.StoreInMainLoop = _chkStoreInLoop.Checked; AppSettings.Save(Application.StartupPath); };
        p.Controls.Add(_chkStoreInLoop);

        GoldBtn start = new GoldBtn();
        start.Text = "▶ 开始 / 停止自动循环";
        start.Location = new Point(16, 282);
        start.Size = new Size(230, 40);
        start.Click += delegate { ToggleRun(start); };
        _btnRunToggle = start;
        p.Controls.Add(start);

        GoldBtn now = new GoldBtn();
        now.Text = "立即执行一次";
        now.Location = new Point(260, 282);
        now.Size = new Size(140, 40);
        now.Click += delegate { Engine.ResetStop(); Engine.ClearHardStop(); RunOnceAsync(); };
        p.Controls.Add(now);

        _lblNext = UiUtil.Label("未运行", 10f, Theme.Sub, FontStyle.Regular);
        _lblNext.Location = new Point(16, 338);
        p.Controls.Add(_lblNext);

        Label note = UiUtil.Label("说明：主循环每轮直接按空格开箱（不检测宝箱），并按本页勾选执行 DLC材料存放、仓库存放（由「仓库存放跟随主循环」控制）、剩余物品处理（勾选对应选项时）、已启用的自动合成方案；若「裂隙检测」页勾选“纳入主循环”，最后再检测一次闪耀裂隙；日志见左侧「日志」。", 8.5f, Theme.Sub, FontStyle.Regular);
        note.Location = new Point(16, 376);
        p.Controls.Add(note);

        bool isAdmin = (new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        Label adminLbl = UiUtil.Label(isAdmin ? "✔ 当前以管理员身份运行" : "⚠ 当前非管理员：游戏若以管理员身份运行，鼠键点击会被系统拦截，请以管理员身份重启助手。", 9f, isAdmin ? Theme.Green : Theme.Red, FontStyle.Bold);
        adminLbl.Location = new Point(16, 408);
        p.Controls.Add(adminLbl);
        if (!isAdmin)
        {
            GoldBtn relaunch = new GoldBtn();
            relaunch.Text = "以管理员身份重启助手";
            relaunch.Location = new Point(16, 436);
            relaunch.Size = new Size(200, 36);
            relaunch.Click += delegate
            {
                try
                {
                    System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath);
                    psi.Verb = "runas";
                    psi.WorkingDirectory = Application.StartupPath;
                    System.Diagnostics.Process.Start(psi);
                    Application.Exit();
                }
                catch (Exception ex) { Log("以管理员重启失败: " + ex.Message); }
            };
            p.Controls.Add(relaunch);
        }
        GoldBtn clickTest = new GoldBtn();
        clickTest.Text = "点击测试（固定等级复选框）";
        clickTest.Location = new Point(16, 478);
        clickTest.Size = new Size(260, 36);
        clickTest.Click += delegate { ClickSelfTest(); };
        p.Controls.Add(clickTest);
        _runTimer = new System.Windows.Forms.Timer();
        _runTimer.Interval = 1000;
        _runTimer.Tick += delegate { OnRunTick(); };
        _runTimer.Start();
        return p;
    }

    private CheckBox MakeCheck(string text, int x, int y)
    {
        CheckBox cb = new CheckBox();
        cb.Text = text;
        cb.Location = new Point(x, y);
        cb.AutoSize = true;
        cb.ForeColor = Theme.Text;
        cb.BackColor = Color.Transparent;
        cb.Font = Theme.F(9.5f, FontStyle.Regular);
        return cb;
    }

    private void ToggleRun(GoldBtn b)
    {
        _running = !_running;
        if (_running)
        {
            Engine.ResetStop();
            Engine.ClearHardStop();
            _nextRun = DateTime.Now.AddMinutes(Math.Max(1, (int)_numInterval.Value));
            b.Text = "■ 停止自动循环";
            Log("自动循环已启动，间隔 " + _numInterval.Value + " 分钟。");
        }
        else
        {
            b.Text = "▶ 开始 / 停止自动循环";
            _lblNext.Text = "未运行";
            Log("自动循环已停止。");
        }
    }

    // 调试用：不通过界面直接启停自动主循环（供主循环优先级测试）。
    private void DebugAutoStart(int minutes)
    {
        if (minutes < 1) minutes = 1;
        if (minutes > 720) minutes = 720;
        if (_numInterval != null) _numInterval.Value = minutes;
        if (!_running && _btnRunToggle != null) ToggleRun(_btnRunToggle);
    }

    private void DebugAutoStop()
    {
        if (_running && _btnRunToggle != null) ToggleRun(_btnRunToggle);
    }

    // F9 全部停止：停止当前操作、关闭自动循环倒计时，并取消排队/运行中的任务。
    public void StopAllFromF9()
    {
        if (!GlobalStopKey.AllStopPending) return;
        GlobalStopKey.AllStopPending = false;
        Engine.StopRequested = true;
        Engine.HardStopRequested = true;
        bool changed = false;
        try
        {
            if (_running)
            {
                changed = true;
                if (_btnRunToggle != null) ToggleRun(_btnRunToggle);
                else _running = false;
            }
            _waitingForSoul = false;
            _waitingForCraft = false;
            _nextRun = DateTime.MinValue;
        }
        catch { }
        try
        {
            if (SoulstoneAutoOpen.Running)
            {
                changed = true;
                SoulstoneAutoOpen.Stop();
            }
        }
        catch { }
        try
        {
            if (AutoCraftAuto.Running)
            {
                changed = true;
                AutoCraftAuto.Stop();
            }
        }
        catch { }
        try
        {
            if (RiftDetector.IndependentRunning)
            {
                changed = true;
                RiftDetector.StopIndependent();
            }
        }
        catch { }
        try
        {
            StashPage sp = _pages.Count > 1 ? _pages[1] as StashPage : null;
            if (sp != null && sp.StopLoopForAllStop()) changed = true;
        }
        catch { }
        if (changed) Engine.Log("F9：全部停止（自动循环/存放循环已关闭，当前操作及排队任务正在停止）"
            + (TradeShipAuto.Running ? "；贸易船不受 F9 影响，继续保留。" : "。"));
    }

    private void OnRunTick()
    {
        if (GlobalStopKey.AllStopPending) StopAllFromF9();
        if (!_running) return;
        if (_busy) return;
        if (DateTime.Now >= _nextRun)
        {
            // 清灵魂石自动开箱优先：倒计时到点时如果它已经真正在跑，主循环原地等待；
            // 如果清灵魂石只是排在主循环后面（自动循环开着时用户点了开始），
            // 则不算占着主循环，主循环照常运行。
            if (SoulstoneAutoOpen.Active)
            {
                if (!_waitingForSoul)
                {
                    _waitingForSoul = true;
                    Engine.Log("主循环：倒计时到点，等待清灵魂石自动开箱结束。");
                }
                _lblNext.Text = "等待清灵魂石自动开箱结束";
                return;
            }
            if (_waitingForSoul)
            {
                _waitingForSoul = false;
                Engine.Log("主循环：清灵魂石自动开箱已结束，继续本轮。");
            }
            // 贸易船正在操作（打开窗口/回收箱子/上船打勾）时，主循环本轮等待，不抢鼠键。
            // 贸易船只等冷却时 Active=false，不阻塞主循环。
            if (TradeShipAuto.Active)
            {
                if (!_waitingForTrade)
                {
                    _waitingForTrade = true;
                    Engine.Log("主循环：倒计时到点，等待贸易船操作结束。");
                }
                _lblNext.Text = "等待贸易船操作结束";
                return;
            }
            if (_waitingForTrade)
            {
                _waitingForTrade = false;
                Engine.Log("主循环：贸易船操作已结束，继续本轮。");
            }
            // 自动制作真正在运行时，主循环本轮让路；如果它只是排在主循环后面，不阻塞主循环。
            if (AutoCraftAuto.Active)
            {
                if (!_waitingForCraft)
                {
                    _waitingForCraft = true;
                    Engine.Log("主循环：倒计时到点，等待自动制作结束。");
                }
                _lblNext.Text = "等待自动制作结束";
                return;
            }
            if (_waitingForCraft)
            {
                _waitingForCraft = false;
                Engine.Log("主循环：自动制作已结束，继续本轮。");
            }
            _nextRun = DateTime.Now.AddMinutes(Math.Max(1, (int)_numInterval.Value));
            RunOnceAsync();
        }
        TimeSpan left = _nextRun - DateTime.Now;
        if (left.TotalSeconds < 0) left = TimeSpan.Zero;
        _lblNext.Text = "运行中 · 下次运行 " + ((int)left.TotalMinutes).ToString("00") + ":" + left.Seconds.ToString("00");
    }

    private void RunOnceAsync()
    {
        if (_busy) return;
        if (TradeShipAuto.Active)
        {
            Log("贸易船正在操作，主循环本轮等待。");
            return;
        }
        if (SoulstoneAutoOpen.Running && !(SoulstoneAutoOpen.WaitingForMainLoop && MainForm.MainLoopActiveNow))
        {
            Log("清灵魂石自动开箱正在运行，主循环本轮等待。");
            return;
        }
        if (AutoCraftAuto.Running && !(AutoCraftAuto.WaitingForMainLoop && MainForm.MainLoopActiveNow))
        {
            Log("自动制作正在运行，主循环本轮等待。");
            return;
        }
        _busy = true;
        Log("开始一轮检测…");
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { Engine.RunCycleOnce(); }
            catch (Exception ex) { Log("执行异常: " + ex.Message); }
            finally
            {
                _busy = false;
                Log("本轮完成。");
            }
        });
    }

    private void ClickSelfTest()
    {
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                IntPtr game = Engine.FindGame();
                if (game == IntPtr.Zero) { Log("未找到游戏窗口（TaskBarHero）。"); return; }
                Rectangle client = Native.ClientOnScreen(game);
                InputSession sess = new InputSession(game);
                if (!sess.Focus()) { Log("无法把游戏窗口切到前台。"); sess.Dispose(); return; }
                try
                {
                    Thread.Sleep(400);
                    int cx = (int)(client.Width * 0.874), cy = (int)(client.Height * 0.642);
                    Bitmap b0 = Native.Capture(client);
                    sess.Click(client.X + cx, client.Y + cy, false);
                    Thread.Sleep(700);
                    Bitmap b1 = Native.Capture(client);
                    int d1 = DiffRegion(b0, b1, cx, cy);
                    sess.Click(client.X + cx, client.Y + cy, false);
                    Thread.Sleep(700);
                    Bitmap b2 = Native.Capture(client);
                    int d2 = DiffRegion(b1, b2, cx, cy);
                    b0.Dispose(); b1.Dispose(); b2.Dispose();
                    Log("点击测试：第1次区域差异=" + d1 + "，第2次区域差异=" + d2 + "（>0 表示点击已生效）");
                }
                finally { sess.Dispose(); }
            }
            catch (Exception ex) { Log("点击测试异常: " + ex.Message); }
        });
    }

    private static int DiffRegion(Bitmap a, Bitmap b, int cx, int cy)
    {
        int diff = 0;
        for (int y = Math.Max(0, cy - 30); y < Math.Min(a.Height, cy + 30); y++)
            for (int x = Math.Max(0, cx - 30); x < Math.Min(a.Width, cx + 120); x++)
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb()) diff++;
        return diff;
    }

    private void TestDetect()
    {
        IntPtr h; 
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) { Log("未找到游戏窗口（TaskBarHero）。"); return; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { Log("无法把游戏窗口切到前台。"); sess.Dispose(); return; }
        try
        {
            Thread.Sleep(350);
            ColorImage img;
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            Rectangle reg = new Rectangle((int)(client.Width * 0.25), (int)(client.Height * 0.55), (int)(client.Width * 0.5), (int)(client.Height * 0.45));
            double[] sc = new double[] { 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.1, 1.2 };
            MatchHit hc = Matcher.Find(img, Engine.TplChest, reg, sc, 3, 2);
            Log("宝箱检测：置信度 " + hc.Score.ToString("0.00") + "，位置 " + (hc.X + client.X) + "," + (hc.Y + client.Y) + "，缩放 " + hc.Scale.ToString("0.00"));
            Rectangle reg2 = new Rectangle(0, (int)(client.Height * 0.25), (int)(client.Width * 0.72), (int)(client.Height * 0.75));
            MatchHit hw = Matcher.Find(img, Engine.TplWhBtn, reg2, new double[] { 0.35, 0.4, 0.45, 0.5, 0.55, 0.6, 0.65, 0.7, 0.75, 0.8, 0.85, 0.9, 0.95, 1.0, 1.05, 1.1, 1.15, 1.2 }, 4, 2);
            Log("仓库按钮检测：置信度 " + hw.Score.ToString("0.00") + "，缩放 " + hw.Scale.ToString("0.00"));
        }
        finally { sess.Dispose(); }
    }
    private Panel BuildStashPage()
    {
        Panel p = new Panel();
        p.BackColor = Theme.Bg;
        Label l = UiUtil.Label("仓库存放设置", 13f, Theme.Gold, FontStyle.Bold);
        l.Location = new Point(16, 14);
        p.Controls.Add(l);
        Label d = UiUtil.Label("每页可设置：装备（品质多选）/ 饰品（品质多选）/ 材料 / 不设置。开发中。", 10f, Theme.Sub, FontStyle.Regular);
        d.Location = new Point(16, 60);
        p.Controls.Add(d);
        return p;
    }

    private Panel BuildProcessPage()
    {
        Panel p = new Panel();
        p.BackColor = Theme.Bg;
        Label l = UiUtil.Label("剩余物品处理（合成 / 炼金 / 腐蚀 三选一）", 13f, Theme.Gold, FontStyle.Bold);
        l.Location = new Point(16, 14);
        p.Controls.Add(l);
        Label d = UiUtil.Label("开发中。", 10f, Theme.Sub, FontStyle.Regular);
        d.Location = new Point(16, 60);
        p.Controls.Add(d);
        return p;
    }

    private FlowLayoutPanel _autoSynthList;
    private GoldBtn _autoSynthRunBtn;
    private Label _autoSynthStatus;

    private Panel BuildAutoSynthPage()
    {
        Panel p = new Panel();
        p.BackColor = Theme.Bg;
        Label l = UiUtil.Label("自动合成方案（勾选启用的方案）", 13f, Theme.Gold, FontStyle.Bold);
        l.Location = new Point(16, 14);
        p.Controls.Add(l);
        Label d = UiUtil.Label("打勾的方案会在主循环的剩余物品处理之后自动执行；也可以点下方「立即执行一次」。", 9.5f, Theme.Sub, FontStyle.Regular);
        d.Location = new Point(16, 48);
        p.Controls.Add(d);

        Panel warn = new Panel();
        warn.Location = new Point(16, 80);
        warn.Size = new Size(960, 68);
        warn.BackColor = Color.FromArgb(76, 32, 24);
        p.Controls.Add(warn);
        Label notice = UiUtil.Label("⚠ 重要：齿轮品质/等级段请由你自己设置。\n运行前请在游戏内齿轮「自动填充设置」里，把对应类别（装备/饰品/材料）的品质和等级段设为与方案一致；助手不会改齿轮，输入品质不匹配时方案会停止。", 9.2f, Theme.Gold, FontStyle.Bold);
        notice.Location = new Point(10, 6);
        notice.MaximumSize = new Size(942, 58);
        warn.Controls.Add(notice);

        _autoSynthList = new FlowLayoutPanel();
        _autoSynthList.Location = new Point(16, 156);
        _autoSynthList.Size = new Size(960, 440);
        _autoSynthList.FlowDirection = FlowDirection.TopDown;
        _autoSynthList.WrapContents = false;
        _autoSynthList.AutoScroll = true;
        _autoSynthList.BackColor = Theme.PanelBg;
        p.Controls.Add(_autoSynthList);

        _autoSynthRunBtn = new GoldBtn();
        _autoSynthRunBtn.Text = "立即执行一次（自动合成方案）";
        _autoSynthRunBtn.Location = new Point(16, 612);
        _autoSynthRunBtn.Size = new Size(230, 36);
        _autoSynthRunBtn.Click += delegate { RunAutoSynthNow(); };
        p.Controls.Add(_autoSynthRunBtn);

        _autoSynthStatus = UiUtil.Label("待机", 9f, Theme.Sub, FontStyle.Regular);
        _autoSynthStatus.Location = new Point(262, 620);
        p.Controls.Add(_autoSynthStatus);
        return p;
    }

    private string AutoPageReport()
    {
        ShowPage(4);
        StringBuilder sb = new StringBuilder("page=AutoSynth ");
        if (_autoSynthList != null)
        {
            foreach (Control c in _autoSynthList.Controls)
            {
                CheckBox cb = c as CheckBox;
                if (cb == null) continue;
                Plan pp = cb.Tag as Plan;
                sb.Append((pp != null ? pp.Name : "?") + " checked=" + cb.Checked + " enabled=" + (pp != null ? pp.Enabled.ToString() : "?") + "; ");
            }
        }
        sb.Append("runBtn=" + (_autoSynthRunBtn != null ? _autoSynthRunBtn.Text + "/enabled=" + _autoSynthRunBtn.Enabled : "null"));
        sb.Append(" status=" + (_autoSynthStatus != null ? _autoSynthStatus.Text : "null"));
        return sb.ToString();
    }

    private void RefreshAutoSynthPage()
    {
        if (_autoSynthList == null) return;
        _autoSynthList.Controls.Clear();
        if (PlanStore.Plans.Count == 0)
        {
            Label none = UiUtil.Label("还没有方案。请到「合成计算器」新建。", 10f, Theme.Sub, FontStyle.Regular);
            _autoSynthList.Controls.Add(none);
            return;
        }
        foreach (Plan pl in PlanStore.Plans)
        {
            Plan plan = pl;
            CheckBox cb = new CheckBox();
            cb.AutoSize = false;
            cb.Size = new Size(936, 30);
            cb.Text = plan.Name + "    " + AppData.Grade(plan.InputGrade).Zh + " / " + AppData.TypeZh(plan.Type) + " / " + AppData.TierNames[Math.Max(0, Math.Min(8, plan.Tier - 1))] + "    素材仓: " + plan.MaterialPage + "    产物仓: " + plan.ProductPage + "    保留: " + plan.Keep.Count + " 件";
            cb.Checked = plan.Enabled;
            cb.ForeColor = plan.Enabled ? Theme.Gold : Theme.Text;
            cb.BackColor = Color.Transparent;
            cb.Font = Theme.F(10f, FontStyle.Regular);
            cb.FlatStyle = FlatStyle.Flat;
            cb.Margin = new Padding(8, 4, 8, 4);
            cb.Tag = plan;
            cb.CheckedChanged += delegate
            {
                Plan pp = (Plan)cb.Tag;
                pp.Enabled = cb.Checked;
                cb.ForeColor = cb.Checked ? Theme.Gold : Theme.Text;
                PlanStore.Save();
                if (_calc != null) _calc.ReloadPlans();
            };
            _autoSynthList.Controls.Add(cb);
        }
    }

    private void RunAutoSynthNow()
    {
        Engine.Log("自动合成：页面立即执行。");
        Engine.ResetStop();
        Engine.ClearHardStop();
        GoldBtn btn = _autoSynthRunBtn;
        Label st = _autoSynthStatus;
        if (btn != null) btn.Enabled = false;
        if (st != null) st.Text = "自动合成运行中…";
        ThreadPool.QueueUserWorkItem(delegate
        {
            int n = 0; string err = "";
            try { n = Processor.RunAutoSynth(); }
            catch (Exception ex) { err = ex.Message; }
            try { Engine.Log("自动合成：页面执行结束，合成 " + n + " 次；" + Processor.LastDiag + (err == "" ? "" : "；异常 " + err)); } catch { }
            try
            {
                if (st != null && !st.IsDisposed && st.IsHandleCreated)
                    st.BeginInvoke((Action)delegate
                    {
                        if (st != null) st.Text = "待机";
                        if (btn != null) btn.Enabled = true;
                    });
            }
            catch { }
        });
    }

    private Panel BuildSettingsPage()
    {
        Panel p = new Panel();
        p.BackColor = Theme.Bg;
        Label l = UiUtil.Label("设置", 13f, Theme.Gold, FontStyle.Bold);
        l.Location = new Point(16, 14);
        p.Controls.Add(l);

        _lblResolutionHint = UiUtil.Label("手动检测：读取客户区并抓图一次，刷新模板；不点击游戏、不开启定时抓图。", 8.5f, Theme.Sub, FontStyle.Regular);
        _lblResolutionHint.Location = new Point(232, 8);
        _lblResolutionHint.MaximumSize = new Size(360, 38);
        p.Controls.Add(_lblResolutionHint);

        _btnDetectResolution = new GoldBtn();
        _btnDetectResolution.Text = "检测分辨率";
        _btnDetectResolution.Location = new Point(92, 6);
        _btnDetectResolution.Size = new Size(130, 38);
        _btnDetectResolution.Click += delegate { StartResolutionCheck(); };
        p.Controls.Add(_btnDetectResolution);

        Label section = UiUtil.Label("旧版宝箱检测（可选，默认关闭）", 10.5f, Theme.Gold, FontStyle.Bold);
        section.Location = new Point(16, 64);
        p.Controls.Add(section);

        Label info = UiUtil.Label("主循环默认每轮直接按空格开箱，不检测宝箱；只有勾选下面选项时才恢复旧版检测（检测到未开宝箱才按空格）。", 9f, Theme.Sub, FontStyle.Regular);
        info.Location = new Point(16, 98);
        info.MaximumSize = new Size(500, 40);
        p.Controls.Add(info);

        _chkChestDetect = MakeCheck("启用宝箱检测（检测到未开宝箱才按空格；关闭时直接按空格开箱）", 16, 144);
        _chkChestDetect.Checked = AppSettings.I.ChestDetectEnabled;
        _chkChestDetect.CheckedChanged += delegate { AppSettings.I.ChestDetectEnabled = _chkChestDetect.Checked; AppSettings.Save(Application.StartupPath); };
        p.Controls.Add(_chkChestDetect);

        GoldBtn detectTest = new GoldBtn();
        detectTest.Text = "测试：仅检测（不点击）";
        detectTest.Location = new Point(16, 184);
        detectTest.Size = new Size(200, 38);
        detectTest.Click += delegate { TestDetect(); };
        p.Controls.Add(detectTest);

        Label legacySection = UiUtil.Label("旧版逐件品质处理（炼金/腐蚀，保留）", 10.5f, Theme.Gold, FontStyle.Bold);
        legacySection.Location = new Point(16, 264);
        p.Controls.Add(legacySection);
        Label legacyInfo = UiUtil.Label("新版默认使用连续模式，品质由游戏内齿轮设置控制；这里保留旧版按品质逐件识别处理的开关。旧版需要装备和饰品都设为同一种炼金/腐蚀方式，且两边品质相同。", 8.5f, Theme.Sub, FontStyle.Regular);
        legacyInfo.Location = new Point(16, 292);
        legacyInfo.MaximumSize = new Size(920, 36);
        p.Controls.Add(legacyInfo);

        CheckBox legacy = MakeCheck("启用旧版逐件品质处理（关闭=新版连续模式）", 16, 330);
        legacy.Checked = AppSettings.I.LegacyQualityProcessing;
        legacy.CheckedChanged += delegate
        {
            AppSettings.I.LegacyQualityProcessing = legacy.Checked;
            AppSettings.Save(Application.StartupPath);
            Engine.Log("剩余物品处理：旧版逐件品质处理 = " + (legacy.Checked ? "开" : "关") + "。");
        };
        p.Controls.Add(legacy);

        string[] codes = new string[] { "COM", "UNC", "RAR", "LEG" };
        Label gl = UiUtil.Label("装备旧版品质（仅旧版处理使用）：", 9f, Theme.Sub, FontStyle.Regular);
        gl.Location = new Point(16, 376);
        p.Controls.Add(gl);
        for (int i = 0; i < codes.Length; i++)
        {
            CheckBox cb = MakeCheck(AppData.Grade(codes[i]).Zh, 20 + i * 100, 404);
            cb.Checked = AppSettings.I.GearProcess.Grades.Contains(codes[i]);
            string code = codes[i];
            cb.CheckedChanged += delegate
            {
                AppSettings.I.GearProcess.Grades.Remove(code);
                if (cb.Checked) AppSettings.I.GearProcess.Grades.Add(code);
                AppSettings.Save(Application.StartupPath);
            };
            p.Controls.Add(cb);
        }
        Label al = UiUtil.Label("饰品旧版品质（仅旧版处理使用）：", 9f, Theme.Sub, FontStyle.Regular);
        al.Location = new Point(16, 444);
        p.Controls.Add(al);
        for (int i = 0; i < codes.Length; i++)
        {
            CheckBox cb = MakeCheck(AppData.Grade(codes[i]).Zh, 20 + i * 100, 472);
            cb.Checked = AppSettings.I.AccProcess.Grades.Contains(codes[i]);
            string code = codes[i];
            cb.CheckedChanged += delegate
            {
                AppSettings.I.AccProcess.Grades.Remove(code);
                if (cb.Checked) AppSettings.I.AccProcess.Grades.Add(code);
                AppSettings.Save(Application.StartupPath);
            };
            p.Controls.Add(cb);
        }
        Label legacyNote = UiUtil.Label("旧版代码完整保留；新版连续处理不读取这些品质。", 8.5f, Theme.Sub, FontStyle.Regular);
        legacyNote.Location = new Point(16, 512);
        p.Controls.Add(legacyNote);

        Label winSection = UiUtil.Label("窗口尺寸", 10.5f, Theme.Gold, FontStyle.Bold);
        winSection.Location = new Point(16, 552);
        p.Controls.Add(winSection);

        Label winInfo = UiUtil.Label("主窗口可拖动边框缩小，但最大不超过内部 1160×760 布局，标题栏最大化已禁用；窗口小于该尺寸时会显示滚动条。窗口大小会在退出时记住，下面的按钮用于适配当前屏幕或恢复默认。", 8.5f, Theme.Sub, FontStyle.Regular);
        winInfo.Location = new Point(16, 582);
        winInfo.MaximumSize = new Size(920, 48);
        p.Controls.Add(winInfo);

        GoldBtn fitBtn = new GoldBtn();
        fitBtn.Text = "适配当前屏幕";
        fitBtn.Location = new Point(16, 636);
        fitBtn.Size = new Size(180, 36);
        fitBtn.Click += delegate { FitWindowToScreen(); };
        p.Controls.Add(fitBtn);

        GoldBtn resetBtn = new GoldBtn();
        resetBtn.Text = "恢复默认大小";
        resetBtn.Location = new Point(206, 636);
        resetBtn.Size = new Size(150, 36);
        resetBtn.Click += delegate { ResetWindowSize(); };
        p.Controls.Add(resetBtn);

        // ---------- 备份 / 分享 ----------
        Label xferSection = UiUtil.Label("备份 / 分享", 10.5f, Theme.Gold, FontStyle.Bold);
        xferSection.Location = new Point(540, 64);
        p.Controls.Add(xferSection);

        Label xferInfo = UiUtil.Label(
            "设置包：功能配置、合成方案、自动制作方案；也支持导入旧版 config.json。\n" +
            "模板包：全部识图模板（含各分辨率目录），导入会覆盖同名 PNG。\n" +
            "导入设置/模板前请先停止自动任务；导入设置会重启助手。",
            8.5f, Theme.Sub, FontStyle.Regular);
        xferInfo.Location = new Point(540, 94);
        xferInfo.MaximumSize = new Size(430, 60);
        p.Controls.Add(xferInfo);

        GoldBtn exportLogBtn = new GoldBtn();
        exportLogBtn.Text = "导出日志";
        exportLogBtn.Location = new Point(540, 154);
        exportLogBtn.Size = new Size(185, 36);
        exportLogBtn.Click += delegate { ExportLogFile(); };
        p.Controls.Add(exportLogBtn);

        GoldBtn exportSettingsBtn = new GoldBtn();
        exportSettingsBtn.Text = "导出设置";
        exportSettingsBtn.Location = new Point(745, 198);
        exportSettingsBtn.Size = new Size(185, 36);
        exportSettingsBtn.Click += delegate { ExportSettingsPackage(); };
        p.Controls.Add(exportSettingsBtn);

        GoldBtn importSettingsBtn = new GoldBtn();
        importSettingsBtn.Text = "导入设置";
        importSettingsBtn.Location = new Point(540, 198);
        importSettingsBtn.Size = new Size(185, 36);
        importSettingsBtn.Click += delegate { ImportSettingsPackage(); };
        p.Controls.Add(importSettingsBtn);

        GoldBtn exportTemplatesBtn = new GoldBtn();
        exportTemplatesBtn.Text = "导出模板";
        exportTemplatesBtn.Location = new Point(745, 242);
        exportTemplatesBtn.Size = new Size(185, 36);
        exportTemplatesBtn.Click += delegate { ExportTemplatesPackage(); };
        p.Controls.Add(exportTemplatesBtn);

        GoldBtn importTemplatesBtn = new GoldBtn();
        importTemplatesBtn.Text = "导入模板";
        importTemplatesBtn.Location = new Point(540, 242);
        importTemplatesBtn.Size = new Size(185, 36);
        importTemplatesBtn.Click += delegate { ImportTemplatesPackage(); };
        p.Controls.Add(importTemplatesBtn);

        return p;
    }

    private static string DefaultExportDirectory()
    {
        try
        {
            string d = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) return d;
        }
        catch { }
        return Application.StartupPath;
    }

    private string TransferBusyReason()
    {
        List<string> busy = new List<string>();
        if (MainLoopActiveNow) busy.Add("主循环");
        StashPage sp = _pages.Count > 1 ? _pages[1] as StashPage : null;
        if (sp != null && sp.IsStoreLoopActive) busy.Add("仓库存放循环");
        if (TradeShipAuto.Running) busy.Add("贸易船");
        if (SoulstoneAutoOpen.Running) busy.Add("清灵魂石");
        if (AutoCraftAuto.Running) busy.Add("自动制作");
        if (RiftDetector.IndependentRunning || RiftDetector.ImmediateRunning) busy.Add("裂隙检测");
        if (Processor.BusyProc) busy.Add("合成/剩余物品处理");
        if (_resolutionCheckBusy) busy.Add("分辨率检测");
        if (!IsAutomationGateFree()) busy.Add("引擎自动操作");
        return busy.Count == 0 ? null : string.Join("、", busy.ToArray());
    }

    private static bool IsAutomationGateFree()
    {
        bool entered = false;
        try { entered = Monitor.TryEnter(Engine.AutomationGate); }
        catch { return false; }
        if (entered) Monitor.Exit(Engine.AutomationGate);
        return entered;
    }

    private void ShowTransferBusy(string busy)
    {
        MessageBox.Show(this, "请先停止以下任务再导入：\n" + busy + "\n\n停止后再重试。", "无法导入", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ExportLogFile()
    {
        using (SaveFileDialog dlg = new SaveFileDialog())
        {
            dlg.Title = "导出日志";
            dlg.Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*";
            dlg.DefaultExt = "txt";
            dlg.AddExtension = true;
            dlg.OverwritePrompt = true;
            dlg.FileName = "TBH助手日志_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
            dlg.InitialDirectory = DefaultExportDirectory();
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                string summary = TransferTools.ExportLog(Application.StartupPath, dlg.FileName, LogBox != null ? LogBox.Text : "");
                Engine.Log("设置：导出日志 " + dlg.FileName);
                MessageBox.Show(this, summary + "\n\n" + dlg.FileName, "导出日志", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出日志失败：" + ex.Message, "导出日志", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private void ExportSettingsPackage()
    {
        using (SaveFileDialog dlg = new SaveFileDialog())
        {
            dlg.Title = "导出设置";
            dlg.Filter = "TBH助手设置包 (*.json)|*.json|所有文件 (*.*)|*.*";
            dlg.DefaultExt = "json";
            dlg.AddExtension = true;
            dlg.OverwritePrompt = true;
            dlg.FileName = "TBH助手设置_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json";
            dlg.InitialDirectory = DefaultExportDirectory();
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                AppSettings.Save(Application.StartupPath);
                PlanStore.Save();
                AutoCraftPlanStore.Save();
                string summary = TransferTools.ExportSettings(Application.StartupPath, dlg.FileName);
                Engine.Log("设置：导出设置 " + dlg.FileName);
                MessageBox.Show(this, "设置包已导出。\n\n" + summary + "\n\n" + dlg.FileName, "导出设置", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出设置失败：" + ex.Message, "导出设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private void ImportSettingsPackage()
    {
        string busy = TransferBusyReason();
        if (busy != null) { ShowTransferBusy(busy); return; }
        using (OpenFileDialog dlg = new OpenFileDialog())
        {
            dlg.Title = "导入设置";
            dlg.Filter = "TBH助手设置包或旧版 config.json (*.json)|*.json|所有文件 (*.*)|*.*";
            dlg.CheckFileExists = true;
            dlg.Multiselect = false;
            dlg.InitialDirectory = Application.StartupPath;
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            busy = TransferBusyReason();
            if (busy != null) { ShowTransferBusy(busy); return; }
            try
            {
                string desc = TransferTools.DescribeSettingsFile(dlg.FileName);
                string confirm = "即将导入：\n" + dlg.FileName + "\n\n" + desc +
                    "\n\n功能配置会合并到当前设置；包内方案会覆盖本机方案。\n窗口尺寸、本地识别校准和运行状态保持本机不变。" +
                    "\n导入后助手会自动重启，自动任务需要重新启动。\n是否继续？";
                if (MessageBox.Show(this, confirm, "导入设置", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                busy = TransferBusyReason();
                if (busy != null) { ShowTransferBusy(busy); return; }
                ApplySettingsImportAndRestart(dlg.FileName, true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导入设置失败：" + ex.Message, "导入设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private void ApplySettingsImportAndRestart(string path, bool showSuccessMessage)
    {
        // 先落盘当前状态，确保“本机窗口/运行字段”和未包含方案的本机文件是最新的。
        AppSettings.Save(Application.StartupPath);
        PlanStore.Save();
        AutoCraftPlanStore.Save();
        string summary = TransferTools.ImportSettings(Application.StartupPath, path);
        _skipSaveOnClose = true;
        Engine.Log("设置：导入设置 " + path + "；" + summary);
        if (showSuccessMessage)
            MessageBox.Show(this, "导入完成。\n\n" + summary + "\n\n助手即将重启以应用新设置。", "导入设置", MessageBoxButtons.OK, MessageBoxIcon.Information);
        RestartAfterSettingsImport();
    }

    private void RestartAfterSettingsImport()
    {
        _skipSaveOnClose = true;
        try
        {
            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath);
            psi.WorkingDirectory = Application.StartupPath;
            psi.UseShellExecute = true;
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "自动重启失败：" + ex.Message + "\n\n导入文件已经写入，请手动关闭并重新打开助手。", "导入设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Application.Exit();
    }

    private void ExportTemplatesPackage()
    {
        using (SaveFileDialog dlg = new SaveFileDialog())
        {
            dlg.Title = "导出模板";
            dlg.Filter = "模板包 (*.zip)|*.zip|所有文件 (*.*)|*.*";
            dlg.DefaultExt = "zip";
            dlg.AddExtension = true;
            dlg.OverwritePrompt = true;
            dlg.FileName = "TBH助手模板_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip";
            dlg.InitialDirectory = DefaultExportDirectory();
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                string summary = TransferTools.ExportTemplates(Application.StartupPath, dlg.FileName);
                Engine.Log("设置：导出模板 " + dlg.FileName);
                MessageBox.Show(this, "模板包已导出。\n\n" + summary + "\n\n" + dlg.FileName, "导出模板", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出模板失败：" + ex.Message, "导出模板", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private void ImportTemplatesPackage()
    {
        string busy = TransferBusyReason();
        if (busy != null) { ShowTransferBusy(busy); return; }
        using (OpenFileDialog dlg = new OpenFileDialog())
        {
            dlg.Title = "导入模板";
            dlg.Filter = "模板包 (*.zip)|*.zip|所有文件 (*.*)|*.*";
            dlg.CheckFileExists = true;
            dlg.Multiselect = false;
            dlg.InitialDirectory = Application.StartupPath;
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            busy = TransferBusyReason();
            if (busy != null) { ShowTransferBusy(busy); return; }
            try
            {
                string confirm = "即将导入模板包：\n" + dlg.FileName +
                    "\n\n只导入 .png 文件；根目录 PNG 会覆盖基准模板，分辨率子目录按原文件夹覆盖/新增，本机其他模板保留。\n导入后会立即重载当前分辨率的模板；建议先导出当前模板留备份。\n\n是否继续？";
                if (MessageBox.Show(this, confirm, "导入模板", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                busy = TransferBusyReason();
                if (busy != null) { ShowTransferBusy(busy); return; }
                string summary = TransferTools.ImportTemplates(Application.StartupPath, dlg.FileName);
                bool reloaded = TemplateResolution.ForceReload();
                Engine.Log("设置：导入模板 " + dlg.FileName + "；" + summary + (reloaded ? "；已重载" : "；自动重载失败"));
                MessageBox.Show(this, "导入完成。\n\n" + summary + (reloaded ? "\n\n已重新加载当前模板。" : "\n\n当前模板自动重载失败，请关闭并重新打开助手。"), "导入模板", MessageBoxButtons.OK, reloaded ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导入模板失败：" + ex.Message, "导入模板", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private Panel BuildLogPage()
    {
        Panel p = new Panel();
        p.BackColor = Theme.Bg;
        Label l = UiUtil.Label("日志", 13f, Theme.Gold, FontStyle.Bold);
        l.Location = new Point(16, 14);
        p.Controls.Add(l);

        LogBox = new TextBox();
        LogBox.Multiline = true;
        LogBox.ReadOnly = true;
        LogBox.ScrollBars = ScrollBars.Vertical;
        LogBox.Location = new Point(16, 54);
        LogBox.Size = new Size(960, 600);
        LogBox.BackColor = Theme.PanelBg;
        LogBox.ForeColor = Theme.Text;
        LogBox.BorderStyle = BorderStyle.FixedSingle;
        LogBox.Font = Theme.F(9f, FontStyle.Regular);
        p.Controls.Add(LogBox);
        return p;
    }

    // ---------------- 文件命令通道（供外部驱动已提权的助手做测试） ----------------
    private System.Windows.Forms.Timer _cmdTimer;
    private volatile bool _cmdBusy;

    private void StartCmdWatcher()
    {
        _cmdTimer = new System.Windows.Forms.Timer();
        _cmdTimer.Interval = 400;
        _cmdTimer.Tick += delegate { OnCmdTick(); };
        _cmdTimer.Start();
    }

    private void OnCmdTick()
    {
        if (_cmdBusy) return;
        string f = Path.Combine(Application.StartupPath, "cmd.txt");
        if (!File.Exists(f)) return;
        string cmd;
        try { cmd = File.ReadAllText(f).Trim(); File.Delete(f); } catch { return; }
        if (cmd.Length == 0) return;
        _cmdBusy = true;
        Log("[命令] " + cmd);
        ThreadPool.QueueUserWorkItem(delegate
        {
            string res;
            try { res = ExecuteCommand(cmd); }
            catch (Exception ex) { res = "异常: " + ex.Message; }
            finally { _cmdBusy = false; }
            Log("[命令结果] " + res);
            try { File.WriteAllText(Path.Combine(Application.StartupPath, "cmd_result.txt"), "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + cmd + " => " + res, Encoding.UTF8); } catch { }
        });
    }

    private string ExecuteCommand(string cmd)
    {
        string[] p = cmd.Split('|');
        switch (p[0])
        {
            case "capture": return CaptureToFile(p.Length > 1 ? p[1] : "shot");
            case "scalestatus": return UiGeometry.Describe() + " | " + TemplateResolution.Describe();
            case "resdetect": return DetectResolutionAndCaptureOnce();
            case "f9status": return GlobalStopKey.Describe() + " | stopRequested=" + Engine.StopRequested + " | hardStop=" + Engine.HardStopRequested + " | allStopPending=" + GlobalStopKey.AllStopPending
                + " | tradeRunning=" + TradeShipAuto.Running + " tradeActive=" + TradeShipAuto.Active;
            case "tradestatus":
                return TradeShipAuto.GetStatusText() + " | running=" + TradeShipAuto.Running + " active=" + TradeShipAuto.Active
                    + " waiting=" + TradeShipAuto.WaitingForTurn + " | " + TradeShipAuto.GetNextCheckText()
                    + " | page=" + AppSettings.I.TradeLibraryPage + "/" + AppSettings.I.PageCount + " mode=" + AppSettings.I.TradeItemMode;
            case "tradeinspect": return TradeShipAuto.DebugInspect();
            case "tradelayout": return TradeShipAuto.DebugLayout();
            case "tradestart": return "trade start=" + TradeShipAuto.Start() + " status=" + TradeShipAuto.GetStatusText();
            case "tradestop": TradeShipAuto.Stop("命令停止"); return "trade stop requested; " + TradeShipAuto.GetStatusText();
            case "tradepage":
            {
                int tp = int.Parse(p[1]);
                if (tp < 1 || tp > AppSettings.I.PageCount) return "trade page invalid (current pages=" + AppSettings.I.PageCount + ")";
                AppSettings.I.TradeLibraryPage = tp;
                AppSettings.Save(Application.StartupPath);
                return "trade page=" + tp;
            }
            case "trademode":
            {
                string tm = p.Length > 1 ? p[1] : "";
                if (tm != "unlocked" && tm != "locked" && tm != "all") return "trade mode invalid";
                AppSettings.I.TradeItemMode = tm;
                AppSettings.Save(Application.StartupPath);
                return "trade mode=" + tm;
            }
            case "selfrestart":
            {
                // 仅用于测试：当前进程自身已是管理员权限，启动同目录另一个版本的助手后退出，避免再次 UAC。
                string nm = p.Length > 1 ? p[1] : "";
                if (nm.Length == 0) return "selfrestart needs file name";
                string exe = Path.IsPathRooted(nm) ? nm : Path.Combine(Application.StartupPath, nm);
                if (!File.Exists(exe)) return "selfrestart not found: " + exe;
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = exe,
                        WorkingDirectory = Application.StartupPath,
                        UseShellExecute = true
                    });
                    BeginInvoke((Action)Application.Exit);
                    return "restarting " + exe;
                }
                catch (Exception ex) { return "selfrestart error: " + ex.Message; }
            }
            case "mainstate":
            {
                string s = "";
                Action readState = delegate
                {
                    s = "running=" + _running + " busy=" + _busy + " waitingForSoul=" + _waitingForSoul
                        + " waitingForTrade=" + _waitingForTrade
                        + " next=" + (_nextRun == DateTime.MinValue ? "" : _nextRun.ToString("HH:mm:ss"))
                        + " label=" + (_lblNext != null ? _lblNext.Text : "");
                };
                if (InvokeRequired) Invoke(readState); else readState();
                return s + " | soulRunning=" + SoulstoneAutoOpen.Running
                    + " soulActive=" + SoulstoneAutoOpen.Active
                    + " soulWaiting=" + SoulstoneAutoOpen.WaitingForMainLoop
                    + " | tradeRunning=" + TradeShipAuto.Running + " tradeActive=" + TradeShipAuto.Active
                    + " tradeWaiting=" + TradeShipAuto.WaitingForTurn
                    + " | rift=" + RiftDetector.GetStatusText();
            }
            case "f9test":
            {
                int sec = 10;
                if (p.Length > 1) int.TryParse(p[1], out sec);
                if (sec < 1) sec = 1;
                if (sec > 120) sec = 120;
                Engine.ResetStop();
                Engine.ClearHardStop();
                DateTime start = DateTime.UtcNow;
                DateTime until = start.AddSeconds(sec);
                bool stopped = false;
                while (DateTime.UtcNow < until)
                {
                    if (Engine.ShouldStop()) { stopped = true; break; }
                    Thread.Sleep(30);
                }
                double elapsed = (DateTime.UtcNow - start).TotalMilliseconds;
                Engine.ResetStop();
                Engine.ClearHardStop();
                return (stopped ? "stopped by F9" : "no F9 detected") + " after " + ((int)elapsed) + "ms; " + GlobalStopKey.Describe();
            }
            case "uicapture":
            {
                string nm = p.Length > 1 ? p[1] : "ui";
                string cres = "";
                Action cact = delegate { cres = CaptureSelf(nm); };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "showpage":
            {
                int idx = int.Parse(p[1]);
                BeginInvoke((Action)delegate { ShowPage(idx); });
                return "showing page " + idx;
            }
            case "winsize":
            {
                string arg = p.Length > 1 ? p[1] : "";
                BeginInvoke((Action)delegate
                {
                    if (arg == "fit") FitWindowToScreen();
                    else if (arg == "default") ResetWindowSize();
                    else
                    {
                        string[] xy = arg.Split('x');
                        int ww, hh;
                        if (xy.Length > 1 && int.TryParse(xy[0], out ww) && int.TryParse(xy[1], out hh))
                            SetWindowClientSize(ww, hh);
                    }
                });
                return "winsize " + arg;
            }
            case "uiactive":
            {
                string nm = p.Length > 1 ? p[1] : "ui_active";
                string cres = "";
                Action cact = delegate { cres = CaptureActive(nm); };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "probe": return ProbeNow();
            case "mainstart":
            {
                int mm = p.Length > 1 ? int.Parse(p[1]) : 50;
                Action ma = delegate { DebugAutoStart(mm); };
                if (InvokeRequired) Invoke(ma); else ma();
                return "auto_loop_started";
            }
            case "mainstop":
            {
                Action ma = delegate { DebugAutoStop(); };
                if (InvokeRequired) Invoke(ma); else ma();
                return "auto_loop_stopped";
            }
            case "runonce": Engine.ResetStop(); Engine.ClearHardStop(); RunOnceAsync(); return "mainloop_started";
            case "riftprobe": return RiftDetector.DebugProbe(p.Length > 1 && p[1] == "focus");
            case "riftimage": return RiftDetector.DebugImage(p.Length > 1 ? p[1] : "");
            case "riftwatch":
            {
                int sec = 10;
                if (p.Length > 1) int.TryParse(p[1], out sec);
                return RiftDetector.DebugWatch(sec);
            }
            case "riftstart":
            {
                int mins = 30;
                if (p.Length > 1) int.TryParse(p[1], out mins);
                bool ok = RiftDetector.StartIndependent(mins);
                return (ok ? "started " : "not_started ") + RiftDetector.GetStatusText();
            }
            case "riftstop": RiftDetector.StopIndependent(); return RiftDetector.GetStatusText();
            case "riftstatus": return RiftDetector.GetStatusText();
            case "soulstart": return SoulstoneAutoOpen.Start() ? "started" : "not_started";
            case "soulstop": SoulstoneAutoOpen.Stop(); return "stop_requested";
            case "soulstatus": return SoulstoneAutoOpen.GetStatusText();
#if SOULTEST
            case "soulset":
            {
                if (p.Length > 1)
                {
                    string st = p[1].Trim().ToLowerInvariant();
                    if (st == "normal" || st == "polluted" || st == "material" || st == "gold")
                        AppSettings.I.SoulType = st;
                    if (p.Length > 2) AppSettings.I.SoulAfterFullStore = p[2] == "1";
                    if (p.Length > 3) AppSettings.I.SoulAfterFullProcess = p[3] == "1";
                    AppSettings.Save(Application.StartupPath);
                }
                return "soulset type=" + AppSettings.I.SoulType + " store=" + AppSettings.I.SoulAfterFullStore + " process=" + AppSettings.I.SoulAfterFullProcess;
            }
            case "souldry": SoulstoneAutoOpen.TestDryRun = p.Length > 1 && p[1] == "1"; return "dryrun=" + SoulstoneAutoOpen.TestDryRun;
            case "soulfocus": SoulstoneAutoOpen.TestRetryFocus = p.Length > 1 && p[1] == "1"; return "focusretry=" + SoulstoneAutoOpen.TestRetryFocus;
            case "soulchapter":
            {
                int ch;
                if (p.Length > 1 && int.TryParse(p[1], out ch) && ch >= 0 && ch <= 3)
                {
                    AppSettings.I.SoulChapter = ch;
                    AppSettings.Save(Application.StartupPath);
                }
                return "soulchapter=" + AppSettings.I.SoulChapter;
            }
            case "soulorbprobe": return SoulstoneAutoOpen.DebugOrbProbe(p.Length > 1 ? p[1] : "");
            case "soulinvenprobe": return SoulstoneAutoOpen.DebugInvenProbe(p.Length > 1 ? p[1] : "");
            case "storefiltered":
            {
                if (p.Length < 4) return "usage: storefiltered|category|grade|sprite";
                return "moved=" + WarehouseSorter.RunFiltered(p[1], p[2], p[3]) + " diag=" + WarehouseSorter.LastDiag;
            }
            case "calcselect":
            {
                if (p.Length < 2) return "usage: calcselect|index";
                int ci = int.Parse(p[1]);
                string cs = "";
                Action ca = delegate
                {
                    ShowPage(3);
                    CalculatorPage cp = _pages[3] as CalculatorPage;
                    cs = cp != null ? cp.DebugSelectPlan(ci) : "calc page missing";
                };
                if (InvokeRequired) Invoke(ca); else ca();
                return cs;
            }
            case "autocraftselect":
            {
                if (p.Length < 2) return "usage: autocraftselect|index";
                int ai = int.Parse(p[1]);
                string ar = "";
                Action aa = delegate
                {
                    ShowPage(11);
                    AutoCraftPage ap = _pages[11] as AutoCraftPage;
                    ar = ap != null ? ap.DebugSelectPlan(ai) : "autocraft page missing";
                };
                if (InvokeRequired) Invoke(aa); else aa();
                return ar;
            }
            case "craftprepare": return AutoCraftAuto.DebugPrepare();
            case "craftprobe": return AutoCraftAuto.DebugProbe();
            case "craftdry": AutoCraftAuto.TestNoCraft = p.Length > 1 && p[1] == "1"; return "craft_nocraft=" + AutoCraftAuto.TestNoCraft;
            case "craftcontinue": AutoCraftAuto.TestNoCraftContinue = p.Length > 1 && p[1] == "1"; return "craft_nocraft_continue=" + AutoCraftAuto.TestNoCraftContinue;
            case "craftfocus": AutoCraftAuto.TestRetryFocus = p.Length > 1 && p[1] == "1"; return "craft_focusretry=" + AutoCraftAuto.TestRetryFocus;
            case "craftstop": AutoCraftAuto.Stop(); return "stop_requested";
            case "craftstate": return "craftRunning=" + AutoCraftAuto.Running + " active=" + AutoCraftAuto.Active
                + " waiting=" + AutoCraftAuto.WaitingForMainLoop + " status=" + AutoCraftAuto.GetStatusText()
                + " | soulRunning=" + SoulstoneAutoOpen.Running + " tradeActive=" + TradeShipAuto.Active;
            case "craftuistart":
            {
                AutoCraftPage page = _pages.Count > 11 ? _pages[11] as AutoCraftPage : null;
                if (page == null) return "no auto craft page";
                Action act = delegate { ShowPage(11); page.DebugStartSelected(); };
                if (InvokeRequired) Invoke(act); else act();
                return "uistart requested status=" + AutoCraftAuto.GetStatusText();
            }
            case "craftuistop":
            {
                AutoCraftPage page = _pages.Count > 11 ? _pages[11] as AutoCraftPage : null;
                if (page == null) return "no auto craft page";
                Action act = delegate { page.DebugStop(); };
                if (InvokeRequired) Invoke(act); else act();
                return "uistop requested";
            }
            case "craftseed":
            {
                Action seed = delegate
                {
                    AutoCraftPlanStore.Plans.Clear();
                    AutoCraftPlan p1 = new AutoCraftPlan(); p1.Name = "饰品测试";
                    int[] levels = new int[] { 0, 1, 2, 3, 4 };
                    for (int i = 0; i < levels.Length; i++)
                    {
                        AutoCraftStep s = new AutoCraftStep();
                        s.Kind = "Gear"; s.LevelIndex = levels[i]; s.CategoryIndex = 6; s.Count = 10;
                        p1.Steps.Add(s);
                    }
                    AutoCraftPlanStore.Plans.Add(p1);
                    AutoCraftPlan p2 = new AutoCraftPlan(); p2.Name = "灵魂石测试";
                    AutoCraftStep s2 = new AutoCraftStep();
                    s2.Kind = "Soulstone"; s2.SoulTypeIndex = 0; s2.DifficultyIndex = 0; s2.Count = 5;
                    p2.Steps.Add(s2);
                    AutoCraftStep s3 = new AutoCraftStep();
                    s3.Kind = "Soulstone"; s3.SoulTypeIndex = 1; s3.DifficultyIndex = 3; s3.Count = 20;
                    p2.Steps.Add(s3);
                    AutoCraftPlanStore.Plans.Add(p2);
                    AutoCraftPlanStore.Save();
                    AutoCraftPage page = _pages.Count > 11 ? _pages[11] as AutoCraftPage : null;
                    if (page != null) page.ReloadPlans();
                    ShowPage(11);
                };
                if (InvokeRequired) Invoke(seed); else seed();
                return "seeded 2 test plans";
            }
            case "crafttesttransition":
            {
                AutoCraftPlan plan = new AutoCraftPlan();
                plan.Name = "切换测试";
                AutoCraftStep a = new AutoCraftStep(); a.Kind = "Gear"; a.LevelIndex = 0; a.CategoryIndex = 6; a.Count = 1;
                plan.Steps.Add(a);
                AutoCraftStep b = new AutoCraftStep(); b.Kind = "Gear"; b.LevelIndex = 7; b.CategoryIndex = 0; b.Count = 1;
                plan.Steps.Add(b);
                string msg;
                bool ok = AutoCraftAuto.Start(plan, out msg);
                return "start=" + ok + " " + msg + " status=" + AutoCraftAuto.GetStatusText();
            }
            case "crafttestmulti":
            {
                AutoCraftPlan plan = new AutoCraftPlan();
                plan.Name = "多步测试";
                AutoCraftStep a = new AutoCraftStep(); a.Kind = "Gear"; a.LevelIndex = 0; a.CategoryIndex = 6; a.Count = 5;
                plan.Steps.Add(a);
                AutoCraftStep b = new AutoCraftStep(); b.Kind = "Soulstone"; b.SoulTypeIndex = 0; b.DifficultyIndex = 0; b.Count = 5;
                plan.Steps.Add(b);
                AutoCraftStep c = new AutoCraftStep(); c.Kind = "Gear"; c.LevelIndex = 1; c.CategoryIndex = 0; c.Count = 5;
                plan.Steps.Add(c);
                AutoCraftStep d = new AutoCraftStep(); d.Kind = "Soulstone"; d.SoulTypeIndex = 1; d.DifficultyIndex = 3; d.Count = 5;
                plan.Steps.Add(d);
                string msg;
                bool ok = AutoCraftAuto.Start(plan, out msg);
                return "start=" + ok + " " + msg + " status=" + AutoCraftAuto.GetStatusText();
            }
            case "crafttest":
            {
                if (p.Length < 5) return "usage: crafttest|Gear|level|cat|count 或 crafttest|Soul|soultype|difficulty|count";
                int v1, v2, cnt;
                if (!int.TryParse(p[2], out v1) || !int.TryParse(p[3], out v2) || !int.TryParse(p[4], out cnt))
                    return "bad numbers";
                AutoCraftPlan plan = new AutoCraftPlan();
                plan.Name = "测试方案";
                AutoCraftStep st = new AutoCraftStep();
                string kind = p[1].Trim().ToLowerInvariant();
                if (kind.StartsWith("soul")) { st.Kind = "Soulstone"; st.SoulTypeIndex = v1; st.DifficultyIndex = v2; }
                else { st.Kind = "Gear"; st.LevelIndex = v1; st.CategoryIndex = v2; }
                st.Count = cnt;
                plan.Steps.Add(st);
                string msg;
                bool ok = AutoCraftAuto.Start(plan, out msg);
                return "start=" + ok + " " + msg + " status=" + AutoCraftAuto.GetStatusText();
            }
            case "transferbusy": return TransferBusyReason() ?? "idle";
            case "transferstate":
                return "interval=" + AppSettings.I.IntervalMinutes + " storeInterval=" + AppSettings.I.StoreIntervalMinutes
                    + " storeInMain=" + AppSettings.I.StoreInMainLoop + " soulType=" + AppSettings.I.SoulType
                    + " pages=" + AppSettings.I.PageCount + " plans=" + PlanStore.Plans.Count
                    + " autocraft=" + AutoCraftPlanStore.Plans.Count
                    + " window=" + AppSettings.I.WindowWidth + "x" + AppSettings.I.WindowHeight
                    + " uiScale=" + AppSettings.I.UiScale
                    + " tradeRunning=" + TradeShipAuto.Running;
            case "transferexportlog":
            {
                if (p.Length < 2) return "usage: transferexportlog|dest";
                try { return TransferTools.ExportLog(Application.StartupPath, p[1], LogBox != null ? LogBox.Text : ""); }
                catch (Exception ex) { return "error: " + ex.Message; }
            }
            case "transferexportsettings":
            {
                if (p.Length < 2) return "usage: transferexportsettings|dest";
                try
                {
                    AppSettings.Save(Application.StartupPath);
                    PlanStore.Save();
                    AutoCraftPlanStore.Save();
                    return TransferTools.ExportSettings(Application.StartupPath, p[1]);
                }
                catch (Exception ex) { return "error: " + ex.Message; }
            }
            case "transferexporttemplates":
            {
                if (p.Length < 2) return "usage: transferexporttemplates|dest";
                try { return TransferTools.ExportTemplates(Application.StartupPath, p[1]); }
                catch (Exception ex) { return "error: " + ex.Message; }
            }
            case "transferimporttemplates":
            {
                if (p.Length < 2) return "usage: transferimporttemplates|zip";
                string res = "";
                Action act = delegate
                {
                    string busy = TransferBusyReason();
                    if (busy != null) { res = "busy: " + busy; return; }
                    try
                    {
                        res = TransferTools.ImportTemplates(Application.StartupPath, p[1]);
                        res += TemplateResolution.ForceReload() ? " (reloaded)" : " (reload_failed)";
                    }
                    catch (Exception ex) { res = "error: " + ex.Message; }
                };
                if (InvokeRequired) Invoke(act); else act();
                return res;
            }
            case "transferimportrestart":
            {
                if (p.Length < 2) return "usage: transferimportrestart|settings";
                string path = p[1];
                BeginInvoke((Action)delegate
                {
                    string busy = TransferBusyReason();
                    if (busy != null) { Engine.Log("transferimportrestart busy: " + busy); return; }
                    try { ApplySettingsImportAndRestart(path, false); }
                    catch (Exception ex) { Engine.Log("transferimportrestart error: " + ex.Message); }
                });
                return "scheduled " + path;
            }
#endif
            case "riftclickonce": return RiftDetector.QueueImmediate("命令") ? "queued" : "busy";
            case "riftstep": RiftDetector.MainLoopStep(); return "done";
            case "clicktest": ClickSelfTest(); return "clicktest started";
            case "bag": return BagReport();
            case "wheel":
            {
                IntPtr game = Engine.FindGame(); if (game == IntPtr.Zero) return "no game";
                Rectangle client = Native.ClientOnScreen(game);
                InputSession sess = new InputSession(game);
                if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
                int count = 0;
                try
                {
                    Native.MoveTo(client.X + int.Parse(p[1]), client.Y + int.Parse(p[2]));
                    Thread.Sleep(140);
                    int delta = int.Parse(p[3]); count = int.Parse(p[4]);
                    for (int i = 0; i < count; i++) { Native.Wheel(delta); Thread.Sleep(140); }
                }
                finally { sess.Dispose(); }
                return "wheeled " + count;
            }
            case "altclick":
            {
                IntPtr ag = Engine.FindGame(); if (ag == IntPtr.Zero) return "no game";
                Rectangle ac = Native.ClientOnScreen(ag);
                InputSession asess = new InputSession(ag);
                if (!asess.Focus()) { asess.Dispose(); return "focus failed"; }
                try { asess.ClickWithAlt(ac.X + int.Parse(p[1]), ac.Y + int.Parse(p[2])); }
                finally { asess.Dispose(); }
                return "altclicked";
            }
case "incl": return Processor.DebugSynthesisInclude(int.Parse(p[1]));
case "cubetype": return Processor.DebugSelectCubeType(p[1]);
case "whscan":
{
    int wp = p.Length > 1 ? int.Parse(p[1]) : 4;
    IntPtr wg = Engine.FindGame(); if (wg == IntPtr.Zero) return "no game";
    Rectangle wc = Native.ClientOnScreen(wg);
    InputSession wsess = new InputSession(wg);
    if (!wsess.Focus()) { wsess.Dispose(); return "focus failed"; }
    try
    {
        ColorImage wimg;
        using (Bitmap wbmp = Native.Capture(wc)) wimg = ColorImage.FromBitmap(wbmp);
        MatchHit wwh = Engine.EnsureWarehouseViaMenu(wsess, wc, ref wimg);
        if (wwh.Score < 0.6) return "warehouse not found";
        string wdiag;
        bool wok = Engine.SelectWarehousePage(wsess, wc, wwh, wp, out wdiag);
        if (!wok) return "whpage failed " + wdiag;
        Thread.Sleep(400);
        using (Bitmap b2 = Native.Capture(wc)) wimg = ColorImage.FromBitmap(b2);
        BagScanner.Init(Application.StartupPath, Path.Combine(Application.StartupPath, "templates"));
        List<WarehouseSlotInfo> slots = BagScanner.ScanWarehouse(wimg, wwh);
        if (slots == null) return "scan failed";
        StringBuilder sb = new StringBuilder();
        sb.Append("whpage=" + wp + " wh=" + wwh.X + "," + wwh.Y + " sc=" + wwh.Scale.ToString("0.00") + " slots=" + slots.Count + " :: ");
        foreach (WarehouseSlotInfo sl in slots)
            sb.Append("[r" + sl.Row + "c" + sl.Col + " " + sl.Sprite + " " + sl.Category + "/" + sl.Grade + " s=" + sl.IconScore.ToString("0.00") + (sl.Locked ? " lock" : "") + "] ");
        return sb.ToString();
    }
    catch (Exception ex) { return "error: " + ex.Message; }
    finally { wsess.Dispose(); }
}
case "whpage": { int wp = int.Parse(p[1]); IntPtr wg = Engine.FindGame(); if (wg == IntPtr.Zero) return "no game"; Rectangle wc = Native.ClientOnScreen(wg); InputSession wsess = new InputSession(wg); if (!wsess.Focus()) { wsess.Dispose(); return "focus failed"; } try { ColorImage wimg; using (Bitmap wbmp = Native.Capture(wc)) wimg = ColorImage.FromBitmap(wbmp); MatchHit wwh = Engine.EnsureWarehouseViaMenu(wsess, wc, ref wimg); if (wwh.Score < 0.6) return "warehouse not found"; string wdiag; bool wok = Engine.SelectWarehousePage(wsess, wc, wwh, wp, out wdiag); return "whpage=" + wp + " ok=" + wok + " " + wdiag; } finally { wsess.Dispose(); } }
case "bagmats": { string md; int mn = Engine.CountVisibleBagMaterials(out md); return "materials=" + mn + " " + md; }
case "restarttest": { string rd; bool rok = Engine.RestartGameAndWait(out rd); return "restart=" + rok + " " + rd; }
case "synth1": return "rounds=" + Processor.RunSynthesisProcessing(1) + " diag=" + Processor.LastDiag;
case "synth": return "rounds=" + Processor.RunSynthesisProcessing() + " diag=" + Processor.LastDiag;
case "autocount": return Processor.DebugAutoCount();
case "hover":
    {
        int hx = int.Parse(p[1]), hy = int.Parse(p[2]);
        int ms = p.Length > 3 ? int.Parse(p[3]) : 1500;
        IntPtr hg = Engine.FindGame();
        if (hg == IntPtr.Zero) return "no game";
        Rectangle hc = Native.ClientOnScreen(hg);
        InputSession hs = new InputSession(hg);
        if (!hs.Focus()) { hs.Dispose(); return "focus failed"; }
        try
        {
            Native.HoverTo(hc.X + hx, hc.Y + hy);
            Thread.Sleep(ms);
            string sdir = Path.Combine(Application.StartupPath, "shots");
            Directory.CreateDirectory(sdir);
            string hp = Path.Combine(sdir, "hover_" + hx + "_" + hy + ".png");
            using (Bitmap hb = Native.Capture(hc)) hb.Save(hp);
            return "saved " + hp;
        }
        finally { hs.Dispose(); }
    }
case "autosynth": return "auto=" + Processor.RunAutoSynth() + " diag=" + Processor.LastDiag;
case "processcfg": return "process=" + Processor.RunConfiguredDestroy() + " diag=" + Processor.LastDiag;
case "corrode": return "rounds=" + Processor.RunQualityProcessing("腐蚀") + " diag=" + Processor.LastDiag;
            case "alchemy": return "rounds=" + Processor.RunQualityProcessing("炼金术") + " diag=" + Processor.LastDiag;
            case "sort": return "sort moved=" + WarehouseSorter.Run() + " diag: " + WarehouseSorter.LastDiag;
            case "storeitem": return "store=" + WarehouseSorter.RunFilteredTo(p[1], p[2], p[3], int.Parse(p[4]), p.Length > 5 && p[5] == "1") + " diag: " + WarehouseSorter.LastDiag;
case "sortbagonly": return "sortonly=" + WarehouseSorter.SortBagOnly() + " diag=" + WarehouseSorter.LastDiag;
            case "autopage":
            {
                string apres = "";
                Action apact = delegate { apres = AutoPageReport(); };
                if (InvokeRequired) Invoke(apact); else apact();
                return apres;
            }
            case "catalog":
            {
                string cres = "";
                Action cact = delegate { ShowPage(5); EncyclopediaPage ep = _pages[5] as EncyclopediaPage; cres = ep != null ? ep.DebugReport() : "no catalog"; };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "catalogsearch":
            {
                string cq = p.Length > 1 ? p[1] : "";
                string cc = p.Length > 2 ? p[2] : "";
                string cg = p.Length > 3 ? p[3] : "";
                int cl = p.Length > 4 ? int.Parse(p[4]) : -1;
                string cres = "";
                Action cact = delegate { ShowPage(5); EncyclopediaPage ep = _pages[5] as EncyclopediaPage; cres = ep != null ? ep.DebugSearch(cq, cc, cg, cl) : "no catalog"; };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "catalogreset":
            {
                string cres = "";
                Action cact = delegate { ShowPage(5); EncyclopediaPage ep = _pages[5] as EncyclopediaPage; cres = ep != null ? ep.DebugReset() : "no catalog"; };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "catalogunique":
            {
                bool only = p.Length > 1 && p[1] == "1";
                string cres = "";
                Action cact = delegate { ShowPage(5); EncyclopediaPage ep = _pages[5] as EncyclopediaPage; cres = ep != null ? ep.DebugOnlyUnique(only) : "no catalog"; };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "catalogshowremoved":
            {
                bool show = p.Length > 1 && p[1] == "1";
                string cres = "";
                Action cact = delegate { ShowPage(5); EncyclopediaPage ep = _pages[5] as EncyclopediaPage; cres = ep != null ? ep.DebugShowRemoved(show) : "no catalog"; };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "catalogdetail":
            {
                string id = p.Length > 1 ? p[1] : "";
                string cres = "";
                Action cact = delegate { ShowPage(5); EncyclopediaPage ep = _pages[5] as EncyclopediaPage; cres = ep != null ? ep.DebugDetail(id) : "no catalog"; };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "fixlist": return RecognitionFixes.DebugReport();
            case "fixset":
            {
                if (p.Length < 4) return "usage: fixset|sprite|category|favor(0/1)";
                RecognitionFixes.Set(p[1], p[2], p[3] == "1");
                return RecognitionFixes.DebugReport();
            }
            case "fixclear":
            {
                if (p.Length < 2) return "usage: fixclear|sprite";
                RecognitionFixes.Clear(p[1]);
                return RecognitionFixes.DebugReport();
            }
            case "fixexport":
            {
                if (p.Length < 2) return "usage: fixexport|path";
                bool ok = RecognitionFixes.Export(p[1]);
                return "export=" + ok + " " + RecognitionFixes.DebugReport();
            }
            case "fiximport":
            {
                if (p.Length < 2) return "usage: fiximport|path";
                int added, merged, conflicts;
                string msg = RecognitionFixes.ImportMerge(p[1], out added, out merged, out conflicts);
                return msg + " " + RecognitionFixes.DebugReport();
            }
            case "catalogfixed":
            {
                bool only = p.Length > 1 && p[1] == "1";
                string cres = "";
                Action cact = delegate { ShowPage(5); EncyclopediaPage ep = _pages[5] as EncyclopediaPage; cres = ep != null ? ep.DebugOnlyFixed(only) : "no catalog"; };
                if (InvokeRequired) Invoke(cact); else cact();
                return cres;
            }
            case "stash":
            {
                string sr = "";
                Action sa = delegate { ShowPage(1); StashPage sp = _pages[1] as StashPage; sr = sp != null ? sp.DebugReport() : "no stash"; };
                if (InvokeRequired) Invoke(sa); else sa();
                return sr;
            }
            case "stashdlc":
            {
                bool sv = p.Length > 1 && p[1] == "1";
                string sr = "";
                Action sa = delegate { ShowPage(1); StashPage sp = _pages[1] as StashPage; if (sp != null) { sp.DebugSetWarehouseDlc(sv); sr = sp.DebugReport(); } };
                if (InvokeRequired) Invoke(sa); else sa();
                return sr;
            }
            case "stashpage":
            {
                int si = int.Parse(p[1]);
                string sr = "";
                Action sa = delegate { ShowPage(1); StashPage sp = _pages[1] as StashPage; if (sp != null) { sp.DebugSelectPage(si); sr = sp.DebugReport(); } };
                if (InvokeRequired) Invoke(sa); else sa();
                return sr;
            }
            case "stashtype":
            {
                string st = p[1];
                bool son = p.Length > 2 && p[2] == "1";
                string sr = "";
                Action sa = delegate { ShowPage(1); StashPage sp = _pages[1] as StashPage; if (sp != null) { sp.DebugSetType(st, son); sr = sp.DebugReport(); } };
                if (InvokeRequired) Invoke(sa); else sa();
                return sr;
            }
            case "chest": return "chest=" + Engine.OpenChests();
            case "dlc": return "dlc=" + Engine.DlcMaterialStore();
            case "dry": return "dry=" + Processor.Run(p[1], true) + " diag: " + Processor.LastDiag;
            case "process": return "process=" + Processor.Run(p[1], false) + " diag: " + Processor.LastDiag;
            case "click":
            {
                IntPtr game = Engine.FindGame(); if (game == IntPtr.Zero) return "no game";
                Rectangle client = Native.ClientOnScreen(game);
                InputSession sess = new InputSession(game);
                if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
                try { sess.Click(client.X + int.Parse(p[1]), client.Y + int.Parse(p[2]), p.Length > 3 && p[3] == "right"); }
                finally { sess.Dispose(); }
                return "clicked";
            }
            case "key":
            {
                IntPtr game = Engine.FindGame(); if (game == IntPtr.Zero) return "no game";
                InputSession sess = new InputSession(game);
                if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
                try { Native.KeyTap(byte.Parse(p[1])); }
                finally { sess.Dispose(); }
                return "key sent";
            }
            case "combo":
            {
                IntPtr game = Engine.FindGame(); if (game == IntPtr.Zero) return "no game";
                InputSession sess = new InputSession(game);
                if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
                int mod = int.Parse(p[1]);
                int key = int.Parse(p[2]);
                try
                {
                    Native.keybd_event((byte)mod, 0, 0, UIntPtr.Zero);
                    System.Threading.Thread.Sleep(60);
                    Native.KeyTap((byte)key);
                    System.Threading.Thread.Sleep(60);
                }
                finally
                {
                    Native.keybd_event((byte)mod, 0, 2, UIntPtr.Zero);
                    sess.Dispose();
                }
                return "combo sent";
            }
            default: return "unknown command";
        }
    }

    private string CaptureSelf(string name)
    {
        try
        {
            string dir = Path.Combine(Application.StartupPath, "shots");
            Directory.CreateDirectory(dir);
            using (Bitmap bmp = new Bitmap(Math.Max(1, this.Width), Math.Max(1, this.Height)))
            {
                this.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                string file = Path.Combine(dir, name + ".png");
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                return "saved shots\\" + name + ".png self=" + bmp.Width + "x" + bmp.Height;
            }
        }
        catch (Exception ex) { return "uicapture failed: " + ex.Message; }
    }

    private string CaptureActive(string name)
    {
        try
        {
            Form f = null;
            foreach (Form open in Application.OpenForms)
            {
                if (open != this && open.Visible) { f = open; break; }
            }
            if (f == null) f = Form.ActiveForm;
            if (f == null) return "no active form";
            string dir = Path.Combine(Application.StartupPath, "shots");
            Directory.CreateDirectory(dir);
            using (Bitmap bmp = new Bitmap(Math.Max(1, f.Width), Math.Max(1, f.Height)))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                string file = Path.Combine(dir, name + ".png");
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                return "saved shots\\" + name + ".png active=" + f.Text + " " + bmp.Width + "x" + bmp.Height;
            }
        }
        catch (Exception ex) { return "uiactive failed: " + ex.Message; }
    }

    private string CaptureToFile(string name)
    {
        IntPtr game = Engine.FindGame(); if (game == IntPtr.Zero) return "no game";
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
        try
        {
            Thread.Sleep(350);
            string dir = Path.Combine(Application.StartupPath, "shots");
            Directory.CreateDirectory(dir);
            using (Bitmap bmp = Native.Capture(client)) bmp.Save(Path.Combine(dir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            return "saved shots\\" + name + ".png client=" + client.X + "," + client.Y + " " + client.Width + "x" + client.Height;
        }
        finally { sess.Dispose(); }
    }

    private string BagReport()
    {
        IntPtr game = Engine.FindGame(); if (game == IntPtr.Zero) return "no game";
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
        try
        {
            Thread.Sleep(350);
            ColorImage img;
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            BagScanner.Init(Application.StartupPath, Path.Combine(Application.StartupPath, "templates"));
            double s; int tx, ty; string diag;
            List<BagTile> tiles = BagScanner.Scan(img, out diag, out s, out tx, out ty);
            if (tiles == null) return "bag scan failed: " + diag;
            StringBuilder sb = new StringBuilder();
            sb.Append("tab=" + tx + "," + ty + " scale=" + s.ToString("0.00") + " " + diag + " :: ");
            foreach (BagTile t in tiles)
                sb.Append("r" + t.Row + "c" + t.Col + "=" + t.Sprite + "/" + t.Category + "/" + t.Grade + "/" + t.Score.ToString("0.00") + (t.Locked ? "/LOCK" : "") + " ");
            return sb.ToString();
        }
        finally { sess.Dispose(); }
    }
    // “设置”页手动按钮调用：只读取一次客户区并抓一张图，不点击游戏、不开启循环。
    private string DetectResolutionAndCaptureOnce()
    {
        try
        {
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) return "未找到 TaskBarHero 窗口";
            Rectangle client = Native.ClientOnScreen(game);
            TemplateResolution.SyncIfNeeded();
            string cap;
            using (Bitmap bmp = Native.Capture(client))
            {
                if (bmp == null) cap = "失败";
                else cap = bmp.Width + "x" + bmp.Height;
            }
            string folder = UiGeometry.ResolutionFolderName;
            string folderText = string.IsNullOrEmpty(folder) ? "基准970x892" : folder;
            string res = "client=" + client.Width + "x" + client.Height
                + " 倍率=" + UiGeometry.Factor.ToString("0.000")
                + " 模板=" + folderText + " 抓图=" + cap;
            Engine.Log("分辨率手动检测：" + res);
            return res;
        }
        catch (Exception ex)
        {
            string err = "检测失败：" + ex.Message;
            Engine.Log("分辨率手动检测：" + err);
            return err;
        }
    }

    private void StartResolutionCheck()
    {
        if (_resolutionCheckBusy) return;
        _resolutionCheckBusy = true;
        if (_btnDetectResolution != null) _btnDetectResolution.Enabled = false;
        if (_lblResolutionHint != null) _lblResolutionHint.Text = "检测中：读取当前游戏客户区并抓图一次…";
        ThreadPool.QueueUserWorkItem(delegate
        {
            string res;
            try { res = DetectResolutionAndCaptureOnce(); }
            catch (Exception ex) { res = "检测失败：" + ex.Message; }
            try
            {
                BeginInvoke((Action)delegate
                {
                    _resolutionCheckBusy = false;
                    if (_btnDetectResolution != null) _btnDetectResolution.Enabled = true;
                    if (_lblResolutionHint != null) _lblResolutionHint.Text = res;
                    SetStatus("分辨率检测：" + res);
                });
            }
            catch { _resolutionCheckBusy = false; }
        });
    }

    private string ProbeNow()
    {
        IntPtr game = Engine.FindGame(); if (game == IntPtr.Zero) return "no game";
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = new InputSession(game);
        if (!sess.Focus()) { sess.Dispose(); return "focus failed"; }
        try
        {
            Thread.Sleep(350);
            ColorImage img;
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            string tdir = Path.Combine(Application.StartupPath, "templates");
            double[] sc = new double[] { 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.1, 1.2 };
            Rectangle left = new Rectangle(0, (int)(client.Height * 0.2), (int)(client.Width * 0.72), (int)(client.Height * 0.8));
            Rectangle bottom = new Rectangle((int)(client.Width * 0.15), (int)(client.Height * 0.55), (int)(client.Width * 0.7), (int)(client.Height * 0.45));
            Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
            StringBuilder sb = new StringBuilder();
            sb.Append("client=" + client.Width + "x" + client.Height + " ");
            MatchHit wh = Matcher.Find(img, Tpl.Load(Path.Combine(tdir, "wh_button.png")), left, sc, 4, 2);
            sb.Append("wh=" + wh.Score.ToString("0.00") + "@" + (wh.X + wh.Scale * 0).ToString("0") + "," + wh.Y + " " + wh.Scale.ToString("0.00") + "; ");
            MatchHit ch = Matcher.Find(img, Tpl.Load(Path.Combine(tdir, "chest.png")), bottom, sc, 4, 2);
            sb.Append("chest=" + ch.Score.ToString("0.00") + "; ");
            foreach (string nm in new string[] { "mode_synth", "mode_alchemy", "mode_corrode" })
            {
                MatchHit m = Matcher.Find(img, Tpl.Load(Path.Combine(tdir, nm + ".png")), cube, new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 }, 4, 2);
                sb.Append(nm + "=" + m.Score.ToString("0.00") + "@" + (m.X) + "," + m.Y + " h" + m.H + " s" + m.Scale.ToString("0.00") + "; ");
            }
            MatchHit inc = Matcher.Find(img, Tpl.Load(Path.Combine(tdir, "include_wh.png")), cube, new double[] { 0.95, 1.0, 1.05 }, 4, 2);
            sb.Append("inc=" + inc.Score.ToString("0.00") + "@" + inc.X + "," + inc.Y + " ");
            return sb.ToString();
        }
        finally { sess.Dispose(); }
    }
    public void Log(string msg)
    {
        if (LogBox == null) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action<string>(Log), msg);
            return;
        }
        LogBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine);
    }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Native.SetProcessDPIAware();
        if (args.Length >= 1 && (args[0] == "--live-chest" || args[0] == "--live-dlc" || args[0] == "--live-cycle"))
        {
            Native.SetProcessDPIAware();
            Engine.LoadTemplates(System.IO.Path.Combine(Application.StartupPath, "templates"));
            bool r = false;
            if (args[0] == "--live-chest") r = Engine.OpenChests();
            else if (args[0] == "--live-dlc") r = Engine.DlcMaterialStore();
            else { Engine.OpenChests(); if (AppSettings.I.DlcBought && AppSettings.I.DlcMaterialAutoStore) r = Engine.DlcMaterialStore(); }
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.StartupPath, "live_result.txt"), args[0] + "=" + r);
            return;
        }        if (args.Length >= 2 && args[0] == "--live-process-dry")
        {
            Native.SetProcessDPIAware();
            AppSettings.Load(Application.StartupPath);
            Engine.LoadTemplates(System.IO.Path.Combine(Application.StartupPath, "templates"));
            bool r = Processor.Run(args[1], true);
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.StartupPath, "live_result.txt"), "--live-process-dry " + args[1] + "=" + r + " diag: " + Processor.LastDiag);
            return;
        }
        if (args.Length >= 2 && args[0] == "--live-process")
        {
            Native.SetProcessDPIAware();
            AppSettings.Load(Application.StartupPath);
            Engine.LoadTemplates(System.IO.Path.Combine(Application.StartupPath, "templates"));
            bool r = Processor.Run(args[1]);
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.StartupPath, "live_result.txt"), "--live-process " + args[1] + "=" + r + " diag: " + Processor.LastDiag);
            return;
        }
        if (args.Length >= 1 && args[0] == "--click-test")
        {
            Native.SetProcessDPIAware();
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) { System.IO.File.WriteAllText("clicktest_result.txt", "no game"); return; }
            Rectangle client = Native.ClientOnScreen(game);
            InputSession sess = new InputSession(game);
            bool fg = sess.Focus();
            Thread.Sleep(400);
            Bitmap before = Native.Capture(client);
            int cx = (int)(client.Width * 0.874), cy = (int)(client.Height * 0.642);
            sess.Click(client.X + cx, client.Y + cy, false);
            Thread.Sleep(800);
            Bitmap after = Native.Capture(client);
            int diff = 0;
            for (int yy = Math.Max(0, cy - 30); yy < Math.Min(client.Height, cy + 30); yy++)
                for (int xx = Math.Max(0, cx - 30); xx < Math.Min(client.Width, cx + 120); xx++)
                    if (before.GetPixel(xx, yy).ToArgb() != after.GetPixel(xx, yy).ToArgb()) diff++;
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.StartupPath, "clicktest_result.txt"), "focus=" + fg + " size=" + client.Width + "x" + client.Height + " click=" + cx + "," + cy + " regionDiff=" + diff);
            before.Dispose(); after.Dispose();
            sess.Dispose();
            return;
        }
        if (args.Length >= 3 && args[0] == "--bagtest")
        {
            Native.SetProcessDPIAware();
            BagScanner.Init(Application.StartupPath, Path.Combine(Application.StartupPath, "templates"));
            using (Bitmap bmp = new Bitmap(args[1]))
            {
                ColorImage img = ColorImage.FromBitmap(bmp);
                double s; int tx, ty; string diag;
                List<BagTile> tiles = BagScanner.Scan(img, out diag, out s, out tx, out ty);
                StringBuilder sb = new StringBuilder();
                sb.Append("tab=" + tx + "," + ty + " scale=" + s.ToString("0.00") + " " + diag + Environment.NewLine);
                if (tiles != null)
                    foreach (BagTile t in tiles)
                        sb.AppendLine("r" + t.Row + "c" + t.Col + "  " + t.IconX + "," + t.IconY + "  " + t.Sprite + "  " + t.Category + "  " + t.Grade + "  score=" + t.Score.ToString("0.000") + " n=" + t.SampleCount);
                File.WriteAllText(args[2], sb.ToString());
            }
            return;
        }
        if (args.Length >= 1 && args[0] == "--probe")
        {
            Native.SetProcessDPIAware();
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            IntPtr game = Engine.FindGame();
            if (game == IntPtr.Zero) { System.IO.File.WriteAllText("probe.txt", "no game window"); return; }
            Rectangle client = Native.ClientOnScreen(game);
            sb.AppendLine("client=" + client.X + "," + client.Y + " " + client.Width + "x" + client.Height);
            InputSession sess = new InputSession(game);
            sb.AppendLine("focus=" + sess.Focus());
            Thread.Sleep(400);
            ColorImage img;
            using (Bitmap bmp = Native.Capture(client)) img = ColorImage.FromBitmap(bmp);
            double[] sc = new double[] { 0.35, 0.4, 0.45, 0.5, 0.55, 0.6, 0.65, 0.7, 0.75, 0.8, 0.85, 0.9, 0.95, 1.0, 1.05, 1.1, 1.15, 1.2 };
            string tdir = System.IO.Path.Combine(Application.StartupPath, "templates");
            Rectangle bottom = new Rectangle((int)(client.Width * 0.15), (int)(client.Height * 0.55), (int)(client.Width * 0.7), (int)(client.Height * 0.45));
            Rectangle left = new Rectangle(0, (int)(client.Height * 0.2), (int)(client.Width * 0.72), (int)(client.Height * 0.8));
            Rectangle cube = new Rectangle((int)(client.Width * 0.6), (int)(client.Height * 0.15), (int)(client.Width * 0.4), (int)(client.Height * 0.55));
            foreach (string tf in System.IO.Directory.GetFiles(tdir, "*.png"))
            {
                string nm = System.IO.Path.GetFileNameWithoutExtension(tf);
                Tpl t = Tpl.Load(tf);
                Rectangle reg = left;
                double[] scales = sc;
                if (nm == "chest" || nm == "bag" || nm == "warehouse") { reg = bottom; }
                else if (nm == "mode_synth" || nm == "mode_alchemy" || nm == "mode_corrode" || nm == "include_wh" || nm == "autofill") { reg = cube; scales = new double[] { 0.8, 0.85, 0.9, 0.95, 1.0, 1.05, 1.1, 1.2 }; }
                else if (nm == "cube_title") { reg = cube; scales = new double[] { 0.8, 0.9, 0.95, 1.0, 1.05 }; }
                else if (nm == "wh_button") { reg = left; }
                else if (nm == "hero_title") { reg = new Rectangle((int)(client.Width * 0.25), 0, (int)(client.Width * 0.45), (int)(client.Height * 0.5)); scales = new double[] { 0.9, 1.0, 1.1 }; }
                else { reg = left; scales = new double[] { 0.9, 0.95, 1.0, 1.05, 1.1 }; }
                MatchHit m = Matcher.Find(img, t, reg, scales, 4, 2);
                sb.AppendLine(nm + " score=" + m.Score.ToString("0.000") + " at=" + (m.X + client.X) + "," + (m.Y + client.Y) + " size=" + m.W + "x" + m.H + " scale=" + m.Scale.ToString("0.00"));
            }
            sess.Dispose();
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.StartupPath, "probe.txt"), sb.ToString());
            return;
        }        if (args.Length >= 3 && args[0] == "--testmatch")
        {
            Native.SetProcessDPIAware();
            string outFile = args[3];
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            using (Bitmap bmp = new Bitmap(args[1]))
            {
                ColorImage screen = ColorImage.FromBitmap(bmp);
                double[] scales = new double[] { 0.4, 0.45, 0.5, 0.55, 0.6, 0.65, 0.7, 0.75, 0.8, 0.85, 0.9, 1.0, 1.1, 1.2, 1.3, 1.4, 1.5 };
                foreach (string tf in System.IO.Directory.GetFiles(args[2], "*.png"))
                {
                    Tpl t = Tpl.Load(tf);
                    MatchHit h = Matcher.Find(screen, t, new Rectangle(0, 0, screen.W, screen.H), scales, 4, 2);
                    sb.AppendLine(System.IO.Path.GetFileName(tf) + "  score=" + h.Score.ToString("0.000") + "  at=" + h.X + "," + h.Y + "  size=" + h.W + "x" + h.H + "  scale=" + h.Scale.ToString("0.00"));
                }
            }
            System.IO.File.WriteAllText(outFile, sb.ToString());
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
#if SOULTEST
        if (args.Length >= 2 && args[0] == "--notice-shot")
        {
            using (StartupNoticeForm notice = new StartupNoticeForm())
            {
                notice.Shown += delegate
                {
                    System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
                    timer.Interval = 300;
                    timer.Tick += delegate
                    {
                        timer.Stop();
                        try
                        {
                            using (Bitmap bmp = new Bitmap(notice.Width, notice.Height))
                            {
                                notice.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                                bmp.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                            }
                        }
                        catch (Exception ex)
                        {
                            try { File.WriteAllText(args[1] + ".error.txt", ex.Message); } catch { }
                        }
                        timer.Dispose();
                        notice.Close();
                    };
                    timer.Start();
                };
                notice.ShowDialog();
            }
            return;
        }
#endif
        bool showNotice = true;
#if SOULTEST
        showNotice = Environment.GetEnvironmentVariable("TBH_TEST_SKIP_NOTICE") != "1";
#endif
        if (showNotice)
        {
            using (StartupNoticeForm notice = new StartupNoticeForm())
            {
                if (notice.ShowDialog() != DialogResult.OK) return;
            }
        }
        try
        {
            AppData.Init(Application.StartupPath);
            AppSettings.Load(Application.StartupPath);
            Engine.LoadTemplates(System.IO.Path.Combine(Application.StartupPath, "templates"));
            BagScanner.Init(Application.StartupPath, System.IO.Path.Combine(Application.StartupPath, "templates"));
            IntPtr startupGame = Engine.FindGame();
            if (startupGame != IntPtr.Zero)
                Native.ClientOnScreen(startupGame); // 触发分辨率几何与模板集同步
        }
        catch (Exception ex)
        {
            MessageBox.Show("加载数据失败：" + ex.Message, "TBH 游戏助手", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Application.Run(new MainForm());
    }
}




















