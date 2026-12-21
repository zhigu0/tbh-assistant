using System;
using System.Collections.Generic;
using System.IO;

public sealed class StashRule
{
    // 每页可同时选择多种存放类型；每种类型有独立的品质勾选。
    public Dictionary<string, List<string>> TypeGrades = new Dictionary<string, List<string>>();
    public bool IsEmpty { get { return TypeGrades.Count == 0; } }
    public bool HasType(string type) { return TypeGrades.ContainsKey(type); }
    public List<string> GradesFor(string type)
    {
        List<string> g;
        return TypeGrades.TryGetValue(type, out g) ? g : null;
    }
}

public sealed class ProcessRule
{
    public string Mode = "";
    public int Tier = 9;
    public List<string> Grades = new List<string>();
}

public sealed class AppSettings
{
    private static ProcessRule DefaultProcess()
    {
        ProcessRule r = new ProcessRule();
        r.Grades.Add("COM"); r.Grades.Add("UNC"); r.Grades.Add("RAR");
        return r;
    }
    public int IntervalMinutes = 30;
    public int StoreIntervalMinutes = 30;
    public bool StoreInMainLoop = true;   // 主循环是否执行仓库存放
    public bool ChestDetectEnabled = false;   // 旧版宝箱检测；默认关闭，主循环直接按空格
    public bool ProcessAfterStore = false;
    public bool DlcBought = false;
    public bool DlcMaterialAutoStore = false;
    public bool WarehouseDlcBought = false;   // 已购买仓库DLC：第5~7页可用
    public bool LegacyQualityProcessing = false;   // 保留旧版逐件品质识别（炼金/腐蚀）；默认使用新版连续模式
    public double UiScale = 0;   // 0 = 未校准（游戏仓库识别缩放，不是助手窗口大小）
    public int WindowWidth = 1160;   // 助手主窗口客户区宽度
    public int WindowHeight = 760;    // 助手主窗口客户区高度
    public bool WindowMaximized = false;
    public bool RiftInMainLoop = false;      // 闪耀裂隙检测是否纳入主循环最后一步
    public bool RiftLostProtection = false; // 仓库存放时，先给失落的装备/饰品上锁
    public int RiftDurationMinutes = 30;     // 独立裂隙检测时长（分钟）
    // 贸易船（独立手动任务）：定时器与配置跨助手重启保留。
    public bool TradeShipRunning = false;    // 是否处于"贸易船已启动"状态（用于重启后恢复）
    public string TradeShipNextCheckUtc = ""; // 内部下次检查时间（UTC，ISO8601）；重启后先以游戏倒计时校正
    public int TradeLibraryPage = 1;         // 贸易库仓库页 1..7（受仓库DLC页数限制）
    public string TradeItemMode = "unlocked"; // unlocked=只拿未上锁，locked=只拿上锁，all=全都拿
    public bool TradeShipDlcBought = false;  // 已购买贸易船DLC：额外5格（上排第5格+下排4格），共9格
    public bool SoulAfterFullStore = false;  // 清灵魂石：背包满后执行一次仓库存放
    public bool SoulAfterFullProcess = false; // 清灵魂石：背包满且存放后执行一次剩余物品处理
    public bool AutoCraftAfterFullStore = false;  // 自动制作：全部小方案结束或背包满后执行一次仓库存放
    public bool AutoCraftAfterFullProcess = false; // 自动制作：仓库存放之后执行一次剩余物品处理
    public string SoulType = "normal";        // 清灵魂石：normal=普通，polluted=污染，material=材料，gold=金币（材料/金币走地下城）
    public int SoulChapter = 0;              // 清灵魂石：普通/污染的首领章节 0=默认(3→2→1)，1/2/3=指定章节；材料/金币不使用
    public ProcessRule GearProcess = DefaultProcess();
    public ProcessRule AccProcess = DefaultProcess();
    public ProcessRule MaterialProcess = new ProcessRule();
    public ProcessRule ReliquaryProcess = new ProcessRule();
    public ProcessRule RelicProcess = new ProcessRule();
    public StashRule[] Pages = new StashRule[] {
        new StashRule(), new StashRule(), new StashRule(), new StashRule(),
        new StashRule(), new StashRule(), new StashRule()
    };
    public static AppSettings I = new AppSettings();
    public int PageCount { get { return WarehouseDlcBought ? 7 : 4; } }

