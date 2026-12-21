using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr h, bool altTab);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);

    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public INPUTUNION u; }

    public static IntPtr FindWindowByTitle(string part)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate (IntPtr h, IntPtr l)
        {
            if (!IsWindowVisible(h)) return true;
            System.Text.StringBuilder sb = new System.Text.StringBuilder(256);
            GetWindowText(h, sb, 256);
            string t = sb.ToString();
            if (t.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static Rectangle ClientOnScreen(IntPtr h)
    {
        RECT r;
        GetClientRect(h, out r);
        POINT p = new POINT(); p.X = 0; p.Y = 0;
        ClientToScreen(h, ref p);
        Rectangle rect = new Rectangle(p.X, p.Y, r.R - r.L, r.B - r.T);
        try
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(256);
            GetWindowText(h, sb, 256);
            if (sb.ToString().IndexOf("TaskBarHero", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                UiGeometry.UpdateFromClient(rect.Width, rect.Height);
                TemplateResolution.SyncIfNeeded();
            }
        }
        catch { }
        return rect;
    }

    public static Bitmap Capture(Rectangle r)
    {
        // v102 起优先按 TaskBarHero 窗口抓图：窗口被遮挡时也能拿到游戏画面。
        // 如果目标区域不是游戏窗口客户区、窗口最小化或 WGC 初始化失败，自动退回屏幕截图。
        try
        {
            Bitmap wgc = WgcCapture.Capture(r);
            if (wgc != null) return wgc;
        }
        catch { }
        Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(bmp))
            g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
        return bmp;
    }

    private static void SendMouse(uint flags)
    {
        INPUT[] a = new INPUT[1];
        a[0].type = 0;
        a[0].u.mi.dwFlags = flags;
        SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
    }

    public static void MoveTo(int x, int y) { SetCursorPos(x, y); }

    // 真正派发一次绝对鼠标移动（SendInput），让 Unity 的悬停/提示状态刷新。
    // 只 SetCursorPos 时部分界面不会出现悬停图标，因此贸易船的悬停识别必须用这个。
    public static void HoverTo(int x, int y)
    {
        // 绝对坐标 SendInput 在多屏/DPI 偏移下可能落到错误位置；
        // 这里用 SetCursorPos 定位，再发两次相对移动（+1/-1 像素）触发真实悬停消息，最终仍在目标点。
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(25);
        INPUT[] a = new INPUT[1];
        a[0].type = 0;
        a[0].u.mi.dwFlags = 0x0001; // MOUSEEVENTF_MOVE（相对移动）
        a[0].u.mi.dx = 1; a[0].u.mi.dy = 0;
        SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
        System.Threading.Thread.Sleep(18);
        a[0].u.mi.dx = -1; a[0].u.mi.dy = 0;
        SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
        System.Threading.Thread.Sleep(25);
    }

    public static void Wheel(int delta)
    {
        INPUT[] a = new INPUT[1];
        a[0].type = 0;
        a[0].u.mi.dwFlags = 0x0800; // MOUSEEVENTF_WHEEL
        a[0].u.mi.mouseData = unchecked((uint)delta);
        SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
    }
    public static void LeftDown() { SendMouse(0x0002); }
    public static void LeftUp() { SendMouse(0x0004); }
    public static void RightDown() { SendMouse(0x0008); }
    public static void RightUp() { SendMouse(0x0010); }

    private static void SendKey(ushort vk, bool up)
    {
        INPUT[] a = new INPUT[1];
        a[0].type = 1;
        a[0].u.ki.wVk = vk;
        a[0].u.ki.dwFlags = up ? 2u : 0u;
        SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
    }

    public static void KeyTap(byte vk)
    {
        SendKey(vk, false);
        System.Threading.Thread.Sleep(40);
        SendKey(vk, true);
    }

    public static bool FocusWindow(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        if (GetForegroundWindow() == h) return true;
        uint pid;
        uint fgThread = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        uint myThread = GetCurrentThreadId();
        AttachThreadInput(myThread, fgThread, true);
        ShowWindow(h, 9);
        BringWindowToTop(h);
        SetForegroundWindow(h);
        AttachThreadInput(myThread, fgThread, false);
        if (GetForegroundWindow() != h)
        {
            keybd_event(0x12, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(30);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
            System.Threading.Thread.Sleep(50);
            uint gt = GetWindowThreadProcessId(h, out pid);
            AttachThreadInput(myThread, gt, true);
            BringWindowToTop(h);
            SetForegroundWindow(h);
            AttachThreadInput(myThread, gt, false);
        }
        // 某些前台窗口（例如浏览器/PWA 聊天界面）会阻止普通的 SetForegroundWindow；
        // 这里再尝试 SwitchToThisWindow 作为兜底。
        if (GetForegroundWindow() != h)
        {
            try { SwitchToThisWindow(h, true); } catch { }
            System.Threading.Thread.Sleep(150);
        }
        System.Threading.Thread.Sleep(120);
        return GetForegroundWindow() == h;
    }
}

// 一次操作会话：记住当前前台窗口与光标，结束后恢复
public sealed class InputSession : IDisposable
{
    public IntPtr Game;
    public IntPtr PrevFg;
    public Point PrevCursor;
    public bool Focused;

    public InputSession(IntPtr game)
    {
        Game = game;
        PrevFg = Native.GetForegroundWindow();
        Native.POINT p;
        Native.GetCursorPos(out p);
        PrevCursor = new Point(p.X, p.Y);
    }

    public bool Focus()
    {
        for (int i = 0; i < 3; i++)
        {
            Focused = Native.FocusWindow(Game);
            if (Focused) return true;
            System.Threading.Thread.Sleep(250);
        }
        return false;
    }

    public void Click(int sx, int sy, bool right)
    {
        if (Native.GetForegroundWindow() != Game) { Focus(); System.Threading.Thread.Sleep(180); }
        Native.MoveTo(sx, sy);
        System.Threading.Thread.Sleep(90);
        if (right) { Native.RightDown(); System.Threading.Thread.Sleep(40); Native.RightUp(); }
        else { Native.LeftDown(); System.Threading.Thread.Sleep(40); Native.LeftUp(); }
        System.Threading.Thread.Sleep(80);
    }

    public void ClickWithAlt(int sx, int sy)
    {
        Native.MoveTo(sx, sy);
        System.Threading.Thread.Sleep(90);
        Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(50);
        Native.LeftDown(); System.Threading.Thread.Sleep(40); Native.LeftUp();
        System.Threading.Thread.Sleep(50);
        Native.keybd_event(0x12, 0, 2, UIntPtr.Zero);
        System.Threading.Thread.Sleep(80);
    }

    public void Wheel(int delta)
    {
        if (Native.GetForegroundWindow() != Game) { Focus(); System.Threading.Thread.Sleep(150); }
        Native.Wheel(delta);
        System.Threading.Thread.Sleep(140);
    }

    public void SpaceKey()
    {
        Native.KeyTap(0x20);
        System.Threading.Thread.Sleep(200);
    }

    public void Dispose()
    {
        try { Native.SetCursorPos(PrevCursor.X, PrevCursor.Y); } catch { }
        if (PrevFg != IntPtr.Zero && PrevFg != Game)
        {
            try { Native.FocusWindow(PrevFg); } catch { }
        }
    }
}



