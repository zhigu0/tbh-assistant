using System;
using System.Collections.Generic;
using System.IO;

// 自动制作：大方案 + 小方案的数据与持久化。
// 大方案最多 10 个，每个大方案最多 10 个小方案（与自动合成方案保持相同上限）。
public sealed class AutoCraftStep
{
    public string Kind = "Gear";   // Gear=装备，Soulstone=灵魂石
    public int LevelIndex = 0;     // 0..8，对应 AutoCraftCatalog.Levels
    public int CategoryIndex = 0;  // 0..6，装备类别
    public int SoulTypeIndex = 0;  // 0=材料灵魂石，1=金币灵魂石（公会不接入）
    public int DifficultyIndex = 0; // 0=普通，1=噩梦，2=地狱，3=折磨
    public int Count = 5;          // 0=做完所有材料；否则 5/10/20
}

public sealed class AutoCraftPlan
{
    public string Name = "新方案";
    public List<AutoCraftStep> Steps = new List<AutoCraftStep>();
}

public static class AutoCraftCatalog
{
    // 制作页“等级段”下拉的实际九项（与自动合成使用的等级段不同）。
    public static readonly string[] Levels = { "Lv.1-10", "Lv.10-20", "Lv.20-30", "Lv.30-40", "Lv.40-50", "Lv.50-65", "Lv.65-80", "Lv.80", "Lv.90" };
    public static readonly string[] Categories = { "武器", "副武器", "头盔", "盔甲", "手套", "鞋子", "饰品" };
    public static readonly string[] SoulTypes = { "材料灵魂石", "金币灵魂石" };
    public static readonly string[] Difficulties = { "普通", "噩梦", "地狱", "折磨" };
    public static readonly int[] Counts = { 5, 10, 20, 0 };
    public static readonly string[] CountLabels = { "5次", "10次", "20次", "做完所有材料" };

    public static int CountSlot(int count)
    {
        for (int i = 0; i < Counts.Length; i++) if (Counts[i] == count) return i;
        return 0;
    }

    public static string CountText(int count)
    {
        for (int i = 0; i < Counts.Length; i++) if (Counts[i] == count) return CountLabels[i];
        return "5次";
    }

    public static string CategoryText(int index)
    {
        return Categories[Math.Max(0, Math.Min(Categories.Length - 1, index))];
    }

    public static string StepSummary(AutoCraftStep s)
    {
        if (s.Kind == "Soulstone")
            return SoulTypes[Math.Max(0, Math.Min(1, s.SoulTypeIndex))] + " / "
                + Difficulties[Math.Max(0, Math.Min(3, s.DifficultyIndex))] + " × " + CountText(s.Count);
        return Levels[Math.Max(0, Math.Min(Levels.Length - 1, s.LevelIndex))] + " / "
            + CategoryText(s.CategoryIndex) + " × " + CountText(s.Count);
    }

    public static AutoCraftStep NewStep()
    {
        return new AutoCraftStep();
    }

    public static AutoCraftStep CloneStep(AutoCraftStep s)
    {
        AutoCraftStep n = new AutoCraftStep();
        n.Kind = s.Kind;
        n.LevelIndex = s.LevelIndex;
        n.CategoryIndex = s.CategoryIndex;
        n.SoulTypeIndex = s.SoulTypeIndex;
        n.DifficultyIndex = s.DifficultyIndex;
        n.Count = s.Count;
        return n;
    }
}

public static class AutoCraftPlanStore
{
    public const int MaxPlans = 10;
    public const int MaxSteps = 10;
    public static readonly List<AutoCraftPlan> Plans = new List<AutoCraftPlan>();
    public static string PlanFile;

    public static string FilePath(string baseDir)
    {
        return Path.Combine(baseDir, "autocraftplans.json");
    }

