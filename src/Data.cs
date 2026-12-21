using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

public sealed class GradeInfo
{
    public string Code;
    public string Zh;
    public string En;
    public Color BgColor;
    public Color DarkColor;   // 卡片背景
    public Color BorderColor;
}

public sealed class ItemInfo
{
    public string Id;
    public string Name;
    public string NameEn;
    public string Grade;
    public int Level;
    public string Type;
    public string Category;   // equipment / accessory / material / other
    public string Sprite;
}

public sealed class SynthOutput
{
    public string Grade;
    public double Probability;
    public List<string> Items = new List<string>();
    public List<int> Levels = new List<int>();
}

public sealed class SynthResult
{
    public List<SynthOutput> Outputs = new List<SynthOutput>();
    public List<SynthOutput> OrderByGrade(List<string> gradeOrder)
    {
        List<SynthOutput> list = new List<SynthOutput>(Outputs);
        list.Sort(delegate (SynthOutput a, SynthOutput b)
        {
            return gradeOrder.IndexOf(a.Grade).CompareTo(gradeOrder.IndexOf(b.Grade));
        });
        return list;
    }
}

public sealed class Plan
{
    public string Name = "新方案";
    public string InputGrade = "LEG";
    public string Type = "Gear";
    public int Tier = 9;          // 1..9 对应等级段
    public int MaterialPage = 1;  // 1..7（第5~7页需仓库DLC）
    public int ProductPage = 2;   // 1..7（第5~7页需仓库DLC）
    public List<string> Keep = new List<string>();  // 保留（上锁）的物品 id
    public bool Enabled;
}

public static class AppData
{
    public static readonly string[] GradeOrder = { "COM", "UNC", "RAR", "LEG", "IMM", "ARC", "BEY", "CEL", "DIV", "COS" };
    public static readonly string[] InputGrades = { "COM", "UNC", "RAR", "LEG", "IMM", "ARC", "BEY", "CEL", "DIV" };
    public static readonly string[] TierNames = { "Lv.1~10", "Lv.10~20", "Lv.15~30", "Lv.20~40", "Lv.30~50", "Lv.40~65", "Lv.50~65", "Lv.65~80", "Lv.80~90" };

    public static Dictionary<string, GradeInfo> Grades = new Dictionary<string, GradeInfo>();
    public static Dictionary<string, ItemInfo> Items = new Dictionary<string, ItemInfo>();
    public static Dictionary<string, List<SynthOutput>> SynthIndex = new Dictionary<string, List<SynthOutput>>();
    private static Dictionary<string, Image> _spriteCache = new Dictionary<string, Image>();
    public static string DataDir;

    private static Color Hex(string h)
    {
        return ColorTranslator.FromHtml(h);
    }

    public static void Init(string baseDir)
    {
        DataDir = Path.Combine(baseDir, "data");
        InitGrades();
        LoadItems();
        LoadSynth();
    }

    private static void InitGrades()
    {
        AddGrade("COM", "普通", "Common", "#8C8C8C");
        AddGrade("UNC", "罕见", "Uncommon", "#59B04A");
        AddGrade("RAR", "稀有", "Rare", "#3F86D6");
        AddGrade("LEG", "传奇", "Legendary", "#D07A23");
        AddGrade("IMM", "不朽", "Immortal", "#D9534F");
        AddGrade("ARC", "至宝", "Arcana", "#A85CD6");
        AddGrade("BEY", "超凡", "Beyond", "#E4577F");
        AddGrade("CEL", "天界", "Celestial", "#7FCBE0");
        AddGrade("DIV", "神圣", "Divine", "#E8D28A");
        AddGrade("COS", "宇宙", "Cosmic", "#1F7FA0");
    }

    private static void AddGrade(string code, string zh, string en, string hex)
    {
        GradeInfo g = new GradeInfo();
        g.Code = code; g.Zh = zh; g.En = en;
        Color c = Hex(hex);
        g.BgColor = c;
        g.BorderColor = c;
        g.DarkColor = Color.FromArgb(40, c.R, c.G, c.B);
        Grades[code] = g;
    }