    private static ProcessRule ReadProcess(Dictionary<string, object> pd)
    {
        ProcessRule r = new ProcessRule();
        r.Mode = Json.Str(pd, "mode", "");
        r.Tier = Json.Int(pd, "tier", 9);
        object gv;
        if (pd.TryGetValue("grades", out gv) && gv is List<object>)
            foreach (object go in (List<object>)gv) r.Grades.Add((string)go);
        return r;
    }

    public static void Load(string baseDir)
    {
        try
        {
            string f = Path.Combine(baseDir, "config.json");
            if (!File.Exists(f)) return;
            Dictionary<string, object> d = (Dictionary<string, object>)Json.Parse(File.ReadAllText(f));
            AppSettings s = new AppSettings();
            s.IntervalMinutes = Json.Int(d, "intervalMinutes", 30);
            s.StoreIntervalMinutes = Json.Int(d, "storeIntervalMinutes", 30);
            s.StoreInMainLoop = Json.Bool(d, "storeInMainLoop", true);
            s.ChestDetectEnabled = Json.Bool(d, "chestDetectEnabled", false);
            s.ProcessAfterStore = Json.Bool(d, "processAfterStore", false);
            s.DlcBought = Json.Bool(d, "dlcBought", false);
            s.DlcMaterialAutoStore = Json.Bool(d, "dlcMaterialAutoStore", false);
            s.WarehouseDlcBought = Json.Bool(d, "warehouseDlcBought", false);
            s.LegacyQualityProcessing = Json.Bool(d, "legacyQualityProcessing", false);
            object v;
            if (d.TryGetValue("uiScale", out v) && v is double) s.UiScale = (double)v;
            s.WindowWidth = Json.Int(d, "windowWidth", 1160);
            s.WindowHeight = Json.Int(d, "windowHeight", 760);
            s.WindowMaximized = Json.Bool(d, "windowMaximized", false);
            s.RiftInMainLoop = Json.Bool(d, "riftInMainLoop", false);
            s.RiftLostProtection = Json.Bool(d, "riftLostProtection", false);
            s.RiftDurationMinutes = Json.Int(d, "riftDurationMinutes", 30);
            if (s.RiftDurationMinutes < 1) s.RiftDurationMinutes = 30;
            s.TradeShipRunning = Json.Bool(d, "tradeShipRunning", false);
            s.TradeShipNextCheckUtc = Json.Str(d, "tradeShipNextCheckUtc", "");
            s.TradeLibraryPage = Json.Int(d, "tradeLibraryPage", 1);
            if (s.TradeLibraryPage < 1) s.TradeLibraryPage = 1;
            if (s.TradeLibraryPage > 7) s.TradeLibraryPage = 7;
            s.TradeShipDlcBought = Json.Bool(d, "tradeShipDlcBought", false);
            s.TradeItemMode = Json.Str(d, "tradeItemMode", "unlocked");
            if (s.TradeItemMode != "unlocked" && s.TradeItemMode != "locked" && s.TradeItemMode != "all")
                s.TradeItemMode = "unlocked";
            s.SoulAfterFullStore = Json.Bool(d, "soulAfterFullStore", false);
            s.SoulAfterFullProcess = Json.Bool(d, "soulAfterFullProcess", false);
            s.AutoCraftAfterFullStore = Json.Bool(d, "autoCraftAfterFullStore", false);
            s.AutoCraftAfterFullProcess = Json.Bool(d, "autoCraftAfterFullProcess", false);
            s.SoulType = Json.Str(d, "soulType", "normal");
            if (s.SoulType != "normal" && s.SoulType != "polluted" && s.SoulType != "material" && s.SoulType != "gold") s.SoulType = "normal";
            s.SoulChapter = Json.Int(d, "soulChapter", 0);
            if (s.SoulChapter < 0 || s.SoulChapter > 3) s.SoulChapter = 0;
            if (d.ContainsKey("gearProcess")) s.GearProcess = ReadProcess((Dictionary<string, object>)d["gearProcess"]);
            if (d.ContainsKey("accProcess")) s.AccProcess = ReadProcess((Dictionary<string, object>)d["accProcess"]);
            if (d.ContainsKey("materialProcess")) s.MaterialProcess = ReadProcess((Dictionary<string, object>)d["materialProcess"]);
            if (d.ContainsKey("reliquaryProcess")) s.ReliquaryProcess = ReadProcess((Dictionary<string, object>)d["reliquaryProcess"]);
            if (d.ContainsKey("relicProcess")) s.RelicProcess = ReadProcess((Dictionary<string, object>)d["relicProcess"]);
            if (d.ContainsKey("pages") && d["pages"] is List<object>)
            {
                List<object> arr = (List<object>)d["pages"];
                for (int i = 0; i < 7 && i < arr.Count; i++)
                {
                    Dictionary<string, object> pd = (Dictionary<string, object>)arr[i];
                    object tv;
                    if (pd.TryGetValue("types", out tv) && tv is List<object>)
                    {
                        foreach (object to in (List<object>)tv)
                        {
                            Dictionary<string, object> td = to as Dictionary<string, object>;
                            if (td == null) continue;
                            string tp = Json.Str(td, "type", "");
                            if (tp == "") continue;
                            List<string> gs = new List<string>();
                            object gv2;
                            if (td.TryGetValue("grades", out gv2) && gv2 is List<object>)
                                foreach (object go in (List<object>)gv2) gs.Add((string)go);
                            s.Pages[i].TypeGrades[tp] = gs;
                        }
                    }
                    else
                    {
                        // 旧配置兼容：每页单类型 + 共用品质列表
                        string tp = Json.Str(pd, "type", "");
                        if (tp != "")
                        {
                            List<string> gs = new List<string>();
                            object gv;
                            if (pd.TryGetValue("grades", out gv) && gv is List<object>)
                                foreach (object go in (List<object>)gv) gs.Add((string)go);
                            s.Pages[i].TypeGrades[tp] = gs;
                        }
                    }
                }
            }
            I = s;
        }
        catch { }
    }