    public static void Load(string baseDir)
    {
        PlanFile = FilePath(baseDir);
        Plans.Clear();
        try
        {
            if (!File.Exists(PlanFile)) return;
            Dictionary<string, object> root = (Dictionary<string, object>)Json.Parse(File.ReadAllText(PlanFile));
            object plansValue;
            List<object> arr = null;
            if (root.TryGetValue("plans", out plansValue)) arr = plansValue as List<object>;
            if (arr == null) return;
            foreach (object o in arr)
            {
                if (Plans.Count >= MaxPlans) break;
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null) continue;
                AutoCraftPlan p = new AutoCraftPlan();
                p.Name = Json.Str(d, "name", "方案");
                if (p.Name == null) p.Name = "方案";
                p.Name = p.Name.Trim();
                if (p.Name.Length == 0) p.Name = "方案";
                object stepsValue;
                List<object> stepArr = null;
                if (d.TryGetValue("steps", out stepsValue)) stepArr = stepsValue as List<object>;
                if (stepArr != null)
                {
                    foreach (object so in stepArr)
                    {
                        if (p.Steps.Count >= MaxSteps) break;
                        Dictionary<string, object> sd = so as Dictionary<string, object>;
                        if (sd == null) continue;
                        AutoCraftStep st = new AutoCraftStep();
                        st.Kind = Json.Str(sd, "kind", "Gear");
                        if (st.Kind != "Gear" && st.Kind != "Soulstone") st.Kind = "Gear";
                        st.LevelIndex = Json.Int(sd, "levelIndex", 0);
                        st.CategoryIndex = Json.Int(sd, "categoryIndex", 0);
                        st.SoulTypeIndex = Json.Int(sd, "soulTypeIndex", 0);
                        st.DifficultyIndex = Json.Int(sd, "difficultyIndex", 0);
                        st.Count = Json.Int(sd, "count", 5);
                        ClampStep(st);
                        p.Steps.Add(st);
                    }
                }
                Plans.Add(p);
            }
        }
        catch { }
    }

    public static void Save()
    {
        try
        {
            if (string.IsNullOrEmpty(PlanFile)) PlanFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "autocraftplans.json");
            List<object> arr = new List<object>();
            foreach (AutoCraftPlan p in Plans)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["name"] = p.Name;
                List<object> steps = new List<object>();
                foreach (AutoCraftStep s in p.Steps)
                {
                    Dictionary<string, object> sd = new Dictionary<string, object>();
                    sd["kind"] = s.Kind;
                    sd["levelIndex"] = s.LevelIndex;
                    sd["categoryIndex"] = s.CategoryIndex;
                    sd["soulTypeIndex"] = s.SoulTypeIndex;
                    sd["difficultyIndex"] = s.DifficultyIndex;
                    sd["count"] = s.Count;
                    steps.Add(sd);
                }
                d["steps"] = steps;
                arr.Add(d);
            }
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["plans"] = arr;
            File.WriteAllText(PlanFile, Json.Stringify(root), System.Text.Encoding.UTF8);
        }
        catch { }
    }

    public static void ClampStep(AutoCraftStep s)
    {
        if (s.Kind != "Gear" && s.Kind != "Soulstone") s.Kind = "Gear";
        s.LevelIndex = Math.Max(0, Math.Min(AutoCraftCatalog.Levels.Length - 1, s.LevelIndex));
        s.CategoryIndex = Math.Max(0, Math.Min(AutoCraftCatalog.Categories.Length - 1, s.CategoryIndex));
        s.SoulTypeIndex = Math.Max(0, Math.Min(AutoCraftCatalog.SoulTypes.Length - 1, s.SoulTypeIndex));
        s.DifficultyIndex = Math.Max(0, Math.Min(AutoCraftCatalog.Difficulties.Length - 1, s.DifficultyIndex));
        if (s.Count != 0 && s.Count != 5 && s.Count != 10 && s.Count != 20) s.Count = 5;
    }

    public static List<AutoCraftStep> SnapshotSteps(AutoCraftPlan p)
    {
        List<AutoCraftStep> list = new List<AutoCraftStep>();
        if (p == null) return list;
        int n = Math.Min(p.Steps.Count, MaxSteps);
        for (int i = 0; i < n; i++) list.Add(AutoCraftCatalog.CloneStep(p.Steps[i]));
        return list;
    }
}
