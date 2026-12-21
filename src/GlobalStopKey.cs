using System;
using System.Runtime.InteropServices;
using System.Threading;

// Global F9/F10 watcher. Installed on its own message-pump thread so it does not
// depend on the assistant window having focus or the WinForms UI thread being free.
// The keys are passed through to the foreground application; they are not consumed.
// F9 = stop everything except the trade ship (trade-ship timer must survive).
// F10 = stop only the trade ship; does not touch the main loop/soulstone.
public static class GlobalStopKey
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_F9 = 0x78;
    private const int VK_F10 = 0x79;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    private static HookProc _proc;
    private static IntPtr _hook = IntPtr.Zero;
    private static Thread _thread;
    private static int _started;
    private static volatile bool _installed;
    private static volatile int _lastError;

    // Set by F9 and consumed on the UI thread to stop the auto-loop schedule and queued tasks.
    public static volatile bool AllStopPending;

    public static bool Installed { get { return _installed; } }

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) return;
        _thread = new Thread(HookThread);
        _thread.IsBackground = true;
        _thread.Name = "GlobalF9StopKey";
        _thread.Start();
    }

    private static void HookThread()
    {
        try
        {
            MSG queueProbe;
            PeekMessage(out queueProbe, IntPtr.Zero, 0, 0, 0);
            _proc = HookCallback;
            IntPtr module = GetModuleHandle(null);
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, module, 0);
            if (_hook == IntPtr.Zero)
            {
                _lastError = Marshal.GetLastWin32Error();
                return;
            }
            _installed = true;
            MSG msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex)
        {
            _lastError = ex.HResult;
        }
        finally
        {
            _installed = false;
            if (_hook != IntPtr.Zero)
            {
                try { UnhookWindowsHookEx(_hook); } catch { }
                _hook = IntPtr.Zero;
            }
        }
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    KBDLLHOOKSTRUCT key = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    if (key.vkCode == VK_F9)
                    {
                        Engine.StopRequested = true;
                        Engine.HardStopRequested = true;
                        if (!AllStopPending)
                        {
                            AllStopPending = true;
                            try
                            {
                                MainForm form = MainForm.Instance;
                                if (form != null && form.IsHandleCreated && !form.IsDisposed)
                                    form.BeginInvoke((Action)form.StopAllFromF9);
                            }
                            catch { }
                        }
                    }
                    else if (key.vkCode == VK_F10)
                    {
                        // F10 只停贸易船；不碰 Engine 的 F9 停止标记，也不影响主循环/清灵魂石。
                        try { TradeShipAuto.Stop("F10"); } catch { }
                    }
                }
            }
        }
        catch { }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public static string Describe()
    {
        return "globalF9 hook=" + (_installed ? "installed" : "not-installed")
            + " lastError=" + _lastError
            + " hhook=" + _hook.ToInt64();
    }
}
