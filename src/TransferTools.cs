using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

// 设置页“备份 / 分享”功能的后端：日志、设置包、模板包。
// 只处理文件和 JSON，不直接操作界面；导入后的重启和模板热重载由 MainForm 调用方处理。
public static class TransferTools
{
    private const string SettingsFormat = "TBH_ASSISTANT_SETTINGS";
    private const int SettingsFormatVersion = 1;

    // 这些是本机/运行状态或显示校准，不属于可携带的功能设置：
    // 窗口尺寸、仓库识别缩放缓存、贸易船的运行状态和内部计时。
    private static readonly HashSet<string> LocalOnlyKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "uiScale", "windowWidth", "windowHeight", "windowMaximized",
        "tradeShipRunning", "tradeShipNextCheckUtc"
    };

    // 用于识别旧版 config.json 是否像本助手的设置文件。
    private static readonly HashSet<string> KnownConfigKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "intervalMinutes", "storeIntervalMinutes", "storeInMainLoop", "chestDetectEnabled",
        "processAfterStore", "dlcBought", "dlcMaterialAutoStore", "warehouseDlcBought",
        "legacyQualityProcessing", "uiScale", "windowWidth", "windowHeight", "windowMaximized",
        "riftInMainLoop", "riftLostProtection", "riftDurationMinutes",
        "tradeShipRunning", "tradeShipNextCheckUtc", "tradeLibraryPage", "tradeItemMode", "tradeShipDlcBought",
        "soulAfterFullStore", "soulAfterFullProcess", "autoCraftAfterFullStore", "autoCraftAfterFullProcess",
        "soulType", "soulChapter", "gearProcess", "accProcess", "materialProcess",
        "reliquaryProcess", "relicProcess", "pages"
    };

    private sealed class SettingsInput
    {
        public bool IsPackage;
        public int FormatVersion;
        public Dictionary<string, object> Config;
        public bool HasPlans;
        public Dictionary<string, object> Plans;
        public bool HasAutoCraft;
        public Dictionary<string, object> AutoCraft;
        public readonly List<string> Warnings = new List<string>();
    }

    // ---------------- 日志 ----------------

    public static string ExportLog(string baseDir, string destPath, string displayedText)
    {
        string logPath = Path.Combine(baseDir, "app_log.txt");
        byte[] data = null;
        bool fromWindow = false;
        if (!string.IsNullOrEmpty(displayedText))
        {
            data = new UTF8Encoding(true).GetBytes(displayedText);
            fromWindow = true;
        }
        else
        {
            try
            {
                if (File.Exists(logPath))
                {
                    using (FileStream fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        fs.CopyTo(ms);
                        data = ms.ToArray();
                    }
                }
            }
            catch { data = null; }
        }
        if (data == null || data.Length == 0) throw new Exception("当前日志窗口为空，也没有找到 app_log.txt。");

        string fullLog = Path.GetFullPath(logPath);
        string fullDest = Path.GetFullPath(destPath);
        if (string.Equals(fullLog, fullDest, StringComparison.OrdinalIgnoreCase))
            throw new Exception("导出文件名不能与正在使用的 app_log.txt 相同。");
        WriteBytesAtomic(destPath, data);
        return fromWindow ? "已导出当前日志窗口（" + FormatSize(data.Length) + "）。"
            : "已导出自 app_log.txt（" + FormatSize(data.Length) + "）。";
    }

    // ---------------- 设置 ----------------

    public static string ExportSettings(string baseDir, string destPath)
    {
        string configPath = Path.Combine(baseDir, "config.json");
        if (!File.Exists(configPath)) throw new Exception("未找到 config.json，无法导出设置。");
        Dictionary<string, object> source = ReadJsonDict(configPath, "config.json");
        Dictionary<string, object> config = new Dictionary<string, object>();
        foreach (KeyValuePair<string, object> kv in source)
        {
            if (LocalOnlyKeys.Contains(kv.Key)) continue;
            config[kv.Key] = kv.Value;
        }
        Dictionary<string, object> plans = ReadPlanFile(Path.Combine(baseDir, "plans.json"), "plans.json", true);
        Dictionary<string, object> autocraft = ReadPlanFile(Path.Combine(baseDir, "autocraftplans.json"), "autocraftplans.json", true);

        Dictionary<string, object> root = new Dictionary<string, object>();
        root["format"] = SettingsFormat;
        root["formatVersion"] = SettingsFormatVersion;
        root["exportedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        root["config"] = config;
        root["plans"] = plans;
        root["autocraftPlans"] = autocraft;
        WriteTextAtomic(destPath, Json.Stringify(root));
        return "功能配置 " + config.Count + " 项，合成方案 " + CountPlanList(plans) + " 个，自动制作方案 " + CountPlanList(autocraft) + " 个。";
    }

    public static string DescribeSettingsFile(string path)
    {
        SettingsInput input = ReadSettingsInput(path);
        StringBuilder sb = new StringBuilder();
        if (input.IsPackage)
        {
            sb.Append("新版设置包（格式版本 ").Append(input.FormatVersion).Append("）：功能配置 ")
                .Append(CountImportableConfig(input.Config, false)).Append(" 项");
            if (input.HasPlans) sb.Append("，合成方案 ").Append(CountPlanList(input.Plans)).Append(" 个");
            else sb.Append("，未包含合成方案");
            if (input.HasAutoCraft) sb.Append("，自动制作方案 ").Append(CountPlanList(input.AutoCraft)).Append(" 个");
            else sb.Append("，未包含自动制作方案");
            sb.Append("。导入后功能配置会合并，包内的方案会覆盖本机方案。");
        }
        else
        {
            sb.Append("旧版 config.json：功能配置 ").Append(CountImportableConfig(input.Config, true)).Append(" 项");
            if (input.HasPlans) sb.Append("；同目录检测到合成方案 ").Append(CountPlanList(input.Plans)).Append(" 个");
            if (input.HasAutoCraft) sb.Append("；同目录检测到自动制作方案 ").Append(CountPlanList(input.AutoCraft)).Append(" 个");
            if (!input.HasPlans && !input.HasAutoCraft) sb.Append("；未检测到同目录方案文件，本机合成/自动制作方案保持原样");
            sb.Append("。");
        }
        if (input.Warnings.Count > 0)
            sb.Append("\n注意：").Append(string.Join("；", input.Warnings.ToArray()));
        return sb.ToString();
    }

    public static string ImportSettings(string baseDir, string packagePath)
    {
        SettingsInput input = ReadSettingsInput(packagePath);
        string configPath = Path.Combine(baseDir, "config.json");
        Dictionary<string, object> current = File.Exists(configPath) ? ReadJsonDict(configPath, "config.json") : new Dictionary<string, object>();

        int appliedConfig = 0;
        foreach (KeyValuePair<string, object> kv in input.Config)
        {
            if (LocalOnlyKeys.Contains(kv.Key)) continue;
            if (!input.IsPackage && !KnownConfigKeys.Contains(kv.Key)) continue;
            current[kv.Key] = kv.Value;
            appliedConfig++;
        }

        string configText = Json.Stringify(current);
        string plansText = input.HasPlans ? Json.Stringify(input.Plans) : null;
        string autoText = input.HasAutoCraft ? Json.Stringify(input.AutoCraft) : null;

        WriteTextAtomic(configPath, configText);
        if (plansText != null) WriteTextAtomic(Path.Combine(baseDir, "plans.json"), plansText);
        if (autoText != null) WriteTextAtomic(Path.Combine(baseDir, "autocraftplans.json"), autoText);

        StringBuilder sb = new StringBuilder();
        sb.Append("已导入功能配置 ").Append(appliedConfig).Append(" 项");
        if (input.HasPlans) sb.Append("，合成方案 ").Append(CountPlanList(input.Plans)).Append(" 个");
        else sb.Append("，合成方案保持本机原样");
        if (input.HasAutoCraft) sb.Append("，自动制作方案 ").Append(CountPlanList(input.AutoCraft)).Append(" 个");
        else sb.Append("，自动制作方案保持本机原样");
        sb.Append("。");
        return sb.ToString();
    }

    private static SettingsInput ReadSettingsInput(string path)
    {
        Dictionary<string, object> root = ReadJsonDict(path, "设置文件");
        SettingsInput input = new SettingsInput();
        object fmt;
        string format = root.TryGetValue("format", out fmt) ? (fmt as string) : null;
        if (string.Equals(format, SettingsFormat, StringComparison.Ordinal))
        {
            input.IsPackage = true;
            input.FormatVersion = Json.Int(root, "formatVersion", 1);
            if (input.FormatVersion > SettingsFormatVersion)
                throw new Exception("设置包格式版本比当前助手新（formatVersion=" + input.FormatVersion + "），请先升级助手。");
            object cfgObj;
            if (!root.TryGetValue("config", out cfgObj) || !(cfgObj is Dictionary<string, object>))
                throw new Exception("设置包缺少有效的 config 内容。");
            input.Config = (Dictionary<string, object>)cfgObj;
            object plansObj, autoObj;
            if (root.TryGetValue("plans", out plansObj))
            {
                input.Plans = ValidatePlanRoot(plansObj, "合成方案");
                input.HasPlans = true;
            }
            if (root.TryGetValue("autocraftPlans", out autoObj))
            {
                input.AutoCraft = ValidatePlanRoot(autoObj, "自动制作方案");
                input.HasAutoCraft = true;
            }
            return input;
        }

        // 非设置包：按旧版/原始 config.json 处理；同时尝试带出同目录的旧方案文件。
        bool configLike = false;
        foreach (string k in KnownConfigKeys)
            if (root.ContainsKey(k)) { configLike = true; break; }
        if (!configLike) throw new Exception("所选文件不是 TBH助手设置包，也不是旧版 config.json。");
        input.IsPackage = false;
        input.Config = root;

        string dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            object p;
            if (TryReadSiblingPlan(dir, "plans.json", "合成方案", input.Warnings, out p))
            {
                try { input.Plans = ValidatePlanRoot(p, "合成方案"); input.HasPlans = true; }
                catch (Exception ex) { input.Warnings.Add("合成方案文件 plans.json 无效，已忽略：" + ex.Message); }
            }
            object a;
            if (TryReadSiblingPlan(dir, "autocraftplans.json", "自动制作方案", input.Warnings, out a))
            {
                try { input.AutoCraft = ValidatePlanRoot(a, "自动制作方案"); input.HasAutoCraft = true; }
                catch (Exception ex) { input.Warnings.Add("自动制作方案文件 autocraftplans.json 无效，已忽略：" + ex.Message); }
            }
        }
        return input;
    }

    private static bool TryReadSiblingPlan(string dir, string fileName, string label, List<string> warnings, out object root)
    {
        root = null;
        string p = Path.Combine(dir, fileName);
        if (!File.Exists(p)) return false;
        try
        {
            root = Json.Parse(File.ReadAllText(p));
            return true;
        }
        catch (Exception ex)
        {
            warnings.Add(label + "文件 " + fileName + " 无法读取，已忽略：" + ex.Message);
            return false;
        }
    }

    private static Dictionary<string, object> ValidatePlanRoot(object value, string label)
    {
        Dictionary<string, object> d = value as Dictionary<string, object>;
        if (d == null) throw new Exception(label + "内容不是对象。");
        object listObj;
        if (!d.TryGetValue("plans", out listObj) || !(listObj is List<object>))
            throw new Exception(label + "内容缺少 plans 数组。");
        return d;
    }

    private static Dictionary<string, object> ReadPlanFile(string path, string label, bool optional)
    {
        if (!File.Exists(path))
        {
            if (optional)
            {
                Dictionary<string, object> empty = new Dictionary<string, object>();
                empty["plans"] = new List<object>();
                return empty;
            }
            throw new Exception("未找到 " + label + "。");
        }
        object parsed = Json.Parse(File.ReadAllText(path));
        return ValidatePlanRoot(parsed, label);
    }

    private static int CountPlanList(Dictionary<string, object> root)
    {
        if (root == null) return 0;
        object v;
        if (!root.TryGetValue("plans", out v)) return 0;
        List<object> list = v as List<object>;
        return list != null ? list.Count : 0;
    }

    private static int CountImportableConfig(Dictionary<string, object> config, bool rawLegacy)
    {
        int n = 0;
        if (config != null)
            foreach (string k in config.Keys)
            {
                if (LocalOnlyKeys.Contains(k)) continue;
                if (rawLegacy && !KnownConfigKeys.Contains(k)) continue;
                n++;
            }
        return n;
    }

    // ---------------- 模板 ----------------

    public static string ExportTemplates(string baseDir, string destPath)
    {
        string templatesDir = Path.Combine(baseDir, "templates");
        if (!Directory.Exists(templatesDir)) throw new Exception("未找到 templates 模板目录。");
        int pngCount = 0;
        foreach (string f in Directory.GetFiles(templatesDir, "*.png", SearchOption.AllDirectories)) pngCount++;
        if (pngCount == 0) throw new Exception("templates 目录中没有 PNG 模板。");
        int subDirs = Directory.GetDirectories(templatesDir).Length;

        string fullTemplates = Path.GetFullPath(templatesDir).TrimEnd(Path.DirectorySeparatorChar);
        string fullDest = Path.GetFullPath(destPath);
        if (fullDest.StartsWith(fullTemplates + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new Exception("模板包不能保存到 templates 目录内部，请选择外部位置。");

        string tmp = Path.Combine(Path.GetTempPath(), "TBH_Templates_" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            ZipFile.CreateFromDirectory(templatesDir, tmp, CompressionLevel.Optimal, true);
            WriteBytesAtomic(destPath, File.ReadAllBytes(tmp));
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
        return "已打包 " + pngCount + " 个 PNG 模板（根目录 + " + subDirs + " 个分辨率子目录）。";
    }

    public static string ImportTemplates(string baseDir, string zipPath)
    {
        string templatesDir = Path.GetFullPath(Path.Combine(baseDir, "templates"));
        List<KeyValuePair<string, ZipArchiveEntry>> files = new List<KeyValuePair<string, ZipArchiveEntry>>();
        using (ZipArchive zip = ZipFile.OpenRead(zipPath))
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string name = (entry.FullName ?? "").Replace('\\', '/');
                if (name.Length == 0 || name.EndsWith("/", StringComparison.Ordinal)) continue;
                ValidateZipRelativePath(name);
                if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                files.Add(new KeyValuePair<string, ZipArchiveEntry>(name, entry));
            }
            if (files.Count == 0) throw new Exception("模板包中没有 PNG 模板图片。");

            bool stripTemplatesRoot = true;
            foreach (KeyValuePair<string, ZipArchiveEntry> f in files)
                if (!f.Key.StartsWith("templates/", StringComparison.OrdinalIgnoreCase)) { stripTemplatesRoot = false; break; }

            // 先全部校验路径，再开始写入，避免写到一半才发现非法条目。
            List<KeyValuePair<string, ZipArchiveEntry>> plan = new List<KeyValuePair<string, ZipArchiveEntry>>();
            foreach (KeyValuePair<string, ZipArchiveEntry> f in files)
            {
                string rel = stripTemplatesRoot ? f.Key.Substring("templates/".Length) : f.Key;
                ValidateZipRelativePath(rel);
                string dest = Path.GetFullPath(Path.Combine(templatesDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!dest.StartsWith(templatesDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("模板包包含越界路径：" + f.Key);
                plan.Add(new KeyValuePair<string, ZipArchiveEntry>(dest, f.Value));
            }

            int imported = 0;
            foreach (KeyValuePair<string, ZipArchiveEntry> f in plan)
            {
                string dest = f.Key;
                string dir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using (Stream src = f.Value.Open())
                using (FileStream dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                    src.CopyTo(dst);
                imported++;
            }
            return "已导入 " + imported + " 个 PNG 模板，同名文件已覆盖，本机其他模板保留。";
        }
    }

    private static void ValidateZipRelativePath(string name)
    {
        if (name.Length == 0) throw new Exception("模板包包含空路径。");
        if (name.StartsWith("/", StringComparison.Ordinal) || name.IndexOf(':') >= 0 || Path.IsPathRooted(name))
            throw new Exception("模板包包含不安全的绝对路径：" + name);
        string[] parts = name.Split('/');
        foreach (string seg in parts)
        {
            if (seg.Length == 0 || seg == "." || seg == "..")
                throw new Exception("模板包包含不安全的路径：" + name);
        }
    }

    // ---------------- 文件助手 ----------------

    private static Dictionary<string, object> ReadJsonDict(string path, string label)
    {
        if (!File.Exists(path)) throw new Exception("未找到 " + label + "。");
        try
        {
            object o = Json.Parse(File.ReadAllText(path));
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d == null) throw new Exception("不是 JSON 对象");
            return d;
        }
        catch (Exception ex)
        {
            throw new Exception(label + " 解析失败：" + ex.Message);
        }
    }

    private static void WriteTextAtomic(string path, string text)
    {
        WriteBytesAtomic(path, new UTF8Encoding(true).GetBytes(text ?? ""));
    }

    private static void WriteBytesAtomic(string path, byte[] data)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        string tmp = full + ".tmp_" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(tmp, data);
            bool replaced = false;
            try
            {
                if (File.Exists(full)) File.Replace(tmp, full, null);
                else File.Move(tmp, full);
                replaced = true;
            }
            catch
            {
                if (!replaced) File.Copy(tmp, full, true);
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1048576) return ((double)bytes / 1048576.0).ToString("0.0") + " MB";
        if (bytes >= 1024) return ((double)bytes / 1024.0).ToString("0.0") + " KB";
        return bytes + " 字节";
    }
}
