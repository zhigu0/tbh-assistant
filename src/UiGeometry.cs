using System;

// 分辨率适配的几何基准。
// 根 templates 目录存放当前 970x892 基准模板；不同游戏客户区尺寸使用
// templates\<宽>x<高>\ 下的独立模板集。游戏内“窗口缩放”改变客户区尺寸后，
// 助手按尺寸选择模板集，并把匹配到的缩放值换算成实际像素倍率供锚点偏移使用。
public static class UiGeometry
{
    public const int BaseWidth = 970;
    public const int BaseHeight = 892;
    private const double BaseAspect = (double)BaseWidth / (double)BaseHeight;

    private static readonly object Sync = new object();
    private static double _factor = 1.0;
    private static int _clientW;
    private static int _clientH;
    private static int _generation;
    private static string _diag = "未检测游戏窗口，使用 970x892 基准";
    private static bool _uniform = true;

    public static double Factor
    {
        get { lock (Sync) return _factor; }
    }

    public static int ClientWidth
    {
        get { lock (Sync) return _clientW; }
    }

    public static int ClientHeight
    {
        get { lock (Sync) return _clientH; }
    }

    public static int Generation
    {
        get { lock (Sync) return _generation; }
    }

    public static bool IsUniform
    {
        get { lock (Sync) return _uniform; }
    }

    public static string Diagnostic
    {
        get { lock (Sync) return _diag; }
    }

    // 返回按客户区尺寸命名的模板子目录；基准大小或宽高比不一致时返回 null。
    public static string ResolutionFolderName
    {
        get
        {
            lock (Sync)
            {
                if (_clientW < 100 || _clientH < 100 || !_uniform) return null;
                if (Math.Abs(_factor - 1.0) < 0.005) return null;
                return _clientW + "x" + _clientH;
            }
        }
    }

    public static void UpdateFromClient(int width, int height)
    {
        if (width < 100 || height < 100) return;
        double aspect = (double)width / (double)height;
        double factor = (double)height / (double)BaseHeight;
        if (factor < 0.5) factor = 0.5;
        if (factor > 3.0) factor = 3.0;
        bool uniform = Math.Abs(aspect - BaseAspect) <= 0.03;

        lock (Sync)
        {
            bool changed = _clientW != width || _clientH != height
                || Math.Abs(_factor - factor) > 0.0001 || _uniform != uniform;
            _clientW = width;
            _clientH = height;
            _uniform = uniform;
            _factor = uniform ? factor : 1.0;
            _diag = uniform
                ? "client=" + width + "x" + height + " factor=" + _factor.ToString("0.000")
                : "宽高比不匹配，保持基准缩放：client=" + width + "x" + height;
            if (changed) _generation++;
        }
    }

    public static double ToBaseScale(double actualScale)
    {
        double f = Factor;
        if (f < 0.01) return actualScale;
        return actualScale / f;
    }

    public static string Describe()
    {
        lock (Sync)
        {
            return _diag + "; base=" + BaseWidth + "x" + BaseHeight
                + "; folder=" + (ResolutionFolderName ?? "(根目录970x892)")
                + "; generation=" + _generation;
        }
    }
}
