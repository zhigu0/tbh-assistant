using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// 按游戏客户区尺寸管理模板集。
// 根 templates 目录是 970x892 基准模板；其他尺寸使用 templates\<宽>x<高>\。
// 缺少对应目录时，按基准模板高倍率插值生成一套，之后可直接替换其中的图片。
public static class TemplateResolution
{
    private static readonly object Sync = new object();
    private static string _baseDir;
    private static int _syncedGeneration = -1;
    private static bool _syncing;

    public static string BaseDir
    {
        get { lock (Sync) return _baseDir; }
    }

    public static void SetBaseDir(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return;
        string full;
        try { full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar); }
        catch { return; }
        lock (Sync)
        {
            if (!string.Equals(_baseDir, full, StringComparison.OrdinalIgnoreCase))
            {
                _baseDir = full;
                _syncedGeneration = -1;
            }
        }
    }

    public static string CurrentFolder
    {
        get
        {
            lock (Sync)
            {
                if (string.IsNullOrEmpty(_baseDir)) return null;
                string name = UiGeometry.ResolutionFolderName;
                if (string.IsNullOrEmpty(name)) return null;
                return Path.Combine(_baseDir, name);
            }
        }
    }

    // 把基准模板路径替换成当前分辨率模板集中的同名文件。
    // 如果目录或文件不存在，就按当前客户区倍率从基准模板生成后再返回。
    public static string ResolvePath(string path)
    {
        try
        {
            string baseDir;
            string folderName;
            lock (Sync)
            {
                baseDir = _baseDir;
                folderName = UiGeometry.ResolutionFolderName;
            }
            if (string.IsNullOrEmpty(baseDir) || string.IsNullOrEmpty(folderName)) return path;

            string full = Path.GetFullPath(path);
            string reqDir = Path.GetDirectoryName(full);
            if (!string.Equals(reqDir, baseDir, StringComparison.OrdinalIgnoreCase)) return path;

            string folderDir = Path.Combine(baseDir, folderName);
            string target = Path.Combine(folderDir, Path.GetFileName(full));
            if (!File.Exists(target))
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(folderDir);
                    if (!File.Exists(target))
                        ScaleFile(full, target, UiGeometry.Factor);
                }
            }
            return File.Exists(target) ? target : path;
        }
        catch { return path; }
    }

    public static bool ForceReload()
    {
        lock (Sync) { _syncedGeneration = -1; }
        SyncIfNeeded();
        lock (Sync)
        {
            return !string.IsNullOrEmpty(_baseDir) && _syncedGeneration == UiGeometry.Generation;
        }
    }

    public static void SyncIfNeeded()
    {
        lock (Sync)
        {
            if (_syncing || string.IsNullOrEmpty(_baseDir)) return;
            int gen = UiGeometry.Generation;
            if (_syncedGeneration == gen) return;
            _syncing = true;
            try
            {
                string folderName = UiGeometry.ResolutionFolderName;
                if (!string.IsNullOrEmpty(folderName))
                    EnsureFolder(_baseDir, folderName, UiGeometry.Factor);

                // 静态模板字段和懒加载缓存都要切到新模板集。
                Engine.LoadTemplates(_baseDir);
                BagScanner.ResetTemplateCaches();
                SoulstoneAutoOpen.ResetTemplateCaches();
                TradeShipAuto.ResetTemplateCaches();
                AutoCraftAuto.ResetTemplateCaches();
                _syncedGeneration = gen;
            }
            catch
            {
                // 模板生成或重载失败时保持基准模板，Matcher 会按需平滑缩放兜底。
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    private static void EnsureFolder(string baseDir, string folderName, double factor)
    {
        string folderDir = Path.Combine(baseDir, folderName);
        Directory.CreateDirectory(folderDir);
        foreach (string src in Directory.GetFiles(baseDir, "*.png"))
        {
            string target = Path.Combine(folderDir, Path.GetFileName(src));
            if (!File.Exists(target))
                ScaleFile(src, target, factor);
        }
    }

    private static void ScaleFile(string srcPath, string dstPath, double factor)
    {
        using (Bitmap src = new Bitmap(srcPath))
        {
            int w = Math.Max(3, (int)Math.Round(src.Width * factor));
            int h = Math.Max(3, (int)Math.Round(src.Height * factor));
            using (Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(dst))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, w, h));
                }
                dst.Save(dstPath, ImageFormat.Png);
            }
        }
    }

    public static string Describe()
    {
        lock (Sync)
        {
            return "baseDir=" + (_baseDir ?? "(未初始化)")
                + "; folder=" + (CurrentFolder ?? "(基准根目录)")
                + "; syncedGeneration=" + _syncedGeneration
                + "; geometry=" + UiGeometry.Describe();
        }
    }
}
