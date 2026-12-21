using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// 用户手动纠正识别结果。
// 文件：data/recognition_fixes.json
// 修正只在图标已经匹配成功后覆盖类型，按图标（sprite）生效：
// A/B 变体和不同品质通常共用同一个图标，因此同一种图标会共享同一条类型修正。
// v100 起：类型修正还作为低置信度背包匹配的候选提示，但仅在背包当前最佳低于 0.93 时，
// 用已修正图标在 y-1 复算，且必须达到 0.93 并明显高于当前最佳才切换。
// 不再给任何图标直接加匹配分；旧文件里的 favor 字段仅为兼容保留，不参与识别。
public static class RecognitionFixes
{
    public sealed class Fix
    {
        public string Category;
        public bool Favor; // legacy，不参与图标匹配
    }

    private static readonly object _lock = new object();
    private static Dictionary<string, Fix> _items = new Dictionary<string, Fix>(StringComparer.Ordinal);
    private static string _path;
    private static bool _loaded;
    private static DateTime _mtime = DateTime.MinValue;
    private static DateTime _lastCheck = DateTime.MinValue;

    public static void Init(string baseDir)
    {
        if (string.IsNullOrEmpty(baseDir)) baseDir = System.Windows.Forms.Application.StartupPath;
        string p = Path.Combine(baseDir, "data", "recognition_fixes.json");
        lock (_lock)
        {
            if (_path != p)
            {
                _path = p;
                _loaded = false;
                _mtime = DateTime.MinValue;
            }
            EnsureLoadedLocked(false);
        }
    }