    private static Dictionary<string, object> ProcessToObj(ProcessRule r)
    {
        Dictionary<string, object> pd = new Dictionary<string, object>();
        pd["mode"] = r.Mode;
        pd["tier"] = r.Tier;
        pd["grades"] = r.Grades;
        return pd;
    }

    public static void Save(string baseDir)
    {
        try
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["intervalMinutes"] = I.IntervalMinutes;
            d["storeIntervalMinutes"] = I.StoreIntervalMinutes;
            d["storeInMainLoop"] = I.StoreInMainLoop;
            d["chestDetectEnabled"] = I.ChestDetectEnabled;
            d["processAfterStore"] = I.ProcessAfterStore;
            d["dlcBought"] = I.DlcBought;
            d["dlcMaterialAutoStore"] = I.DlcMaterialAutoStore;
            d["warehouseDlcBought"] = I.WarehouseDlcBought;
            d["legacyQualityProcessing"] = I.LegacyQualityProcessing;
            d["uiScale"] = I.UiScale;
            d["windowWidth"] = I.WindowWidth;
            d["windowHeight"] = I.WindowHeight;
            d["windowMaximized"] = I.WindowMaximized;
            d["riftInMainLoop"] = I.RiftInMainLoop;
            d["riftLostProtection"] = I.RiftLostProtection;
            d["riftDurationMinutes"] = I.RiftDurationMinutes;
            d["tradeShipRunning"] = I.TradeShipRunning;
            d["tradeShipNextCheckUtc"] = I.TradeShipNextCheckUtc;
            d["tradeLibraryPage"] = I.TradeLibraryPage;
            d["tradeItemMode"] = I.TradeItemMode;
            d["tradeShipDlcBought"] = I.TradeShipDlcBought;
            d["soulAfterFullStore"] = I.SoulAfterFullStore;
            d["soulAfterFullProcess"] = I.SoulAfterFullProcess;
            d["autoCraftAfterFullStore"] = I.AutoCraftAfterFullStore;
            d["autoCraftAfterFullProcess"] = I.AutoCraftAfterFullProcess;
            d["soulType"] = I.SoulType;
            d["soulChapter"] = I.SoulChapter;
            d["gearProcess"] = ProcessToObj(I.GearProcess);
            d["accProcess"] = ProcessToObj(I.AccProcess);
            d["materialProcess"] = ProcessToObj(I.MaterialProcess);
            d["reliquaryProcess"] = ProcessToObj(I.ReliquaryProcess);
            d["relicProcess"] = ProcessToObj(I.RelicProcess);
            List<object> pages = new List<object>();
            for (int i = 0; i < 7; i++)
            {
                Dictionary<string, object> pd = new Dictionary<string, object>();
                List<object> types = new List<object>();
                foreach (KeyValuePair<string, List<string>> kv in I.Pages[i].TypeGrades)
                {
                    Dictionary<string, object> td = new Dictionary<string, object>();
                    td["type"] = kv.Key;
                    td["grades"] = kv.Value;
                    types.Add(td);
                }
                pd["types"] = types;
                pages.Add(pd);
            }
            d["pages"] = pages;
            File.WriteAllText(Path.Combine(baseDir, "config.json"), Json.Stringify(d), System.Text.Encoding.UTF8);
        }
        catch { }
    }
}


