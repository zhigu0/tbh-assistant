using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

// 按游戏窗口抓图（Windows Graphics Capture）。
// 和原来的 CopyFromScreen 不同，这里抓的是 TaskBarHero 窗口自己的画面：
// 窗口被其他窗口挡住时仍能拿到游戏内容，也不会把鼠标指针/提示框一起抓进去。
// 调用线程与抓图线程分开；失败时由 Native.Capture 回退到屏幕截图。
public static class WgcCapture
{
    private sealed class Request
    {
        public Rectangle ScreenRect;
        public ManualResetEventSlim Done = new ManualResetEventSlim(false);
        public Bitmap Result;
        public string Error;
        public bool Abandoned;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);
    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software,
        uint flags, int[] featureLevels, uint featureLevelCount, uint sdkVersion,
        out IntPtr device, out int featureLevel, out IntPtr context);
    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, ref Guid iid, out IntPtr result);
        [PreserveSig] int CreateForMonitor(IntPtr monitor, ref Guid iid, out IntPtr result);
    }

    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMemoryBufferByteAccess
    {
        void GetBuffer(out IntPtr buffer, out uint capacity);
    }

    private static readonly BlockingCollection<Request> Queue = new BlockingCollection<Request>();
    private static readonly object ThreadLock = new object();
    private static readonly object RequestLock = new object();
    private static bool _threadStarted;
    private static Thread _thread;

    private static GraphicsCaptureItem _item;
    private static IDirect3DDevice _winrtDevice;
    private static Direct3D11CaptureFramePool _pool;
    private static GraphicsCaptureSession _session;
    private static IntPtr _hwnd;
    private static int _frameW, _frameH;
    private static Bitmap _lastFull;
    private static bool _hasLast;

    // 返回指定屏幕区域的画面；超出游戏窗口、抓取失败或超时返回 null，让调用方回退到屏幕截图。
    public static Bitmap Capture(Rectangle screenRect)
    {
        try
        {
            EnsureWorker();
            Request req = new Request();
            req.ScreenRect = screenRect;
            Queue.Add(req);
            if (!req.Done.Wait(5000))
            {
                lock (req)
                {
                    req.Abandoned = true;
                    if (req.Result != null) { req.Result.Dispose(); req.Result = null; }
                }
                return null;
            }
            lock (req)
            {
                Bitmap r = req.Result;
                req.Result = null;
                return r;
            }
        }
        catch { return null; }
    }

    private static void EnsureWorker()
    {
        lock (ThreadLock)
        {
            if (_threadStarted) return;
            _threadStarted = true;
            _thread = new Thread(WorkerLoop);
            _thread.IsBackground = true;
            _thread.Name = "WgcCapture";
            try { _thread.SetApartmentState(ApartmentState.MTA); } catch { }
            _thread.Start();
        }
    }

    private static void WorkerLoop()
    {
        while (true)
        {
            Request req = null;
            try { req = Queue.Take(); } catch { return; }
            Bitmap result = null;
            string error = null;
            try { result = CaptureForRequest(req.ScreenRect); }
            catch (Exception ex) { error = ex.Message; }
            Complete(req, result, error);
        }
    }

    private static void Complete(Request req, Bitmap result, string error)
    {
        lock (req)
        {
            if (req.Abandoned)
            {
                if (result != null) result.Dispose();
            }
            else
            {
                req.Result = result;
                req.Error = error;
            }
            req.Done.Set();
        }
    }

    private static void DisposeCapture()
    {
        try { if (_session != null) _session.Dispose(); } catch { }
        try { if (_pool != null) _pool.Dispose(); } catch { }
        _session = null; _pool = null;
        if (_lastFull != null) { try { _lastFull.Dispose(); } catch { } _lastFull = null; }
        _hasLast = false;
        _item = null; _winrtDevice = null;
        _hwnd = IntPtr.Zero; _frameW = 0; _frameH = 0;
    }

    private static bool EnsureCapture(IntPtr hwnd)
    {
        if (_pool != null && _item != null && _hwnd == hwnd)
        {
            RECT cr; GetClientRect(hwnd, out cr);
            RECT wr; GetWindowRect(hwnd, out wr);
            int cw = cr.Right - cr.Left, ch = cr.Bottom - cr.Top;
            int ww = wr.Right - wr.Left, wh = wr.Bottom - wr.Top;
            // 游戏内“窗口缩放”会改变窗口尺寸。WGC 会话仍持旧帧池时必须重建，
            // 否则帧尺寸和当前客户区不匹配，会静默回退到屏幕截图（被遮挡时抓到别的窗口）。
            bool frameFits = (_frameW == cw && _frameH == ch) || (_frameW == ww && _frameH == wh);
            if (frameFits) return true;
        }
        DisposeCapture();
        if (hwnd == IntPtr.Zero) return false;

        IntPtr hstr = IntPtr.Zero, factory = IntPtr.Zero, itemPtr = IntPtr.Zero;
        try
        {
            string cls = "Windows.Graphics.Capture.GraphicsCaptureItem";
            int hr = WindowsCreateString(cls, cls.Length, out hstr);
            if (hr != 0) return false;
            Guid iidFactory = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
            hr = RoGetActivationFactory(hstr, ref iidFactory, out factory);
            if (hr != 0) return false;
            IGraphicsCaptureItemInterop interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory);
            Guid iidItem = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            hr = interop.CreateForWindow(hwnd, ref iidItem, out itemPtr);
            if (hr != 0) return false;
            GraphicsCaptureItem item = (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(itemPtr);

            int[] levels = { 0xb000, 0xa100, 0xa000, 0x9300 };
            IntPtr d3dDev, d3dCtx; int fl;
            hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, levels, (uint)levels.Length, 7,
                out d3dDev, out fl, out d3dCtx);
            if (hr != 0) return false;
            Guid iidDxgi = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            IntPtr dxgi; hr = Marshal.QueryInterface(d3dDev, ref iidDxgi, out dxgi);
            if (hr != 0) { Marshal.Release(d3dDev); Marshal.Release(d3dCtx); return false; }
            IntPtr winrtDevPtr; hr = CreateDirect3D11DeviceFromDXGIDevice(dxgi, out winrtDevPtr);
            if (hr != 0)
            {
                Marshal.Release(dxgi); Marshal.Release(d3dDev); Marshal.Release(d3dCtx);
                return false;
            }
            IDirect3DDevice winrtDevice = (IDirect3DDevice)Marshal.GetObjectForIUnknown(winrtDevPtr);
            Marshal.Release(winrtDevPtr); Marshal.Release(dxgi);
            Marshal.Release(d3dDev); Marshal.Release(d3dCtx);

            Windows.Graphics.SizeInt32 sz = item.Size;
            Direct3D11CaptureFramePool pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, sz);
            GraphicsCaptureSession session = pool.CreateCaptureSession(item);
            try { session.IsCursorCaptureEnabled = false; } catch { }
            session.StartCapture();

            _item = item;
            _winrtDevice = winrtDevice;
            _pool = pool;
            _session = session;
            _hwnd = hwnd;
            _frameW = sz.Width;
            _frameH = sz.Height;
            _hasLast = false;
            return true;
        }
        catch
        {
            DisposeCapture();
            return false;
        }
        finally
        {
            if (itemPtr != IntPtr.Zero) { try { Marshal.Release(itemPtr); } catch { } }
            if (factory != IntPtr.Zero) { try { Marshal.Release(factory); } catch { } }
            if (hstr != IntPtr.Zero) { try { WindowsDeleteString(hstr); } catch { } }
        }
    }

    private static Bitmap CaptureForRequest(Rectangle screenRect)
    {
        IntPtr hwnd = Native.FindWindowByTitle("TaskBarHero");
        if (hwnd == IntPtr.Zero) return null;

        RECT cr; GetClientRect(hwnd, out cr);
        POINT cp; cp.X = 0; cp.Y = 0; ClientToScreen(hwnd, ref cp);
        Rectangle client = new Rectangle(cp.X, cp.Y, cr.Right, cr.Bottom);
        UiGeometry.UpdateFromClient(client.Width, client.Height);
        if (screenRect.Width <= 0 || screenRect.Height <= 0) return null;
        if (screenRect.Left < client.Left || screenRect.Top < client.Top ||
            screenRect.Right > client.Right || screenRect.Bottom > client.Bottom) return null;

        if (!EnsureCapture(hwnd)) return null;
        if (_frameW <= 0 || _frameH <= 0) return null;

        // 抓图尺寸可能是客户区，也可能包含非客户区；这里两种都兼容。
        RECT wr; GetWindowRect(hwnd, out wr);
        int winW = wr.Right - wr.Left, winH = wr.Bottom - wr.Top;
        int offX, offY;
        if (_frameW == cr.Right && _frameH == cr.Bottom)
        {
            offX = 0; offY = 0;
        }
        else if (_frameW == winW && _frameH == winH)
        {
            offX = cp.X - wr.Left; offY = cp.Y - wr.Top;
        }
        else return null;

        bool haveLast = _hasLast;
        Direct3D11CaptureFrame frame = WaitLatestFrame(haveLast);
        if (frame != null)
        {
            try
            {
                SoftwareBitmap sb = GetSoftwareBitmap(frame.Surface);
                if (sb != null)
                {
                    try
                    {
                        using (Bitmap full = ConvertSoftwareBitmap(sb))
                        {
                            if (full != null && full.Width == _frameW && full.Height == _frameH)
                            {
                                if (_lastFull != null) { try { _lastFull.Dispose(); } catch { } }
                                _lastFull = (Bitmap)full.Clone();
                                _hasLast = true;
                            }
                        }
                    }
                    finally { sb.Dispose(); }
                }
            }
            finally { frame.Dispose(); }
        }
        if (!_hasLast || _lastFull == null) return null;

        int x = screenRect.Left - client.Left + offX;
        int y = screenRect.Top - client.Top + offY;
        if (x < 0 || y < 0 || x + screenRect.Width > _lastFull.Width || y + screenRect.Height > _lastFull.Height)
            return null;
        return _lastFull.Clone(new Rectangle(x, y, screenRect.Width, screenRect.Height),
            _lastFull.PixelFormat);
    }

    private static Direct3D11CaptureFrame WaitLatestFrame(bool haveLast)
    {
        // 消费掉请求前已经排在池里的旧帧。WGC 只在请求时取帧时，点击/切页后
        // 队列里可能仍是操作前的画面；先清空再等新帧，避免把旧画面当作当前状态。
        while (true)
        {
            Direct3D11CaptureFrame old = null;
            try { old = _pool.TryGetNextFrame(); } catch { break; }
            if (old == null) break;
            try { old.Dispose(); } catch { }
        }

        Stopwatch sw = Stopwatch.StartNew();
        Direct3D11CaptureFrame latest = null;
        long waitFirst = haveLast ? 700 : 3500;
        while (sw.ElapsedMilliseconds < waitFirst)
        {
            Direct3D11CaptureFrame f = null;
            try { f = _pool.TryGetNextFrame(); } catch { break; }
            if (f != null) { latest = f; break; }
            Thread.Sleep(10);
        }
        if (latest == null) return null;

        // 等新帧到达后再收一小段，优先返回最新的画面。
        long drainUntil = sw.ElapsedMilliseconds + 30;
        while (sw.ElapsedMilliseconds < drainUntil)
        {
            Direct3D11CaptureFrame f = null;
            try { f = _pool.TryGetNextFrame(); } catch { break; }
            if (f != null)
            {
                try { latest.Dispose(); } catch { }
                latest = f;
            }
            else Thread.Sleep(5);
        }
        return latest;
    }

    private static SoftwareBitmap GetSoftwareBitmap(IDirect3DSurface surface)
    {
        try
        {
            var op = SoftwareBitmap.CreateCopyFromSurfaceAsync(surface);
            IAsyncInfo info = (IAsyncInfo)op;
            DateTime end = DateTime.Now.AddSeconds(5);
            while (info.Status == AsyncStatus.Started && DateTime.Now < end) Thread.Sleep(10);
            if (info.Status != AsyncStatus.Completed) return null;
            return op.GetResults();
        }
        catch { return null; }
    }

    private static Bitmap ConvertSoftwareBitmap(SoftwareBitmap sb)
    {
        if (sb == null) return null;
        SoftwareBitmap src = sb;
        try
        {
            if (sb.BitmapPixelFormat != BitmapPixelFormat.Bgra8 || sb.BitmapAlphaMode != BitmapAlphaMode.Straight)
            {
                src = SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight);
            }
            int w = src.PixelWidth, h = src.PixelHeight;
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            try
            {
                using (var buf = src.LockBuffer(BitmapBufferAccessMode.Read))
                using (var reference = buf.CreateReference())
                {
                    IMemoryBufferByteAccess access = (IMemoryBufferByteAccess)reference;
                    IntPtr ptr; uint cap;
                    access.GetBuffer(out ptr, out cap);
                    var desc = buf.GetPlaneDescription(0);
                    BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                    try
                    {
                        byte[] srcRow = new byte[desc.Width * 4];
                        byte[] dstRow = new byte[w * 3];
                        for (int y = 0; y < h; y++)
                        {
                            Marshal.Copy(new IntPtr(ptr.ToInt64() + desc.StartIndex + (long)y * desc.Stride), srcRow, 0, desc.Width * 4);
                            for (int x = 0; x < w; x++)
                            {
                                dstRow[x * 3] = srcRow[x * 4];
                                dstRow[x * 3 + 1] = srcRow[x * 4 + 1];
                                dstRow[x * 3 + 2] = srcRow[x * 4 + 2];
                            }
                            Marshal.Copy(dstRow, 0, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), w * 3);
                        }
                    }
                    finally { bmp.UnlockBits(bd); }
                }
                return bmp;
            }
            catch
            {
                try { bmp.Dispose(); } catch { }
                throw;
            }
        }
        finally
        {
            if (!object.ReferenceEquals(src, sb)) { try { src.Dispose(); } catch { } }
        }
    }
}