    public static GradeInfo Grade(string code)
    {
        GradeInfo g;
        if (code != null && Grades.TryGetValue(code, out g)) return g;
        return Grades["COM"];
    }

    public static int GradeIndex(string code)
    {
        for (int i = 0; i < GradeOrder.Length; i++) if (GradeOrder[i] == code) return i;
        return 0;
    }

    public static string ItemName(string id)
    {
        ItemInfo it;
        if (id != null && Items.TryGetValue(id, out it)) return it.Name;
        return id;
    }

    private static void LoadItems()
    {
        string txt = File.ReadAllText(Path.Combine(DataDir, "items.json"));
        Dictionary<string, object> root = (Dictionary<string, object>)Json.Parse(txt);
        object itemsObj = root["items"];
        foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)itemsObj)
        {
            Dictionary<string, object> d = (Dictionary<string, object>)kv.Value;
            ItemInfo it = new ItemInfo();
            it.Id = kv.Key;
            it.Name = Json.Str(d, "n", kv.Key);
            it.NameEn = Json.Str(d, "en", "");
            it.Grade = Json.Str(d, "g", "COM");
            it.Level = Json.Int(d, "l", 0);
            it.Type = Json.Str(d, "t", "");
            it.Category = Json.Str(d, "c", "other");
            it.Sprite = Json.Str(d, "s", "");
            Items[kv.Key] = it;
        }
    }

    private static string ToCode(string full)
    {
        switch (full)
        {
            case "COMMON": return "COM";
            case "UNCOMMON": return "UNC";
            case "RARE": return "RAR";
            case "LEGENDARY": return "LEG";
            case "IMMORTAL": return "IMM";
            case "ARCANA": return "ARC";
            case "BEYOND": return "BEY";
            case "CELESTIAL": return "CEL";
            case "DIVINE": return "DIV";
            case "COSMIC": return "COS";
        }
        return full;
    }

    private static void LoadSynth()
    {
        string txt = File.ReadAllText(Path.Combine(DataDir, "synth.json"));
        List<object> arr = (List<object>)Json.Parse(txt);
        foreach (object o in arr)
        {
            Dictionary<string, object> r = (Dictionary<string, object>)o;
            string key = ToCode(Json.Str(r, "in", "")) + "|" + Json.Str(r, "tp", "") + "|" + Json.Int(r, "tier", 0);
            List<SynthOutput> list;
            if (!SynthIndex.TryGetValue(key, out list)) { list = new List<SynthOutput>(); SynthIndex[key] = list; }

            // 同一 (品质,类型,等级段) 可能有多个配方（不同平均等级）：合并物品
            Dictionary<string, object> odds = r.ContainsKey("odds") ? (Dictionary<string, object>)r["odds"] : null;
            List<object> outs = (List<object>)r["out"];
            foreach (object oo in outs)
            {
                Dictionary<string, object> od = (Dictionary<string, object>)oo;
                string g = ToCode(Json.Str(od, "g", ""));
                SynthOutput found = null;
                foreach (SynthOutput x in list) if (x.Grade == g) { found = x; break; }
                if (found == null)
                {
                    found = new SynthOutput();
                    found.Grade = g;
                    list.Add(found);
                }
                foreach (object it in (List<object>)od["items"])
                {
                    string id = (string)it;
                    if (!found.Items.Contains(id)) found.Items.Add(id);
                }
                if (od.ContainsKey("levels"))
                {
                    foreach (object lv in (List<object>)od["levels"])
                    {
                        int l = (int)(double)lv;
                        if (!found.Levels.Contains(l)) found.Levels.Add(l);
                    }
                }
            }
            if (odds != null)
            {
                foreach (KeyValuePair<string, object> kv in odds)
                {
                    foreach (SynthOutput x in list)
                    {
                        if (x.Grade == ToCode(kv.Key)) x.Probability = (double)kv.Value;
                    }
                }
            }
        }
    }

    public static SynthResult GetSynth(string inputGrade, string type, int tier)
    {
        SynthResult res = new SynthResult();
        List<SynthOutput> list;
        if (!SynthIndex.TryGetValue(inputGrade + "|" + type + "|" + tier, out list)) return res;
        foreach (SynthOutput x in list)
        {
            SynthOutput c = new SynthOutput();
            c.Grade = x.Grade;
            c.Items = new List<string>(x.Items);
            c.Levels = new List<int>(x.Levels);
            c.Probability = x.Probability;
            // 只保留有中文/英文名的有效物品
            List<string> valid = new List<string>();
            foreach (string id in c.Items)
            {
                ItemInfo it;
                if (Items.TryGetValue(id, out it)) { valid.Add(id); if (c.Probability == 0) { } }
            }
            c.Items = valid;
            if (c.Probability == 0) c.Probability = 0;
            res.Outputs.Add(c);
        }
        return res;
    }

    public static Image GetSprite(string sprite)
    {
        if (string.IsNullOrEmpty(sprite)) return null;
        Image img;
        if (_spriteCache.TryGetValue(sprite, out img)) return img;
        string p = Path.Combine(DataDir, "icons", sprite + ".png");
        if (File.Exists(p))
        {
            try
            {
                using (FileStream fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (Image tmp = Image.FromStream(fs))
                {
                    img = new Bitmap(tmp);
                }
            }
            catch { img = null; }
        }
        _spriteCache[sprite] = img;
        return img;
    }

    public static string TypeZh(string tp)
    {
        if (tp == "Gear") return "装备";
        if (tp == "Accessory") return "饰品";
        if (tp == "Material") return "材料";
        if (tp == "Relic") return "圣物";
        if (tp == "Reliquary") return "圣物匣";
        return tp;
    }
}

