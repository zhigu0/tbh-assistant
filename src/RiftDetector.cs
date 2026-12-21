using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;

// 闪耀裂隙入口检测。入口出现在战斗画面左下角 HUD：
// 左侧是亮青色漩涡，右侧是金色闪电。这里不依赖固定模板背景，
// 而是按颜色连通块找“金色闪电 + 左侧亮青色漩涡”的组合，因此对黑底/蓝底/不同缩放更稳。
public static class RiftDetector
{
    public sealed class Candidate
    {
        public bool Found;
        public int X, Y, W, H;
        public int Area;
        public int PortalPixels;
        public bool CountLabel;
        public double Aspect;
        public double Fill;
    }

    private sealed class AttemptResult
    {
        public bool Found;
        public bool Clicked;
        public bool VerifiedGone;
        public Candidate Candidate;
        public string Message = "";
    }

    private static readonly object StateLock = new object();
    private static readonly Stopwatch ActiveWatch = new Stopwatch();
    private static volatile bool _running;
    private static volatile bool _cancel;
    private static volatile bool _waitingForMainLoop;
    private static volatile bool _immediateRunning;
    private static int _durationMinutes = 30;

    public static bool IndependentRunning { get { return _running; } }
    public static bool ImmediateRunning { get { return _immediateRunning; } }

    public static string GetStatusText()
    {
        if (!_running) return "独立检测：未运行";
        if (_cancel) return "独立检测：正在停止…";
        if (_waitingForMainLoop) return "独立检测：等待主循环结束…";
        TimeSpan total = TimeSpan.FromMinutes(Math.Max(1, _durationMinutes));
        TimeSpan rem = total - ActiveWatch.Elapsed;
        if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
        return "独立检测中 · 剩余 " + ((int)rem.TotalMinutes).ToString("00") + ":" + rem.Seconds.ToString("00");
    }

    public static bool StartIndependent(int minutes)
    {
        if (minutes < 1) minutes = 30;
        if (minutes > 1440) minutes = 1440;
        lock (StateLock)
        {
            if (_running) return false;
            _durationMinutes = minutes;
            _running = true;
            _cancel = false;
            _waitingForMainLoop = false;
            ActiveWatch.Reset();
            Engine.ResetStop();
            Engine.ClearHardStop();
        }
        Engine.Log("裂隙检测：独立检测开始，时长 " + minutes + " 分钟；主循环运行时自动等待。");
        Thread t = new Thread(IndependentWorker);
        t.IsBackground = true;
        t.Name = "RiftDetector";
        t.Start();
        return true;
    }

    public static void StopIndependent()
    {
        lock (StateLock)
        {
            if (!_running || _cancel) return;
            _cancel = true;
        }
        Engine.Log("裂隙检测：正在停止独立检测…");
    }

    private static void IndependentWorker()
    {
        string reason = "stopped";
        try
        {
            while (!_cancel)
            {
                if (Engine.ShouldStop())
                {
                    reason = "f9";
                    break;
                }
                if (MainForm.MainLoopActiveNow)
                {
                    if (!_waitingForMainLoop)
                    {
                        _waitingForMainLoop = true;
                        if (ActiveWatch.IsRunning) ActiveWatch.Stop();
                        Engine.Log("裂隙检测：主循环正在运行，独立检测等待主循环结束。");
                    }
                    Thread.Sleep(350);
                    continue;
                }
                if (_waitingForMainLoop)
                {
                    _waitingForMainLoop = false;
                    if (!ActiveWatch.IsRunning) ActiveWatch.Start();
                    Engine.Log("裂隙检测：主循环已结束，独立检测继续。");
                }
                if (!ActiveWatch.IsRunning) ActiveWatch.Start();
                if (ActiveWatch.Elapsed.TotalMinutes >= Math.Max(1, _durationMinutes))
                {
                    reason = "timeout";
                    break;
                }
                AttemptResult res = null;
                lock (Engine.AutomationGate)
                {
                    if (_cancel) break;
                    if (MainForm.MainLoopActiveNow) continue;
                    res = Attempt(false);
                }
                if (res != null && res.Found)
                {
                    Engine.Log("裂隙检测：" + res.Message);
                    Thread.Sleep(1400);
                }
                else
                {
                    Thread.Sleep(1000);
                }
            }
        }
        catch (Exception ex)
        {
            reason = "error";
            Engine.Log("裂隙检测异常：" + ex.Message);
        }
        finally
        {
            try { ActiveWatch.Stop(); } catch { }
            _running = false;
            _waitingForMainLoop = false;
            _cancel = false;
            if (reason == "timeout")
                Engine.Log("裂隙检测：独立检测时长 " + _durationMinutes + " 分钟已到，自动停止。");
            else if (reason == "f9")
                Engine.Log("裂隙检测：收到 F9，独立检测已停止。");
            else if (reason == "error")
                Engine.Log("裂隙检测：独立检测因异常停止。");
            else
                Engine.Log("裂隙检测：独立检测已停止。");
        }
    }