    // 在每次扫描/识别前调用；文件变化不需要重启助手。
    public static void Refresh()
    {
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
        }
    }

    private static void EnsureLoadedLocked(bool force)
    {
        if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
        DateTime now = DateTime.UtcNow;
        if (!force && _loaded && (now - _lastCheck).TotalMilliseconds < 500) return;
        _lastCheck = now;
        DateTime mt = DateTime.MinValue;
        try { if (File.Exists(_path)) mt = File.GetLastWriteTimeUtc(_path); } catch { }
        if (_loaded && !force && mt == _mtime) return;
        _mtime = mt;
        _loaded = true;
        _items.Clear();
        Dictionary<string, Fix> parsed = ReadFixesFile(_path);
        foreach (KeyValuePair<string, Fix> kv in parsed) _items[kv.Key] = kv.Value;
    }

    private static Dictionary<string, Fix> ReadFixesFile(string path)
    {
        Dictionary<string, Fix> res = new Dictionary<string, Fix>(StringComparer.Ordinal);
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return res;
            string txt = File.ReadAllText(path, Encoding.UTF8);
            Dictionary<string, object> root = (Dictionary<string, object>)Json.Parse(txt);
            if (root == null || !root.ContainsKey("items")) return res;
            Dictionary<string, object> items = root["items"] as Dictionary<string, object>;
            if (items == null) return res;
            foreach (KeyValuePair<string, object> kv in items)
            {
                Dictionary<string, object> d = kv.Value as Dictionary<string, object>;
                if (d == null) continue;
                Fix f = new Fix();
                f.Category = Json.Str(d, "category", "");
                f.Favor = Json.Bool(d, "favor", false);
                if (!string.IsNullOrEmpty(f.Category) || f.Favor) res[kv.Key] = f;
            }
        }
        catch
        {
            // 损坏的修正文件不能影响正常识别；当作没有修正。
            res.Clear();
        }
        return res;
    }

    public static string CategoryFor(string sprite, string fallback)
    {
        if (string.IsNullOrEmpty(sprite)) return fallback;
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            Fix f;
            if (_items.TryGetValue(sprite, out f) && f != null && !string.IsNullOrEmpty(f.Category))
                return f.Category;
        }
        return fallback;
    }

    public static bool TryGetCategory(string sprite, out string category)
    {
        category = null;
        if (string.IsNullOrEmpty(sprite)) return false;
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            Fix f;
            if (_items.TryGetValue(sprite, out f) && f != null && !string.IsNullOrEmpty(f.Category))
            {
                category = f.Category;
                return true;
            }
        }
        return false;
    }

    // 返回所有带类型修正的图标名。供背包扫描在低置信度时，用用户已纠正的图标做 y-1 候选复算。
    // 只列举 Category 非空的条目；legacy favor 不参与识别，也不作为候选提示。
    public static List<string> CategoryFixedSprites()
    {
        List<string> res = new List<string>();
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            foreach (KeyValuePair<string, Fix> kv in _items)
            {
                if (kv.Value != null && !string.IsNullOrEmpty(kv.Value.Category)) res.Add(kv.Key);
            }
        }
        return res;
    }

    public static bool HasFix(string sprite)
    {
        if (string.IsNullOrEmpty(sprite)) return false;
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            Fix f;
            if (_items.TryGetValue(sprite, out f) && f != null && (!string.IsNullOrEmpty(f.Category) || f.Favor)) return true;
        }
        return false;
    }

    public static void Set(string sprite, string category, bool favor)
    {
        if (string.IsNullOrEmpty(sprite)) return;
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            Fix f = new Fix();
            f.Category = category ?? "";
            f.Favor = favor;
            if (string.IsNullOrEmpty(f.Category) && !f.Favor) _items.Remove(sprite);
            else _items[sprite] = f;
            SaveLocked();
        }
    }

    public static void Clear(string sprite)
    {
        if (string.IsNullOrEmpty(sprite)) return;
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            _items.Remove(sprite);
            SaveLocked();
        }
    }

    // 导出当前全部修正，供其他人导入/合并。
    public static bool Export(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            try
            {
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["version"] = 1;
                Dictionary<string, object> items = new Dictionary<string, object>();
                foreach (KeyValuePair<string, Fix> kv in _items)
                {
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["category"] = kv.Value.Category ?? "";
                    d["favor"] = kv.Value.Favor;
                    items[kv.Key] = d;
                }
                root["items"] = items;
                File.WriteAllText(path, Json.Stringify(root), Encoding.UTF8);
                return true;
            }
            catch { return false; }
        }
    }

    // 导入并合并另一个人的修正：
    // 新图标直接加入；旧的 favor 字段只做兼容合并，不参与识别；
    // 类型相同则保留；类型冲突保留本地并计数，交由用户复核。
    public static string ImportMerge(string path, out int added, out int merged, out int conflicts)
    {
        added = 0; merged = 0; conflicts = 0;
        if (string.IsNullOrEmpty(path)) return "empty path";
        Dictionary<string, Fix> incoming = ReadFixesFile(path);
        if (incoming.Count == 0) return "导入文件中没有可用的修正";
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            foreach (KeyValuePair<string, Fix> kv in incoming)
            {
                Fix src = kv.Value;
                Fix local;
                if (!_items.TryGetValue(kv.Key, out local))
                {
                    Fix f = new Fix();
                    f.Category = src.Category ?? "";
                    f.Favor = src.Favor;
                    _items[kv.Key] = f;
                    added++;
                    continue;
                }
                bool changed = false;
                if (string.IsNullOrEmpty(local.Category) && !string.IsNullOrEmpty(src.Category))
                {
                    local.Category = src.Category;
                    changed = true;
                }
                else if (!string.IsNullOrEmpty(local.Category) && !string.IsNullOrEmpty(src.Category)
                    && local.Category != src.Category)
                {
                    conflicts++;
                }
                if (src.Favor && !local.Favor)
                {
                    local.Favor = true;
                    changed = true;
                }
                if (changed) merged++;
            }
            SaveLocked();
        }
        return "已合并: 新增 " + added + " 条，更新 " + merged + " 条，类型冲突 " + conflicts + " 条（冲突保留本地类型）";
    }

    private static void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["version"] = 1;
            Dictionary<string, object> items = new Dictionary<string, object>();
            foreach (KeyValuePair<string, Fix> kv in _items)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["category"] = kv.Value.Category ?? "";
                d["favor"] = kv.Value.Favor;
                items[kv.Key] = d;
            }
            root["items"] = items;
            File.WriteAllText(_path, Json.Stringify(root), Encoding.UTF8);
            try { _mtime = File.GetLastWriteTimeUtc(_path); } catch { }
        }
        catch { }
    }

    public static string DebugReport()
    {
        lock (_lock)
        {
            if (_path == null) _path = Path.Combine(System.Windows.Forms.Application.StartupPath, "data", "recognition_fixes.json");
            EnsureLoadedLocked(false);
            StringBuilder sb = new StringBuilder();
            sb.Append("path=").Append(_path).Append(" count=").Append(_items.Count);
            int n = 0;
            foreach (KeyValuePair<string, Fix> kv in _items)
            {
                if (n++ >= 8) break;
                sb.Append(" | ").Append(kv.Key).Append(":").Append(kv.Value.Category)
                  .Append(kv.Value.Favor ? " favor" : "");
            }
            return sb.ToString();
        }
    }
}