public static class PlanStore
{
    public const int MaxPlans = 10;
    public static readonly List<Plan> Plans = new List<Plan>();
    public static string PlanFile;

    public static void Load(string baseDir)
    {
        PlanFile = Path.Combine(baseDir, "plans.json");
        Plans.Clear();
        try
        {
            if (!File.Exists(PlanFile)) return;
            Dictionary<string, object> root = (Dictionary<string, object>)Json.Parse(File.ReadAllText(PlanFile));
            List<object> arr = (List<object>)root["plans"];
            foreach (object o in arr)
            {
                Dictionary<string, object> d = (Dictionary<string, object>)o;
                Plan p = new Plan();
                p.Name = Json.Str(d, "name", "方案");
                p.InputGrade = Json.Str(d, "inputGrade", "LEG");
                p.Type = Json.Str(d, "type", "Gear");
                p.Tier = Json.Int(d, "tier", 9);
                p.MaterialPage = Json.Int(d, "materialPage", 1);
                p.ProductPage = Json.Int(d, "productPage", 2);
                p.Enabled = Json.Bool(d, "enabled", false);
                object keepObj;
                if (d.TryGetValue("keep", out keepObj) && keepObj is List<object>)
                    foreach (object k in (List<object>)keepObj) p.Keep.Add((string)k);
                Plans.Add(p);
            }
        }
        catch { }
    }

    public static void Save()
    {
        try
        {
            List<object> arr = new List<object>();
            foreach (Plan p in Plans)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["name"] = p.Name;
                d["inputGrade"] = p.InputGrade;
                d["type"] = p.Type;
                d["tier"] = p.Tier;
                d["materialPage"] = p.MaterialPage;
                d["productPage"] = p.ProductPage;
                d["enabled"] = p.Enabled;
                d["keep"] = p.Keep;
                arr.Add(d);
            }
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["plans"] = arr;
            File.WriteAllText(PlanFile, Json.Stringify(root), System.Text.Encoding.UTF8);
        }
        catch { }
    }
}