    // 主循环最后一步：只做一次检测/点击，不计独立检测时长。
    // 调用方（Engine.RunCycleOnce）已经持有 AutomationGate，此处不再加锁。
    public static void MainLoopStep()
    {
        AttemptResult res = Attempt(true);
        Engine.Log("主循环裂隙检测：" + res.Message);
    }

    // “立即检测一次”按钮/调试命令使用；主循环和独立检测运行时都不抢输入。
    public static string ImmediateOnce()
    {
        if (IndependentRunning) return "独立检测正在运行，跳过立即检测";
        if (MainForm.MainLoopActiveNow) return "主循环正在运行，跳过立即检测";
        lock (Engine.AutomationGate)
        {
            if (IndependentRunning) return "独立检测正在运行，跳过立即检测";
            if (MainForm.MainLoopActiveNow) return "主循环正在运行，跳过立即检测";
            AttemptResult res = Attempt(true);
            return res.Message;
        }
    }

    public static bool QueueImmediate(string source)
    {
        if (_immediateRunning) return false;
        _immediateRunning = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string msg;
            try { msg = ImmediateOnce(); }
            catch (Exception ex) { msg = "异常：" + ex.Message; }
            finally { _immediateRunning = false; }
            Engine.Log("裂隙检测（" + source + "）：" + msg);
        });
        return true;
    }

    // 调试用：对给定图片只检测，不点击；用于离线校验素材/误报。
    public static string DebugImage(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "missing image";
        try
        {
            using (Bitmap bmp = new Bitmap(path))
            {
                ColorImage img = ColorImage.FromBitmap(bmp);
                Candidate c = FindRift(img);
                if (c == null || !c.Found) return "found=false size=" + img.W + "x" + img.H;
                return "found=true x=" + c.X + " y=" + c.Y + " w=" + c.W + " h=" + c.H +
                       " area=" + c.Area + " portal=" + c.PortalPixels + " label=" + c.CountLabel +
                       " aspect=" + c.Aspect.ToString("0.00") + " fill=" + c.Fill.ToString("0.00") +
                       " size=" + img.W + "x" + img.H;
            }
        }
        catch (Exception ex) { return "error=" + ex.Message; }
    }

    // 调试用：观察指定秒数，不做任何点击；记录稳定候选（两帧确认）的次数和位置。
    public static string DebugWatch(int seconds)
    {
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) return "no game";
        if (seconds < 1) seconds = 1;
        if (seconds > 120) seconds = 120;
        Rectangle client = Native.ClientOnScreen(game);
        DateTime end = DateTime.Now.AddSeconds(seconds);
        int scans = 0, detected = 0, stable = 0;
        string events = "";
        while (DateTime.Now < end)
        {
            Candidate c1 = CaptureAndScan(client);
            scans++;
            if (c1 != null && c1.Found)
            {
                detected++;
                Thread.Sleep(260);
                Candidate c2 = CaptureAndScan(client);
                scans++;
                if (c2 != null && c2.Found && Stable(c1, c2))
                {
                    stable++;
                    events += " [" + c2.X + "," + c2.Y + " " + c2.W + "x" + c2.H + " portal=" + c2.PortalPixels + "]";
                }
            }
            Thread.Sleep(450);
        }
        return "watch=" + seconds + "s scans=" + scans + " detectedFrames=" + detected +
               " stableEvents=" + stable + " client=" + client.Width + "x" + client.Height + " events:" + events;
    }

    // 调试用：只扫描，不点击。focus=true 时先聚焦游戏再扫描。
    public static string DebugProbe(bool focus)
    {
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) return "no game";
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = null;
        try
        {
            if (focus)
            {
                sess = new InputSession(game);
                if (!sess.Focus()) return "focus failed";
                Thread.Sleep(250);
            }
            Candidate c = CaptureAndScan(client);
            if (c == null || !c.Found)
                return "found=false client=" + client.Width + "x" + client.Height;
            return "found=true x=" + c.X + " y=" + c.Y + " w=" + c.W + " h=" + c.H +
                   " area=" + c.Area + " portal=" + c.PortalPixels + " label=" + c.CountLabel +
                   " aspect=" + c.Aspect.ToString("0.00") + " fill=" + c.Fill.ToString("0.00") +
                   " client=" + client.Width + "x" + client.Height;
        }
        finally
        {
            if (sess != null) sess.Dispose();
        }
    }

    private static AttemptResult Attempt(bool focusFirst)
    {
        AttemptResult res = new AttemptResult();
        IntPtr game = Engine.FindGame();
        if (game == IntPtr.Zero) { res.Message = "未找到游戏窗口"; return res; }
        Rectangle client = Native.ClientOnScreen(game);
        InputSession sess = null;
        try
        {
            if (focusFirst)
            {
                sess = new InputSession(game);
                if (!sess.Focus()) { res.Message = "无法把游戏窗口切到前台"; return res; }
                Thread.Sleep(180);
            }
            Candidate c1 = CaptureAndScan(client);
            if (c1 == null || !c1.Found) { res.Message = "未发现裂隙入口"; return res; }
            Thread.Sleep(260);
            Candidate c2 = CaptureAndScan(client);
            if (c2 == null || !c2.Found || !Stable(c1, c2))
            {
                res.Message = "检测到疑似闪耀，但未持续出现，忽略";
                return res;
            }
            if (sess == null)
            {
                sess = new InputSession(game);
                if (!sess.Focus()) { res.Message = "无法把游戏窗口切到前台"; return res; }
                Thread.Sleep(160);
            }
            int cx = client.X + c2.X + c2.W / 2;
            int cy = client.Y + c2.Y + c2.H / 2;
            sess.Click(cx, cy, false);
            res.Found = true;
            res.Clicked = true;
            res.Candidate = c2;
            res.Message = "发现裂隙入口 (" + c2.X + "," + c2.Y + " " + c2.W + "x" + c2.H +
                          "，portal=" + c2.PortalPixels + ")，已点击";
            Thread.Sleep(900);
            Candidate c3 = CaptureAndScan(client);
            if (c3 != null && c3.Found)
            {
                Thread.Sleep(800);
                c3 = CaptureAndScan(client);
            }
            if (c3 == null || !c3.Found)
            {
                res.VerifiedGone = true;
                res.Message += "，并确认闪电消失。";
            }
            else
            {
                res.Message += "，但点击后闪电仍然可见。";
            }
            return res;
        }
        catch (Exception ex)
        {
            res.Message = "异常：" + ex.Message;
            return res;
        }
        finally
        {
            if (sess != null) sess.Dispose();
        }
    }

    private static bool Stable(Candidate a, Candidate b)
    {
        int ax = a.X + a.W / 2, ay = a.Y + a.H / 2;
        int bx = b.X + b.W / 2, by = b.Y + b.H / 2;
        int tolX = Math.Max(10, Math.Max(a.W, a.H));
        int tolY = Math.Max(10, Math.Max(a.W, a.H));
        return Math.Abs(ax - bx) <= tolX && Math.Abs(ay - by) <= tolY;
    }

    private static Candidate CaptureAndScan(Rectangle client)
    {
        using (Bitmap bmp = Native.Capture(client))
        {
            if (bmp == null) return null;
            ColorImage img = ColorImage.FromBitmap(bmp);
            return FindRift(img);
        }
    }

    private static bool IsGold(int r, int g, int b)
    {
        return r > 190 && g > 110 && b < 170 && (r - b) > 65;
    }

    private static bool IsPortalBright(int r, int g, int b)
    {
        return r > 65 && g > 145 && b > 165 && b >= r && (r + g + b) > 390;
    }

    private static bool IsWhiteText(int r, int g, int b)
    {
        int mx = Math.Max(r, Math.Max(g, b));
        int mn = Math.Min(r, Math.Min(g, b));
        return mn > 150 && (mx - mn) < 55;
    }

    // 入口上方应有三个对齐的小白字（例如 1/3）：数字、斜杠、3。
    // 仅做形状/对齐确认，不读取具体是 1/6、2/6 还是 6/6；天赋可把上限提高到 6。
    private static bool HasCountLabel(ColorImage img, int cx, int cy, int cw, int ch)
    {
        int xa = Math.Max(0, cx - (int)(ch * 0.25));
        int xb = Math.Min(img.W - 1, cx + cw + (int)(ch * 0.5));
        int ya = Math.Max(0, cy - ch);
        int yb = Math.Min(img.H - 1, cy);
        if (xb <= xa || yb <= ya) return false;

        int rw = xb - xa + 1, rh = yb - ya + 1;
        bool[] seen = new bool[rw * rh];
        List<int> gx = new List<int>();
        List<int> gy = new List<int>();
        List<int> gh = new List<int>();
        List<int> gw = new List<int>();

        for (int y = 0; y < rh; y++)
        {
            for (int x = 0; x < rw; x++)
            {
                int local = y * rw + x;
                if (seen[local]) continue;
                int gi = (ya + y) * img.W + (xa + x);
                if (!IsWhiteText(img.R[gi], img.G[gi], img.B[gi])) continue;
                Stack<int> stack = new Stack<int>();
                stack.Push(local);
                seen[local] = true;
                int minX = x, maxX = x, minY = y, maxY = y, area = 0;
                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    int yy = cur / rw, xx = cur - yy * rw;
                    area++;
                    if (xx < minX) minX = xx;
                    if (xx > maxX) maxX = xx;
                    if (yy < minY) minY = yy;
                    if (yy > maxY) maxY = yy;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = yy + dy;
                        if (ny < 0 || ny >= rh) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = xx + dx;
                            if (nx < 0 || nx >= rw) continue;
                            int ni = ny * rw + nx;
                            if (seen[ni]) continue;
                            int ii = (ya + ny) * img.W + (xa + nx);
                            if (!IsWhiteText(img.R[ii], img.G[ii], img.B[ii])) continue;
                            seen[ni] = true;
                            stack.Push(ni);
                        }
                    }
                }
                int ww = maxX - minX + 1;
                int hh = maxY - minY + 1;
                if (area < 3) continue;
                if (hh < Math.Max(2, (int)(ch * 0.10))) continue;
                if (hh > ch * 0.42) continue;
                if (ww > ch * 0.30) continue;
                if (hh <= ww) continue; // 小字整体应比宽度高（排除小方点）
                gx.Add(minX); gy.Add(minY); gw.Add(ww); gh.Add(hh);
            }
        }

        if (gx.Count < 3) return false;
        int tol = Math.Max(2, (int)(ch * 0.08));
        for (int i = 0; i < gx.Count; i++)
        {
            for (int j = i + 1; j < gx.Count; j++)
            {
                for (int k = j + 1; k < gx.Count; k++)
                {
                    int minTop = Math.Min(gy[i], Math.Min(gy[j], gy[k]));
                    int maxTop = Math.Max(gy[i], Math.Max(gy[j], gy[k]));
                    int minH = Math.Min(gh[i], Math.Min(gh[j], gh[k]));
                    int maxH = Math.Max(gh[i], Math.Max(gh[j], gh[k]));
                    if (maxTop - minTop <= tol && maxH - minH <= tol) return true;
                }
            }
        }
        return false;
    }

    // 找左下区域中“金色闪电 + 左侧亮青色漩涡”的候选。
    // 目标坐标示例（970x892 客户区）：闪电 x≈344~363, y≈792~821。
    // 限制在客户区左侧 45%，避开战斗角色区域的黄色/蓝色技能特效。
    private static Candidate FindRift(ColorImage img)
    {
        Candidate best = new Candidate();
        if (img == null) return best;
        int xEnd = Math.Min(img.W, (int)(img.W * 0.45));
        int yStart = Math.Max(0, (int)(img.H * 0.65));
        bool[] seen = new bool[img.W * img.H];

        for (int y = yStart; y < img.H; y++)
        {
            for (int x = 0; x < xEnd; x++)
            {
                int idx = y * img.W + x;
                if (seen[idx]) continue;
                if (!IsGold(img.R[idx], img.G[idx], img.B[idx])) continue;

                Stack<int> stack = new Stack<int>();
                stack.Push(idx);
                seen[idx] = true;
                int minX = x, maxX = x, minY = y, maxY = y, area = 0;
                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    area++;
                    int cy = cur / img.W, cx = cur - cy * img.W;
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = cy + dy;
                        if (ny < yStart || ny >= img.H) continue;
                        int row = ny * img.W;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = cx + dx;
                            if (nx < 0 || nx >= xEnd) continue;
                            int ni = row + nx;
                            if (seen[ni] || !IsGold(img.R[ni], img.G[ni], img.B[ni])) continue;
                            seen[ni] = true;
                            stack.Push(ni);
                        }
                    }
                }

                int w = maxX - minX + 1;
                int h = maxY - minY + 1;
                if (area < 30 || w < 4 || h < 10) continue;
                double aspect = h / (double)w;
                double fill = area / (double)(w * h);
                if (aspect < 1.05 || aspect > 2.6 || fill < 0.18 || fill > 0.65) continue;
                if (h > img.H * 0.2) continue;

                int pxs = Math.Max(0, minX - (int)(h * 1.7));
                int pxe = minX - 1;
                int pys = Math.Max(0, minY - (int)(h * 0.4));
                int pye = Math.Min(img.H - 1, maxY + (int)(h * 0.4));
                int portal = 0;
                if (pxe >= pxs)
                {
                    for (int yy = pys; yy <= pye; yy++)
                    {
                        int row = yy * img.W;
                        for (int xx = pxs; xx <= pxe; xx++)
                        {
                            int ii = row + xx;
                            if (IsPortalBright(img.R[ii], img.G[ii], img.B[ii])) portal++;
                        }
                    }
                }
                int needPortal = Math.Max(25, (int)(area * 0.4));
                if (portal < needPortal) continue;
                // 关键防误判：真正入口上方有白色“数字/数字”计数文字（如 1/6、3/3），
                // 战斗中的黄色闪电/伤害数字没有这组对齐的小字。
                if (!HasCountLabel(img, minX, minY, w, h)) continue;
                if (!best.Found || portal > best.PortalPixels || (portal == best.PortalPixels && area > best.Area))
                {
                    best.Found = true;
                    best.X = minX; best.Y = minY; best.W = w; best.H = h;
                    best.Area = area; best.PortalPixels = portal;
                    best.CountLabel = true;
                    best.Aspect = aspect; best.Fill = fill;
                }
            }
        }
        return best;
    }
}
