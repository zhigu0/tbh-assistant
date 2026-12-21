using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

// 图鉴专用图标缓存。当前站点的新图标放在 data/encyclopedia_icons，
// 避免把新图标混进 BagScanner 使用的 data/icons。
public static class EncyclopediaImages
{
    private static readonly Dictionary<string, Image> _cache = new Dictionary<string, Image>();
    private static readonly object _lock = new object();

    public static Image Get(string sprite)
    {
        if (string.IsNullOrEmpty(sprite)) return null;
        lock (_lock)
        {
            Image img;
            if (_cache.TryGetValue(sprite, out img)) return img;
            string p = Path.Combine(Application.StartupPath, "data", "encyclopedia_icons", sprite + ".png");
            if (File.Exists(p))
            {
                try
                {
                    using (FileStream fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (Image tmp = Image.FromStream(fs)) img = new Bitmap(tmp);
                }
                catch { img = null; }
            }
            else img = AppData.GetSprite(sprite);
            _cache[sprite] = img;
            return img;
        }
    }
}

// 物品图鉴：只读展示装备/饰品/材料/圣物/圣物匣。
// 数据来自 data/encyclopedia.json（由 tools/build_encyclopedia.py 生成）。
public sealed class EncyclopediaPage : UserControl
{
    private sealed class EncyEntry
    {
        public string Id, Name, NameEn, Grade, Category, Subtype, Sprite, Variant, SubtypeZh, CategoryZh, SearchBlob, UniqueText, UniqueZh;
        public List<string> BaseStats = new List<string>();
        public List<string> InherentStats = new List<string>();
        public int Level, UniqueId;
        public bool Removed;
        public bool Lost;
    }

    private static List<string> ReadStringList(Dictionary<string, object> d, string key)
    {
        List<string> list = new List<string>();
        object o;
        if (!d.TryGetValue(key, out o)) return list;
        List<object> arr = o as List<object>;
        if (arr == null) return list;
        for (int i = 0; i < arr.Count; i++)
        {
            string s = arr[i] as string;
            if (!string.IsNullOrEmpty(s)) list.Add(s);
        }
        return list;
    }

    private static readonly string[] CatOrder = { "equipment", "accessory", "material", "relic", "reliquary" };
    private static readonly string[] CatZh = { "装备", "饰品", "材料", "圣物", "圣物匣" };
    private const int PageSize = 40;

    private static readonly Dictionary<string, string> SubtypeZh = new Dictionary<string, string>
    {
        { "SWORD", "剑" }, { "BOW", "弓" }, { "STAFF", "法杖" }, { "SCEPTER", "权杖" },
        { "CROSSBOW", "弩" }, { "AXE", "斧头" }, { "SHIELD", "盾牌" }, { "ARROW", "箭" },
        { "ORB", "法球" }, { "TOME", "古书" }, { "BOLT", "弩箭" }, { "HATCHET", "手斧" },
        { "HELMET", "头盔" }, { "ARMOR", "护甲" }, { "GLOVES", "手套" }, { "BOOTS", "靴子" },
        { "BRACER", "护腕" }, { "RING", "戒指" }, { "AMULET", "护身符" }, { "EARING", "耳环" },
        { "MATERIAL", "材料" },
        { "Red", "红" }, { "Blue", "蓝" }, { "Yellow", "黄" }, { "Purple", "紫" }, { "White", "白" }
    };

    private readonly List<EncyEntry> _all = new List<EncyEntry>();
    private readonly List<EncyEntry> _filtered = new List<EncyEntry>();
    private TextBox _search;
    private ComboBox _catCombo, _gradeCombo, _levelCombo;
    private CheckBox _onlyUnique, _onlyFixed, _showRemoved;
    private Label _desc, _count, _pageInfo;
    private GoldBtn _prev, _next, _reset, _exportFix, _importFix;
    private FlowLayoutPanel _flow;
    private ToolTip _tip;
    private bool _loading;
    private int _page, _pageCount;
    private string _loadError;
    private int[] _levelValues;

    public EncyclopediaPage()
    {
        BackColor = Theme.Bg;
        Font = Theme.F(9.5f, FontStyle.Regular);
        ForeColor = Theme.Text;
        _loading = true;
        RecognitionFixes.Init(Application.StartupPath);
        BuildUi();
        LoadData();
        SetupFilters();
        _loading = false;
        ApplyFilter();
    }

    private void BuildUi()
    {
        Label title = UiUtil.Label("物品图鉴", 13f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(16, 12);
        Controls.Add(title);

        _desc = UiUtil.Label("可按名称/英文名/编号/部位搜索；已移除/当前不可获得项默认隐藏，可勾选“显示已移除”；点击卡片查看详情并修正识别。", 8.5f, Theme.Sub, FontStyle.Regular);
        _desc.MaximumSize = new Size(970, 34);
        _desc.AutoEllipsis = true;
        _desc.Location = new Point(16, 43);
        Controls.Add(_desc);

        Label ls = UiUtil.Label("搜索", 9f, Theme.Sub, FontStyle.Regular);
        ls.Location = new Point(16, 75);
        Controls.Add(ls);
        _search = new TextBox();
        _search.Location = new Point(60, 70);
        _search.Size = new Size(240, 28);
        _search.BackColor = Theme.Card;
        _search.ForeColor = Theme.Text;
        _search.BorderStyle = BorderStyle.FixedSingle;
        _search.Font = Theme.F(9.5f, FontStyle.Regular);
        _search.TextChanged += delegate { if (!_loading) ApplyFilter(); };
        Controls.Add(_search);

        Label lc = UiUtil.Label("分类", 9f, Theme.Sub, FontStyle.Regular);
        lc.Location = new Point(320, 75);
        Controls.Add(lc);
        _catCombo = MakeCombo(362, 70, 106);
        _catCombo.SelectedIndexChanged += delegate { if (!_loading) ApplyFilter(); };
        Controls.Add(_catCombo);

        Label lg = UiUtil.Label("品质", 9f, Theme.Sub, FontStyle.Regular);
        lg.Location = new Point(488, 75);
        Controls.Add(lg);
        _gradeCombo = MakeCombo(530, 70, 112);
        _gradeCombo.SelectedIndexChanged += delegate { if (!_loading) ApplyFilter(); };
        Controls.Add(_gradeCombo);

        Label ll = UiUtil.Label("等级", 9f, Theme.Sub, FontStyle.Regular);
        ll.Location = new Point(660, 75);
        Controls.Add(ll);
        _levelCombo = MakeCombo(702, 70, 96);
        _levelCombo.SelectedIndexChanged += delegate { if (!_loading) ApplyFilter(); };
        Controls.Add(_levelCombo);

        _reset = new GoldBtn();
        _reset.Text = "重置筛选";
        _reset.Location = new Point(844, 68);
        _reset.Size = new Size(120, 30);
        _reset.Small = true;
        _reset.Click += delegate { ResetFilters(); };
        Controls.Add(_reset);

        _count = UiUtil.Label("", 8.8f, Theme.Sub, FontStyle.Regular);
        _count.Location = new Point(16, 108);
        Controls.Add(_count);

        _onlyUnique = new CheckBox();
        _onlyUnique.Text = "仅独特";
        _onlyUnique.AutoSize = true;
        _onlyUnique.Location = new Point(250, 103);
        _onlyUnique.BackColor = Theme.Bg;
        _onlyUnique.ForeColor = Theme.Text;
        _onlyUnique.Font = Theme.F(9f, FontStyle.Regular);
        _onlyUnique.CheckedChanged += delegate { if (!_loading) ApplyFilter(); };
        Controls.Add(_onlyUnique);

        _onlyFixed = new CheckBox();
        _onlyFixed.Text = "仅已纠正";
        _onlyFixed.AutoSize = true;
        _onlyFixed.Location = new Point(330, 103);
        _onlyFixed.BackColor = Theme.Bg;
        _onlyFixed.ForeColor = Theme.Text;
        _onlyFixed.Font = Theme.F(9f, FontStyle.Regular);
        _onlyFixed.CheckedChanged += delegate { if (!_loading) ApplyFilter(); };
        Controls.Add(_onlyFixed);

        _showRemoved = new CheckBox();
        _showRemoved.Text = "显示已移除";
        _showRemoved.AutoSize = true;
        _showRemoved.Location = new Point(434, 103);
        _showRemoved.BackColor = Theme.Bg;
        _showRemoved.ForeColor = Theme.Text;
        _showRemoved.Font = Theme.F(9f, FontStyle.Regular);
        _showRemoved.CheckedChanged += delegate { if (!_loading) ApplyFilter(); };
        Controls.Add(_showRemoved);

        _flow = new FlowLayoutPanel();
        _flow.Location = new Point(12, 136);
        _flow.Size = new Size(986, 474);
        _flow.BackColor = Theme.Bg;
        _flow.AutoScroll = true;
        _flow.WrapContents = true;
        _flow.FlowDirection = FlowDirection.LeftToRight;
        _flow.Padding = new Padding(2);
        Controls.Add(_flow);

        _prev = new GoldBtn();
        _prev.Text = "上一页";
        _prev.Location = new Point(16, 622);
        _prev.Size = new Size(90, 34);
        _prev.Small = true;
        _prev.Click += delegate { if (_page > 0) { _page--; ApplyFilter(); } };
        Controls.Add(_prev);

        _next = new GoldBtn();
        _next.Text = "下一页";
        _next.Location = new Point(112, 622);
        _next.Size = new Size(90, 34);
        _next.Small = true;
        _next.Click += delegate { if (_page + 1 < _pageCount) { _page++; ApplyFilter(); } };
        Controls.Add(_next);

        _pageInfo = UiUtil.Label("", 9f, Theme.Sub, FontStyle.Regular);
        _pageInfo.Location = new Point(216, 630);
        Controls.Add(_pageInfo);

        _exportFix = new GoldBtn();
        _exportFix.Text = "导出纠正";
        _exportFix.Location = new Point(792, 622);
        _exportFix.Size = new Size(94, 34);
        _exportFix.Small = true;
        _exportFix.Click += delegate { ExportFixes(); };
        Controls.Add(_exportFix);

        _importFix = new GoldBtn();
        _importFix.Text = "导入纠正";
        _importFix.Location = new Point(894, 622);
        _importFix.Size = new Size(94, 34);
        _importFix.Small = true;
        _importFix.Click += delegate { ImportFixes(); };
        Controls.Add(_importFix);

        _tip = new ToolTip();
        _tip.AutoPopDelay = 15000;
        _tip.InitialDelay = 500;
        _tip.ReshowDelay = 300;
        _tip.SetToolTip(_onlyUnique, "只显示带有独特属性（特殊词条）的装备；独特属性会显示在卡片的悬停提示里。");
        _tip.SetToolTip(_onlyFixed, "只显示已经做过识别纠正标记的图标；标记可以用导出/导入纠正来交给别人或合并回来。");
        _tip.SetToolTip(_showRemoved, "网站的装备索引默认隐藏已下架/已移除的条目；勾选后显示这些原始数据（卡片会标“已移除”）。");
        _tip.SetToolTip(_catCombo, "“全部装备”包含装备和饰品，对应网站装备页的总数（当前默认可见 1970 件）；单独的“装备”不含饰品，为 1611 件。");
    }

    private ComboBox MakeCombo(int x, int y, int w)
    {
        ComboBox c = new ComboBox();
        c.DropDownStyle = ComboBoxStyle.DropDownList;
        c.FlatStyle = FlatStyle.Flat;
        c.BackColor = Theme.Card;
        c.ForeColor = Theme.Text;
        c.Font = Theme.F(9f, FontStyle.Regular);
        c.Location = new Point(x, y);
        c.Size = new Size(w, 26);
        return c;
    }

    private static int CategoryIndex(string cat)
    {
        for (int i = 0; i < CatOrder.Length; i++) if (CatOrder[i] == cat) return i;
        return CatOrder.Length;
    }

    private static string CatLabel(string cat)
    {
        int i = CategoryIndex(cat);
        return i < CatZh.Length ? CatZh[i] : cat;
    }

    private static string SubZhFor(EncyEntry e)
    {
        if (string.IsNullOrEmpty(e.Subtype)) return "";
        string z;
        if (SubtypeZh.TryGetValue(e.Subtype, out z)) return z;
        return e.Subtype;
    }

    private void LoadData()
    {
        if (AppData.DataDir == null)
        {
            _loadError = "数据目录未初始化";
            return;
        }
        string path = Path.Combine(AppData.DataDir, "encyclopedia.json");
        if (!File.Exists(path))
        {
            _loadError = "缺少 data/encyclopedia.json";
            return;
        }
        try
        {
            string txt = File.ReadAllText(path, Encoding.UTF8);
            Dictionary<string, object> root = (Dictionary<string, object>)Json.Parse(txt);
            List<object> arr = root.ContainsKey("items") ? (List<object>)root["items"] : new List<object>();
            for (int i = 0; i < arr.Count; i++)
            {
                Dictionary<string, object> d = (Dictionary<string, object>)arr[i];
                EncyEntry e = new EncyEntry();
                e.Id = Json.Str(d, "id", "");
                e.Name = Json.Str(d, "name", e.Id);
                e.NameEn = Json.Str(d, "en", "");
                e.Grade = Json.Str(d, "grade", "COM");
                e.Level = Json.Int(d, "level", 0);
                e.Category = Json.Str(d, "category", "other");
                e.Subtype = Json.Str(d, "subtype", "");
                e.Sprite = Json.Str(d, "sprite", "");
                e.Variant = Json.Str(d, "variant", "");
                e.UniqueId = Json.Int(d, "uniqueId", 0);
                e.UniqueText = Json.Str(d, "unique", "");
                e.UniqueZh = Json.Str(d, "uniqueZh", "");
                e.BaseStats = ReadStringList(d, "baseStats");
                e.InherentStats = ReadStringList(d, "inherentStats");
                e.Removed = Json.Bool(d, "removed", false);
                e.Lost = !string.IsNullOrEmpty(e.NameEn) && e.NameEn.StartsWith("Lost ", StringComparison.OrdinalIgnoreCase);
                e.CategoryZh = CatLabel(e.Category);
                e.SubtypeZh = SubZhFor(e);
                StringBuilder sb = new StringBuilder();
                sb.Append(e.Name).Append(' ').Append(e.NameEn).Append(' ').Append(e.Id)
                  .Append(' ').Append(e.Sprite).Append(' ').Append(e.Subtype).Append(' ')
                  .Append(e.SubtypeZh).Append(' ').Append(e.CategoryZh).Append(' ')
                  .Append(e.Category).Append(' ').Append(e.Variant).Append(' ').Append(e.UniqueText)
                  .Append(' ').Append(e.UniqueZh);
                for (int k = 0; k < e.BaseStats.Count; k++) sb.Append(' ').Append(e.BaseStats[k]);
                for (int k = 0; k < e.InherentStats.Count; k++) sb.Append(' ').Append(e.InherentStats[k]);
                if (e.Removed) sb.Append(" 已移除 removed");
                if (e.Lost) sb.Append(" lost 失落");
                if (e.Subtype == "BOW") sb.Append(" 弓箭");
                if (e.Subtype == "ARROW") sb.Append(" 箭矢");
                if (e.Subtype == "CROSSBOW") sb.Append(" 弩箭");
                if (e.Category == "relic") sb.Append(" 圣物");
                if (e.Category == "reliquary") sb.Append(" 圣物匣");
                e.SearchBlob = sb.ToString().ToLowerInvariant();
                _all.Add(e);
            }
            _all.Sort(CompareEntry);
        }
        catch (Exception ex)
        {
            _loadError = "读取图鉴数据失败：" + ex.Message;
        }
    }

    private static int CompareEntry(EncyEntry a, EncyEntry b)
    {
        int ca = CategoryIndex(a.Category), cb = CategoryIndex(b.Category);
        if (ca != cb) return ca.CompareTo(cb);
        int n = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        if (n != 0) return n;
        n = string.Compare(a.Variant, b.Variant, StringComparison.OrdinalIgnoreCase);
        if (n != 0) return n;
        int ga = AppData.GradeIndex(a.Grade), gb = AppData.GradeIndex(b.Grade);
        if (ga != gb) return ga.CompareTo(gb);
        if (a.Level != b.Level) return a.Level.CompareTo(b.Level);
        return string.Compare(a.Id, b.Id, StringComparison.Ordinal);
    }

    private void SetupFilters()
    {
        _loading = true;
        _catCombo.Items.Clear();
        _catCombo.Items.Add("全部分类");
        _catCombo.Items.Add("全部装备");
        for (int i = 0; i < CatZh.Length; i++) _catCombo.Items.Add(CatZh[i]);

        _gradeCombo.Items.Clear();
        _gradeCombo.Items.Add("全部品质");
        for (int i = 0; i < AppData.GradeOrder.Length; i++)
        {
            string code = AppData.GradeOrder[i];
            GradeInfo g = AppData.Grade(code);
            _gradeCombo.Items.Add(g.Zh + " " + code);
        }

        List<int> levels = new List<int>();
        for (int i = 0; i < _all.Count; i++)
        {
            int lv = _all[i].Level;
            if (lv > 0 && !levels.Contains(lv)) levels.Add(lv);
        }
        levels.Sort();
        _levelValues = levels.ToArray();
        _levelCombo.Items.Clear();
        _levelCombo.Items.Add("全部等级");
        for (int i = 0; i < _levelValues.Length; i++) _levelCombo.Items.Add("Lv." + _levelValues[i]);

        if (_catCombo.Items.Count > 0) _catCombo.SelectedIndex = 0;
        if (_gradeCombo.Items.Count > 0) _gradeCombo.SelectedIndex = 0;
        if (_levelCombo.Items.Count > 0) _levelCombo.SelectedIndex = 0;

        int ec = 0, ac = 0, mc = 0, rc = 0, qc = 0;
        for (int i = 0; i < _all.Count; i++)
        {
            switch (_all[i].Category)
            {
                case "equipment": ec++; break;
                case "accessory": ac++; break;
                case "material": mc++; break;
                case "relic": rc++; break;
                case "reliquary": qc++; break;
            }
        }
        if (!string.IsNullOrEmpty(_loadError))
        {
            _desc.Text = _loadError;
        }
        _loading = false;
    }

    private void ResetFilters()
    {
        _loading = true;
        _search.Text = "";
        if (_catCombo.Items.Count > 0) _catCombo.SelectedIndex = 0;
        if (_gradeCombo.Items.Count > 0) _gradeCombo.SelectedIndex = 0;
        if (_levelCombo.Items.Count > 0) _levelCombo.SelectedIndex = 0;
        _onlyUnique.Checked = false;
        _onlyFixed.Checked = false;
        _showRemoved.Checked = false;
        _loading = false;
        _page = 0;
        ApplyFilter();
    }

    private void ExportFixes()
    {
        using (SaveFileDialog d = new SaveFileDialog())
        {
            d.Filter = "识别修正 JSON (*.json)|*.json|所有文件 (*.*)|*.*";
            d.FileName = "recognition_fixes_export.json";
            d.InitialDirectory = Application.StartupPath;
            if (d.ShowDialog(this.FindForm()) == DialogResult.OK)
            {
                bool ok = RecognitionFixes.Export(d.FileName);
                MessageBox.Show(this.FindForm(), ok ? "已导出识别纠正文件：\n" + d.FileName : "导出失败。",
                    "识别纠正", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    private void ImportFixes()
    {
        using (OpenFileDialog d = new OpenFileDialog())
        {
            d.Filter = "识别修正 JSON (*.json)|*.json|所有文件 (*.*)|*.*";
            d.InitialDirectory = Application.StartupPath;
            if (d.ShowDialog(this.FindForm()) == DialogResult.OK)
            {
                int added, merged, conflicts;
                string msg = RecognitionFixes.ImportMerge(d.FileName, out added, out merged, out conflicts);
                ApplyFilter();
                MessageBox.Show(this.FindForm(), msg + "\n\n文件：" + d.FileName,
                    "识别纠正", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    private void ApplyFilter()
    {
        if (_all.Count == 0)
        {
            _filtered.Clear();
            _page = 0; _pageCount = 1;
            _count.Text = string.IsNullOrEmpty(_loadError) ? "暂无图鉴数据" : _loadError;
            _pageInfo.Text = "";
            ClearCards();
            _prev.Enabled = false;
            _next.Enabled = false;
            return;
        }

        bool gearGroup = _catCombo.SelectedIndex == 1;
        string cat = _catCombo.SelectedIndex >= 2 ? CatOrder[_catCombo.SelectedIndex - 2] : null;
        string grade = _gradeCombo.SelectedIndex > 0 ? AppData.GradeOrder[_gradeCombo.SelectedIndex - 1] : null;
        int level = _levelCombo.SelectedIndex > 0 ? _levelValues[_levelCombo.SelectedIndex - 1] : -1;
        string q = (_search.Text ?? "").Trim().ToLowerInvariant();

        _filtered.Clear();
        for (int i = 0; i < _all.Count; i++)
        {
            EncyEntry e = _all[i];
            if (!_showRemoved.Checked && e.Removed) continue;
            if (gearGroup)
            {
                if (e.Category != "equipment" && e.Category != "accessory") continue;
            }
            else if (cat != null && e.Category != cat) continue;
            if (grade != null && e.Grade != grade) continue;
            if (level >= 0 && e.Level != level) continue;
            if (_onlyUnique.Checked && e.UniqueId <= 0) continue;
            if (_onlyFixed.Checked && !RecognitionFixes.HasFix(e.Sprite)) continue;
            if (q.Length > 0 && e.SearchBlob.IndexOf(q, StringComparison.Ordinal) < 0) continue;
            _filtered.Add(e);
        }

        _pageCount = Math.Max(1, (_filtered.Count + PageSize - 1) / PageSize);
        if (_page >= _pageCount) _page = _pageCount - 1;
        if (_page < 0) _page = 0;

        int visibleTotal = 0;
        for (int i = 0; i < _all.Count; i++) if (!_all[i].Removed) visibleTotal++;
        _count.Text = _showRemoved.Checked
            ? "筛选 " + _filtered.Count + " 件 / 全部 " + _all.Count + " 件"
            : "筛选 " + _filtered.Count + " 件 / 可见 " + visibleTotal + " 件";
        if (_filtered.Count == 0)
        {
            _pageInfo.Text = "第 0 / 0 页";
        }
        else
        {
            _pageInfo.Text = "第 " + (_page + 1) + " / " + _pageCount + " 页";
        }
        _prev.Enabled = _page > 0;
        _next.Enabled = _page + 1 < _pageCount;

        ClearCards();
        if (_filtered.Count == 0)
        {
            Label none = UiUtil.Label("没有匹配的物品。试试更换分类/品质/等级，或清空搜索词。", 9.5f, Theme.Sub, FontStyle.Regular);
            none.Margin = new Padding(8, 24, 8, 8);
            _flow.Controls.Add(none);
            return;
        }

        _flow.SuspendLayout();
        int start = _page * PageSize;
        int end = Math.Min(_filtered.Count, start + PageSize);
        for (int i = start; i < end; i++)
        {
            CatalogCard card = new CatalogCard(_filtered[i]);
            EncyEntry item = _filtered[i];
            card.OnActivate = delegate { OpenFixDialog(item); };
            _tip.SetToolTip(card, FullTip(item));
            _flow.Controls.Add(card);
        }
        _flow.ResumeLayout();
        _flow.AutoScrollPosition = new Point(0, 0);
    }

    private static string FullTip(EncyEntry e)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append(e.Name);
        if (!string.IsNullOrEmpty(e.Variant)) sb.Append(" ").Append(e.Variant);
        if (!string.IsNullOrEmpty(e.NameEn) && e.NameEn != e.Name) sb.Append("\n").Append(e.NameEn);
        if (!string.IsNullOrEmpty(e.Variant)) sb.Append("\n变体 ").Append(e.Variant).Append("：同一装备的不同特殊词条");
        if (e.BaseStats.Count > 0)
        {
            sb.Append("\n基础属性：");
            for (int i = 0; i < e.BaseStats.Count; i++) sb.Append("\n  ").Append(e.BaseStats[i]);
        }
        if (e.InherentStats.Count > 0)
        {
            sb.Append("\n固有属性：");
            for (int i = 0; i < e.InherentStats.Count; i++) sb.Append("\n  ").Append(e.InherentStats[i]);
        }
        if (e.UniqueId > 0) sb.Append("\n独特属性：").Append(UniqueDisplay(e));
        if (e.Removed) sb.Append("\n状态：已移除/当前不可获得（勾选“显示已移除”可查看）");
        if (e.Lost) sb.Append("\nLost 装备：裂谷宝箱装备");
        sb.Append("\n分类：").Append(e.CategoryZh);
        if (!string.IsNullOrEmpty(e.SubtypeZh)) sb.Append(" · ").Append(e.SubtypeZh);
        sb.Append("\n品质：").Append(AppData.Grade(e.Grade).Zh).Append(" ").Append(e.Grade);
        sb.Append("\n等级：").Append(e.Level > 0 ? "Lv." + e.Level : "无");
        string ac = RecognitionFixes.CategoryFor(e.Sprite, e.Category);
        sb.Append("\n助手识别类型：").Append(CatLabel(ac));
        if (RecognitionFixes.HasFix(e.Sprite)) sb.Append("\n已标记：已纠正");
        sb.Append("\n编号：").Append(e.Id).Append("  /  图标：").Append(e.Sprite);
        sb.Append("\n点击卡片可查看详情并修正识别。");
        return sb.ToString();
    }

    private static string UniqueDisplay(EncyEntry e)
    {
        if (e.UniqueId <= 0) return "（该物品没有独特属性）";
        if (!string.IsNullOrEmpty(e.UniqueZh)) return e.UniqueZh;
        if (!string.IsNullOrEmpty(e.UniqueText)) return e.UniqueText;
        return "（独特词条文本未收录，ID " + e.UniqueId + "；Lost 装备词条可能随机）";
    }

    private void OpenFixDialog(EncyEntry e)
    {
        string display = e.Name + (string.IsNullOrEmpty(e.Variant) ? "" : " " + e.Variant);
        string current = RecognitionFixes.CategoryFor(e.Sprite, e.Category);

        Form dlg = new Form();
        dlg.Text = "物品详情 / 识别纠正";
        dlg.ClientSize = new Size(620, 636);
        dlg.StartPosition = FormStartPosition.CenterParent;
        dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
        dlg.MaximizeBox = false;
        dlg.MinimizeBox = false;
        dlg.ShowInTaskbar = false;
        dlg.BackColor = Theme.Bg;
        dlg.ForeColor = Theme.Text;
        dlg.Font = Theme.F(9f, FontStyle.Regular);

        Label title = UiUtil.Label("物品详情 / 识别纠正", 12f, Theme.Gold, FontStyle.Bold);
        title.Location = new Point(16, 12);
        dlg.Controls.Add(title);

        PictureBox pb = new PictureBox();
        pb.Location = new Point(16, 46);
        pb.Size = new Size(64, 64);
        pb.BackColor = AppData.Grade(e.Grade).BorderColor;
        pb.SizeMode = PictureBoxSizeMode.Zoom;
        pb.Image = EncyclopediaImages.Get(e.Sprite);
        dlg.Controls.Add(pb);

        Label info1 = UiUtil.Label(display, 11f, Theme.Text, FontStyle.Bold);
        info1.Location = new Point(92, 44);
        dlg.Controls.Add(info1);

        string kind = "分类：" + e.CategoryZh + (string.IsNullOrEmpty(e.SubtypeZh) ? "" : " · " + e.SubtypeZh);
        Label info2 = UiUtil.Label(kind, 9f, Theme.Sub, FontStyle.Regular);
        info2.Location = new Point(92, 74);
        dlg.Controls.Add(info2);

        string ql = "品质：" + AppData.Grade(e.Grade).Zh + " " + e.Grade + (e.Level > 0 ? " · Lv." + e.Level : " · 无等级");
        Label info3 = UiUtil.Label(ql + "    编号：" + e.Id, 9f, Theme.Sub, FontStyle.Regular);
        info3.Location = new Point(92, 96);
        dlg.Controls.Add(info3);

        string vn = string.IsNullOrEmpty(e.Variant)
            ? "A/B 变体说明：同一装备可有不同的特殊词条。"
            : "变体 " + e.Variant + "：同一装备的不同特殊词条。";
        Label info4 = UiUtil.Label(vn, 9f, Theme.Sub, FontStyle.Regular);
        info4.Location = new Point(92, 118);
        dlg.Controls.Add(info4);

        StringBuilder attrText = new StringBuilder();
        if (e.BaseStats.Count > 0)
        {
            attrText.Append("基础属性");
            for (int i = 0; i < e.BaseStats.Count; i++) attrText.Append("\n  ").Append(e.BaseStats[i]);
        }
        if (e.InherentStats.Count > 0)
        {
            if (attrText.Length > 0) attrText.Append("\n\n");
            attrText.Append("固有属性");
            for (int i = 0; i < e.InherentStats.Count; i++) attrText.Append("\n  ").Append(e.InherentStats[i]);
        }
        if (attrText.Length == 0) attrText.Append("（该物品没有基础/固有属性数据）");
        Label attr = UiUtil.Label(attrText.ToString(), 9f, Theme.Text, FontStyle.Regular);
        attr.Location = new Point(16, 142);
        attr.MaximumSize = new Size(580, 150);
        dlg.Controls.Add(attr);

        Label uh = UiUtil.Label("独特属性", 9.5f, Theme.Gold, FontStyle.Bold);
        uh.Location = new Point(16, 304);
        dlg.Controls.Add(uh);

        Label ut = UiUtil.Label(UniqueDisplay(e), 9f, e.UniqueId > 0 ? Theme.Text : Theme.Sub, FontStyle.Regular);
        ut.Location = new Point(16, 328);
        ut.MaximumSize = new Size(580, 80);
        dlg.Controls.Add(ut);

        Label ch = UiUtil.Label("识别纠正", 9.5f, Theme.Gold, FontStyle.Bold);
        ch.Location = new Point(16, 422);
        dlg.Controls.Add(ch);

        Label scope = UiUtil.Label("修正按图标生效：该图标对应的所有品质和 A/B 变体会共用这条修正。", 8.7f, Theme.Sub, FontStyle.Regular);
        scope.Location = new Point(16, 448);
        scope.MaximumSize = new Size(580, 36);
        dlg.Controls.Add(scope);

        Label tl = UiUtil.Label("助手识别类型", 9f, Theme.Sub, FontStyle.Regular);
        tl.Location = new Point(16, 492);
        dlg.Controls.Add(tl);

        ComboBox cat = new ComboBox();
        cat.DropDownStyle = ComboBoxStyle.DropDownList;
        cat.FlatStyle = FlatStyle.Flat;
        cat.BackColor = Theme.Card;
        cat.ForeColor = Theme.Text;
        cat.Location = new Point(122, 488);
        cat.Size = new Size(170, 26);
        for (int i = 0; i < CatZh.Length; i++) cat.Items.Add(CatZh[i]);
        int cidx = 0;
        for (int i = 0; i < CatOrder.Length; i++) if (CatOrder[i] == current) cidx = i;
        cat.SelectedIndex = cidx;
        dlg.Controls.Add(cat);

        Label hint = UiUtil.Label("这里只修改识别后的类型；图标匹配本身保持不变，同一图标的所有品质和 A/B 变体共用这条类型修正。", 8.5f, Theme.Sub, FontStyle.Regular);
        hint.Location = new Point(16, 524);
        hint.MaximumSize = new Size(580, 40);
        dlg.Controls.Add(hint);

        GoldBtn save = new GoldBtn();
        save.Text = "保存纠正";
        save.Location = new Point(16, 578);
        save.Size = new Size(126, 34);
        dlg.Controls.Add(save);

        GoldBtn clear = new GoldBtn();
        clear.Text = "清除纠正";
        clear.Location = new Point(152, 578);
        clear.Size = new Size(110, 34);
        dlg.Controls.Add(clear);

        GoldBtn cancel = new GoldBtn();
        cancel.Text = "取消";
        cancel.Location = new Point(272, 578);
        cancel.Size = new Size(90, 34);
        cancel.DialogResult = DialogResult.Cancel;
        dlg.Controls.Add(cancel);

        dlg.AcceptButton = save;
        dlg.CancelButton = cancel;

        save.Click += delegate
        {
            string category = CatOrder[Math.Max(0, Math.Min(CatOrder.Length - 1, cat.SelectedIndex))];
            RecognitionFixes.Set(e.Sprite, category, false);
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };
        clear.Click += delegate
        {
            RecognitionFixes.Clear(e.Sprite);
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        dlg.ShowDialog(this.FindForm());
        dlg.Dispose();
        ApplyFilter();
    }

    private void ClearCards()
    {
        _flow.SuspendLayout();
        while (_flow.Controls.Count > 0)
        {
            Control c = _flow.Controls[0];
            _flow.Controls.RemoveAt(0);
            c.Dispose();
        }
        _flow.ResumeLayout();
    }

    // 供内部命令/诊断使用，不改变用户可见布局。
    public string DebugReport()
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("entries=").Append(_all.Count)
          .Append(" shown=").Append(_filtered.Count)
          .Append(" page=").Append(_filtered.Count == 0 ? 0 : _page + 1)
          .Append("/").Append(_pageCount);
        if (!string.IsNullOrEmpty(_loadError)) sb.Append(" error=").Append(_loadError);
        return sb.ToString();
    }

    public string DebugSearch(string query, string category, string grade, int level)
    {
        _loading = true;
        _search.Text = query ?? "";
        int ci = 0;
        if (!string.IsNullOrEmpty(category) && category != "all")
        {
            if (category == "gear" || category == "全部装备" || category == "全部装备（含饰品）") ci = 1;
            else for (int i = 0; i < CatOrder.Length; i++)
                if (CatOrder[i] == category || CatZh[i] == category) ci = i + 2;
        }
        _catCombo.SelectedIndex = ci;

        int gi = 0;
        if (!string.IsNullOrEmpty(grade) && grade != "all")
        {
            for (int i = 0; i < AppData.GradeOrder.Length; i++)
                if (AppData.GradeOrder[i] == grade) gi = i + 1;
        }
        _gradeCombo.SelectedIndex = gi;

        int li = 0;
        if (level > 0 && _levelValues != null)
        {
            for (int i = 0; i < _levelValues.Length; i++)
                if (_levelValues[i] == level) { li = i + 1; break; }
        }
        _levelCombo.SelectedIndex = li;
        _onlyUnique.Checked = false;
        _onlyFixed.Checked = false;
        _showRemoved.Checked = false;
        _loading = false;
        _page = 0;
        ApplyFilter();

        StringBuilder sb = new StringBuilder();
        sb.Append("shown=").Append(_filtered.Count).Append(" page=")
          .Append(_filtered.Count == 0 ? 0 : _page + 1).Append("/").Append(_pageCount);
        for (int i = 0; i < _filtered.Count && i < 5; i++)
            sb.Append(" | ").Append(_filtered[i].Id).Append(" ").Append(_filtered[i].Name)
              .Append(" ").Append(_filtered[i].Category).Append("/").Append(_filtered[i].Grade);
        return sb.ToString();
    }

    public string DebugReset()
    {
        ResetFilters();
        return DebugReport();
    }

    public string DebugOnlyUnique(bool only)
    {
        _loading = true;
        _onlyUnique.Checked = only;
        _loading = false;
        _page = 0;
        ApplyFilter();
        return "onlyUnique=" + only + " " + DebugReport();
    }

    public string DebugOnlyFixed(bool only)
    {
        _loading = true;
        _onlyFixed.Checked = only;
        _loading = false;
        _page = 0;
        ApplyFilter();
        return "onlyFixed=" + only + " " + DebugReport();
    }

    public string DebugShowRemoved(bool show)
    {
        _loading = true;
        _showRemoved.Checked = show;
        _loading = false;
        _page = 0;
        ApplyFilter();
        return "showRemoved=" + show + " " + DebugReport();
    }

    public string DebugDetail(string id)
    {
        for (int i = 0; i < _all.Count; i++)
        {
            if (_all[i].Id != id) continue;
            EncyEntry e = _all[i];
            Action show = delegate { OpenFixDialog(e); };
            if (IsHandleCreated) BeginInvoke(show); else show();
            return "opening " + e.Id + " " + e.Name + " " + e.Variant;
        }
        return "not found " + id;
    }

    private sealed class CatalogCard : Control
    {
        private readonly EncyEntry _e;
        private bool _hover;
        public Action OnActivate;

        public CatalogCard(EncyEntry e)
        {
            _e = e;
            Size = new Size(183, 132);
            Margin = new Padding(3, 3, 3, 3);
            BackColor = Theme.Card;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location) && OnActivate != null)
                OnActivate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = _hover ? Theme.CardHover : Theme.Card;
            bool hasUnique = _e.UniqueId > 0;
            using (GraphicsPath path = Theme.Round(r, 5))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                using (Pen p = new Pen(hasUnique ? Theme.Gold : Theme.Border, hasUnique ? 1.5f : 1f)) g.DrawPath(p, path);
            }
            GradeInfo grade = AppData.Grade(_e.Grade);
            using (SolidBrush gb = new SolidBrush(grade.BorderColor))
                g.FillRectangle(gb, 2, Height - 4, Width - 4, 2);

            Rectangle ir = new Rectangle(8, 8, 42, 42);
            // 和游戏一致：图标底板按品质着色，底部品质色条只作为补充。
            using (SolidBrush bg = new SolidBrush(grade.BorderColor)) g.FillRectangle(bg, ir);
            using (Pen ib = new Pen(Color.FromArgb(90, 0, 0, 0), 1f)) g.DrawRectangle(ib, ir);
            Image img = EncyclopediaImages.Get(_e.Sprite);
            if (img != null)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(img, new Rectangle(10, 10, 38, 38));
            }
            else using (SolidBrush qb = new SolidBrush(Theme.Sub))
            {
                using (Font qf = Theme.F(14f, FontStyle.Bold))
                    TextRenderer.DrawText(g, "?", qf, ir, Theme.Sub,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            string nm = _e.Name + (string.IsNullOrEmpty(_e.Variant) ? "" : " " + _e.Variant);
            using (Font nf = Theme.F(8.6f, FontStyle.Bold))
                TextRenderer.DrawText(g, nm, nf, new Rectangle(56, 5, 121, 34), _e.Removed ? Theme.Sub : Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string gl = (hasUnique ? "★ " : "") + grade.Zh + " " + _e.Grade + (_e.Level > 0 ? "  ·  Lv." + _e.Level : "");
            using (Font gf = Theme.F(8.0f, FontStyle.Regular))
                TextRenderer.DrawText(g, gl, gf, new Rectangle(56, 41, 122, 17), grade.BorderColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            string cl = "分类：" + _e.CategoryZh + (string.IsNullOrEmpty(_e.SubtypeZh) ? "" : " · " + _e.SubtypeZh);
            using (Font cf = Theme.F(8.2f, FontStyle.Regular))
                TextRenderer.DrawText(g, cl, cf, new Rectangle(8, 56, 168, 18), Theme.Gold,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            string ac = RecognitionFixes.CategoryFor(_e.Sprite, _e.Category);
            bool fixedOnce = RecognitionFixes.HasFix(_e.Sprite);
            string al = (fixedOnce ? "✓ " : "") + "助手识别类型：" + CatLabel(ac);
            Color alc = (ac != _e.Category || fixedOnce) ? Theme.Gold : Theme.Green;
            using (Font tf = Theme.F(7.5f, FontStyle.Regular))
                TextRenderer.DrawText(g, al, tf, new Rectangle(8, 77, 168, 18), alc,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            string il = "#" + _e.Id + "  " + _e.Sprite;
            using (Font idf = Theme.F(7.2f, FontStyle.Regular))
                TextRenderer.DrawText(g, il, idf, new Rectangle(8, 100, 168, 16), Theme.Sub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
