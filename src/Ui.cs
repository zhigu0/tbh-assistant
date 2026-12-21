using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

public static class Theme
{
    public static readonly Color Bg = Color.FromArgb(21, 18, 13);
    public static readonly Color PanelBg = Color.FromArgb(31, 26, 18);
    public static readonly Color Card = Color.FromArgb(38, 32, 22);
    public static readonly Color CardHover = Color.FromArgb(52, 44, 30);
    public static readonly Color Border = Color.FromArgb(58, 50, 35);
    public static readonly Color Text = Color.FromArgb(234, 223, 199);
    public static readonly Color Sub = Color.FromArgb(168, 155, 126);
    public static readonly Color Gold = Color.FromArgb(216, 184, 64);
    public static readonly Color GoldDark = Color.FromArgb(160, 132, 38);
    public static readonly Color Green = Color.FromArgb(90, 170, 90);
    public static readonly Color Red = Color.FromArgb(210, 80, 70);

    public static Font F(float size, FontStyle style)
    {
        try { return new Font("Microsoft YaHei UI", size, style); }
        catch { return new Font(FontFamily.GenericSansSerif, size, style); }
    }

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        GraphicsPath p = new GraphicsPath();
        if (radius <= 0) { p.AddRectangle(r); return p; }
        int d = radius * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

public sealed class GoldBtn : Button
{
    private bool _hover;
    public bool Small;
    public bool Toggled;
    public Color OnColor = Color.FromArgb(70, 56, 24);
    public Color OnBorder = Theme.Gold;
    public Color OnText = Theme.Text;
    public Color OffColor = Color.FromArgb(52, 43, 26);
    public Color OffBorder = Theme.Border;
    public Color HoverColor = Theme.CardHover;
    public Color HoverBorder = Theme.Border;

    public GoldBtn()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Font = Theme.F(9f, FontStyle.Bold);
        BackColor = Color.FromArgb(60, 50, 28);
        ForeColor = Theme.Text;
        UseVisualStyleBackColor = false;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill = Toggled ? OnColor : (_hover ? HoverColor : OffColor);
        Color border = Toggled ? OnBorder : (Enabled ? (_hover ? HoverBorder : OffBorder) : Color.FromArgb(40, 34, 24));
        using (GraphicsPath p = Theme.Round(r, 5))
        {
            using (SolidBrush b = new SolidBrush(fill)) e.Graphics.FillPath(b, p);
            using (Pen pen = new Pen(border, Toggled ? 2f : 1f)) e.Graphics.DrawPath(pen, p);
        }
        Color textColor = Enabled ? (Toggled ? OnText : Theme.Text) : Theme.Sub;
        TextRenderer.DrawText(e.Graphics, Text, Font, r, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

// 主题化复选框：标准 WinForms 复选框禁用时文字使用系统深灰，在深色界面几乎不可读。
// 自绘方框/勾和文字：启用态与原生外观接近，禁用态文字改用 Theme.Sub，仍保留禁用功能和勾选状态。
public sealed class ReadableCheckBox : CheckBox
{
    private bool _hover;

    public ReadableCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        Size ts = TextRenderer.MeasureText(Text ?? "", Font);
        return new Size(ts.Width + 24, Math.Max(ts.Height + 2, 20));
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int boxSize = 13;
        int boxX = 2;
        int boxY = (Height - boxSize) / 2;
        if (boxY < 0) boxY = 0;
        Rectangle box = new Rectangle(boxX, boxY, boxSize, boxSize);

        Color fill, border, check, text;
        if (Enabled)
        {
            fill = _hover ? Color.FromArgb(248, 240, 222) : Color.FromArgb(235, 226, 205);
            border = _hover ? Theme.Gold : Color.FromArgb(120, 102, 66);
            check = Color.FromArgb(40, 32, 18);
            text = ForeColor;
        }
        else
        {
            fill = Color.FromArgb(180, 171, 152);
            border = Color.FromArgb(112, 100, 77);
            check = Color.FromArgb(70, 62, 48);
            text = Color.FromArgb(187, 173, 143);
        }
        using (GraphicsPath p = Theme.Round(box, 2))
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            using (Pen pen = new Pen(border, 1.4f)) g.DrawPath(pen, p);
        }
        if (CheckState == CheckState.Checked)
        {
            using (Pen pen = new Pen(check, 2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new Point[]
                {
                    new Point(box.Left + 3, box.Top + 7),
                    new Point(box.Left + 6, box.Top + 10),
                    new Point(box.Left + 11, box.Top + 4)
                });
            }
        }
        else if (CheckState == CheckState.Indeterminate)
        {
            using (Pen pen = new Pen(check, 2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, box.Left + 3, box.Top + boxSize / 2, box.Right - 3, box.Top + boxSize / 2);
            }
        }
        Rectangle tr = new Rectangle(20, 0, Math.Max(0, Width - 22), Height);
        if (tr.Width > 0)
            TextRenderer.DrawText(g, Text ?? "", Font, tr, text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues && tr.Width > 0)
        {
            Rectangle fr = new Rectangle(20, 1, Math.Max(0, Width - 22), Math.Max(0, Height - 3));
            ControlPaint.DrawFocusRectangle(g, fr, text, BackColor);
        }
    }
}

// 仓库页签：模仿游戏里的小号数字标签，选中项用橙色高亮。
public sealed class GameTabButton : Button
{
    private bool _hover;
    private bool _active;

    public bool Active
    {
        get { return _active; }
        set { if (_active != value) { _active = value; Invalidate(); } }
    }

    public GameTabButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Font = Theme.F(10f, FontStyle.Bold);
        BackColor = Theme.PanelBg;
        ForeColor = Theme.Text;
        UseVisualStyleBackColor = false;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.PanelBg);
        Rectangle r = new Rectangle(1, 1, Width - 3, Height - 2);
        Color fill, border, text;
        if (_active)
        {
            fill = Color.FromArgb(190, 98, 33);
            border = Color.FromArgb(250, 193, 82);
            text = Color.White;
        }
        else if (_hover)
        {
            fill = Color.FromArgb(82, 45, 21);
            border = Color.FromArgb(203, 141, 55);
            text = Color.FromArgb(240, 211, 151);
        }
        else
        {
            fill = Color.FromArgb(59, 31, 16);
            border = Color.FromArgb(139, 91, 35);
            text = Color.FromArgb(231, 199, 126);
        }
        using (GraphicsPath p = Theme.Round(r, 4))
        {
            using (SolidBrush b = new SolidBrush(fill)) e.Graphics.FillPath(b, p);
            using (Pen pen = new Pen(border, _active ? 2f : 1f)) e.Graphics.DrawPath(pen, p);
        }
        if (_active)
        {
            using (SolidBrush b = new SolidBrush(Theme.Gold))
                e.Graphics.FillRectangle(b, r.Left + 2, r.Bottom - 3, r.Width - 4, 2);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, r, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

// 计算器里的产出物品卡片
public sealed class ItemCard : Control
{
    public string ItemId;
    public bool Selected;
    public EventHandler OnToggle;

    public ItemCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Size = new Size(150, 46);
        BackColor = Theme.Card;
    }

    protected override void OnMouseEnter(EventArgs e) { Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Selected = !Selected;
            Invalidate();
            if (OnToggle != null) OnToggle(this, EventArgs.Empty);
        }
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ItemInfo it;
        AppData.Items.TryGetValue(ItemId, out it);
        GradeInfo g = it != null ? AppData.Grade(it.Grade) : AppData.Grade("COM");
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill = Selected ? Color.FromArgb(70, 58, 30) : Color.FromArgb(28, g.DarkColor.R, g.DarkColor.G, g.DarkColor.B);
        Color border = Selected ? Theme.Gold : Color.FromArgb(90, g.BorderColor.R, g.BorderColor.G, g.BorderColor.B);
        using (GraphicsPath p = Theme.Round(r, 5))
        {
            using (SolidBrush b = new SolidBrush(fill)) e.Graphics.FillPath(b, p);
            using (Pen pen = new Pen(border, Selected ? 2f : 1f)) e.Graphics.DrawPath(pen, p);
        }

        // 品质底色条
        using (SolidBrush gb = new SolidBrush(g.BorderColor))
            e.Graphics.FillRectangle(gb, 2, Height - 5, Width - 4, 3);

        // 图标
        Image img = it != null ? AppData.GetSprite(it.Sprite) : null;
        Rectangle ir = new Rectangle(6, 7, 32, 32);
        if (img != null)
        {
            e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(img, ir);
        }

        // 名称
        Rectangle tr = new Rectangle(42, 2, Width - 46, Height - 22);
        TextRenderer.DrawText(e.Graphics, it != null ? it.Name : ItemId, Theme.F(8.5f, Selected ? FontStyle.Bold : FontStyle.Regular), tr,
            Selected ? Theme.Gold : Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.WordBreak);

        if (it != null && it.Level > 0)
            TextRenderer.DrawText(e.Graphics, "Lv." + it.Level, Theme.F(7.5f, FontStyle.Regular), new Rectangle(Width - 56, Height - 21, 50, 16), Theme.Sub, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

        if (Selected)
        {
            using (SolidBrush sb = new SolidBrush(Theme.Gold))
                e.Graphics.FillEllipse(sb, Width - 20, 5, 14, 14);
            TextRenderer.DrawText(e.Graphics, "✓", Theme.F(8f, FontStyle.Bold), new Rectangle(Width - 20, 3, 14, 16), Color.Black,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}

public static class UiUtil
{
    public static Label Label(string text, float size, Color color, FontStyle style)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = Theme.F(size, style);
        l.ForeColor = color;
        l.BackColor = Color.Transparent;
        l.AutoSize = true;
        return l;
    }

    public static Panel Card()
    {
        Panel p = new Panel();
        p.BackColor = Theme.PanelBg;
        return p;
    }
}

// 方案卡片列表：供合成计算器左侧“合成方案”和自动制作左侧“制作方案”共用。
// 2列×5行正好容纳最多10个方案；兼容 ListBox 的 Items/SelectedIndex/SelectedIndexChanged 用法。
public sealed class PlanTileList : Control
{
    private const int Columns = 2;
    private const int Rows = 5;
    private const int Gap = 6;
    private const int Pad = 4;
    private const int CardPadX = 6;
    private const int CardPadY = 5;
    private const int DetailGap = 3;
    private const TextFormatFlags MeasureFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    private readonly PlanTileItems _items;
    private int _selectedIndex = -1;
    private int _hoverIndex = -1;
    private Font _titleFont;
    private Font _detailFont;

    public event EventHandler SelectedIndexChanged;

    public PlanTileItems Items { get { return _items; } }

    public int SelectedIndex
    {
        get { return _selectedIndex; }
        set
        {
            if (value < -1) value = -1;
            if (value >= _items.Count) value = -1;
            if (value == _selectedIndex) return;
            _selectedIndex = value;
            Invalidate();
            EventHandler h = SelectedIndexChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
    }

    public PlanTileList()
    {
        _items = new PlanTileItems(this);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Default;
        BackColor = Theme.PanelBg;
        ForeColor = Theme.Text;
        Font = Theme.F(9.5f, FontStyle.Regular);
        UpdateFonts();
    }

    private void UpdateFonts()
    {
        Font f = Font;
        if (_titleFont != null) _titleFont.Dispose();
        if (_detailFont != null) _detailFont.Dispose();
        float size = f != null ? f.Size : 9.5f;
        FontFamily family = f != null ? f.FontFamily : FontFamily.GenericSansSerif;
        _titleFont = new Font(family, size, FontStyle.Bold);
        _detailFont = new Font(family, Math.Max(7f, size - 1.4f), FontStyle.Regular);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        UpdateFonts();
        Invalidate();
        base.OnFontChanged(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_titleFont != null) _titleFont.Dispose();
            if (_detailFont != null) _detailFont.Dispose();
        }
        base.Dispose(disposing);
    }

    internal void NotifyItemsCleared()
    {
        // ListBox.Items.Clear 会把 SelectedIndex 静默重置为 -1，不触发 SelectedIndexChanged。
        _selectedIndex = -1;
        _hoverIndex = -1;
        Cursor = Cursors.Default;
        Invalidate();
    }

    internal void NotifyItemRemoved(int index)
    {
        if (_selectedIndex == index)
        {
            _selectedIndex = -1;
            Invalidate();
            EventHandler h = SelectedIndexChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
        else if (_selectedIndex > index)
        {
            _selectedIndex--;
            Invalidate();
        }
        else
        {
            Invalidate();
        }
        if (_hoverIndex >= _items.Count) { _hoverIndex = -1; Cursor = Cursors.Default; }
    }

    private Rectangle GetTileRect(int index)
    {
        int innerW = ClientSize.Width - Pad * 2 - Gap * (Columns - 1);
        int innerH = ClientSize.Height - Pad * 2 - Gap * (Rows - 1);
        if (innerW <= 0 || innerH <= 0) return Rectangle.Empty;
        int tileW = innerW / Columns;
        int tileH = innerH / Rows;
        if (tileW < 8 || tileH < 8) return Rectangle.Empty;
        int col = index % Columns;
        int row = index / Columns;
        return new Rectangle(Pad + col * (tileW + Gap), Pad + row * (tileH + Gap), tileW, tileH);
    }

    private int HitTest(Point p)
    {
        int max = Math.Min(_items.Count, Columns * Rows);
        for (int i = 0; i < max; i++)
        {
            Rectangle r = GetTileRect(i);
            if (!r.IsEmpty && r.Contains(p)) return i;
        }
        return -1;
    }

    private void UpdateHover(Point p)
    {
        int idx = Enabled ? HitTest(p) : -1;
        if (idx != _hoverIndex)
        {
            _hoverIndex = idx;
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        UpdateHover(e.Location);
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled)
        {
            Focus();
            int idx = HitTest(e.Location);
            if (idx >= 0) SelectedIndex = idx;
        }
        base.OnMouseDown(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _hoverIndex = -1;
        Cursor = Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override bool IsInputKey(Keys keyData)
    {
        Keys code = keyData & Keys.KeyCode;
        if (code == Keys.Left || code == Keys.Right || code == Keys.Up || code == Keys.Down || code == Keys.Home || code == Keys.End)
            return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled || _items.Count == 0)
        {
            base.OnKeyDown(e);
            return;
        }
        int idx = _selectedIndex;
        if (idx < 0) idx = 0;
        switch (e.KeyCode)
        {
            case Keys.Left: if (idx > 0) idx--; break;
            case Keys.Right: if (idx < _items.Count - 1) idx++; break;
            case Keys.Up: if (idx >= Columns) idx -= Columns; break;
            case Keys.Down: if (idx + Columns < _items.Count) idx += Columns; break;
            case Keys.Home: idx = 0; break;
            case Keys.End: idx = _items.Count - 1; break;
            default: base.OnKeyDown(e); return;
        }
        SelectedIndex = idx;
        e.Handled = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int slots = Columns * Rows;
        for (int i = 0; i < slots; i++)
        {
            Rectangle r = GetTileRect(i);
            if (r.IsEmpty) return;
            r.Width -= 1;
            r.Height -= 1;
            if (i >= _items.Count)
            {
                DrawEmptySlot(g, r);
                continue;
            }
            DrawPlanTile(g, i, r);
        }
    }

    private void DrawEmptySlot(Graphics g, Rectangle r)
    {
        using (GraphicsPath path = Theme.Round(r, 5))
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(25, 21, 15))) g.FillPath(b, path);
            using (Pen pen = new Pen(Color.FromArgb(42, 36, 25), 1f)) g.DrawPath(pen, path);
        }
    }

    private void DrawPlanTile(Graphics g, int index, Rectangle r)
    {
        bool selected = index == _selectedIndex;
        bool hover = index == _hoverIndex && Enabled;
        Color fill, border;
        if (!Enabled)
        {
            fill = Color.FromArgb(29, 25, 17);
            border = Color.FromArgb(44, 38, 26);
        }
        else if (selected)
        {
            fill = Color.FromArgb(66, 55, 31);
            border = Theme.Gold;
        }
        else if (hover)
        {
            fill = Theme.CardHover;
            border = Theme.GoldDark;
        }
        else
        {
            fill = Theme.Card;
            border = Theme.Border;
        }
        using (GraphicsPath path = Theme.Round(r, 5))
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
            using (Pen pen = new Pen(border, selected && Enabled ? 2f : 1f)) g.DrawPath(pen, path);
        }

        string raw = _items[index] ?? "";
        string title, detail;
        SplitPlanText(raw, out title, out detail);
        Rectangle inner = new Rectangle(r.X + CardPadX, r.Y + CardPadY, r.Width - CardPadX * 2, r.Height - CardPadY * 2);
        if (inner.Width < 8 || inner.Height < 8) return;

        Color titleColor = !Enabled ? Color.FromArgb(120, 110, 90) : (selected ? Theme.Gold : Theme.Text);
        Color detailColor = !Enabled ? Color.FromArgb(88, 80, 62) : (selected ? Color.FromArgb(226, 197, 134) : Theme.Sub);

        int titleLineH = LineHeight(g, _titleFont);
        int detailLineH = detail.Length > 0 ? LineHeight(g, _detailFont) : 0;
        int titleMax = 3;
        if (detail.Length > 0)
        {
            int avail = inner.Height - detailLineH - DetailGap;
            titleMax = avail >= titleLineH ? Math.Min(3, avail / titleLineH) : 1;
        }
        if (titleMax < 1) titleMax = 1;

        bool titleCut;
        List<string> titleLines = WrapText(g, title, _titleFont, inner.Width, titleMax, out titleCut);
        int titleUsed = titleLines.Count * titleLineH;

        int detailMax = 0;
        if (detail.Length > 0)
        {
            int avail = inner.Height - titleUsed - DetailGap;
            detailMax = avail >= detailLineH ? Math.Min(2, avail / detailLineH) : 0;
        }
        bool detailCut;
        List<string> detailLines = detailMax > 0
            ? WrapText(g, detail, _detailFont, inner.Width, detailMax, out detailCut)
            : new List<string>();

        int totalH = titleUsed + (detailLines.Count > 0 ? DetailGap + detailLines.Count * detailLineH : 0);
        int y = inner.Y + Math.Max(0, (inner.Height - totalH) / 2);

        TextFormatFlags drawFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        for (int i = 0; i < titleLines.Count; i++)
        {
            Rectangle lr = new Rectangle(inner.X, y, inner.Width, titleLineH);
            TextRenderer.DrawText(g, titleLines[i], _titleFont, lr, titleColor, drawFlags);
            y += titleLineH;
        }
        if (detailLines.Count > 0)
        {
            y += DetailGap;
            for (int i = 0; i < detailLines.Count; i++)
            {
                Rectangle lr = new Rectangle(inner.X, y, inner.Width, detailLineH);
                TextRenderer.DrawText(g, detailLines[i], _detailFont, lr, detailColor, drawFlags);
                y += detailLineH;
            }
        }
    }

    private static void SplitPlanText(string raw, out string title, out string detail)
    {
        title = raw ?? "";
        detail = "";
        int p = title.LastIndexOf("  [", StringComparison.Ordinal);
        if (p >= 0 && title.EndsWith("]", StringComparison.Ordinal))
        {
            detail = title.Substring(p + 3, title.Length - p - 4);
            title = title.Substring(0, p);
        }
    }

    private static int LineHeight(Graphics g, Font font)
    {
        return Math.Max(1, TextRenderer.MeasureText(g, "国Ag", font, new Size(10000, 1000), MeasureFlags).Height);
    }

    private static int MeasureWidth(Graphics g, string text, Font font)
    {
        return TextRenderer.MeasureText(g, text, font, new Size(10000, 1000), MeasureFlags).Width;
    }

    private static List<string> WrapText(Graphics g, string text, Font font, int maxWidth, int maxLines, out bool truncated)
    {
        truncated = false;
        List<string> all = WrapAll(g, text, font, maxWidth);
        if (all.Count <= maxLines) return all;
        truncated = true;
        List<string> res = all.GetRange(0, maxLines);
        res[maxLines - 1] = Ellipsize(g, res[maxLines - 1], font, maxWidth);
        return res;
    }

    private static List<string> WrapAll(Graphics g, string text, Font font, int maxWidth)
    {
        List<string> lines = new List<string>();
        if (string.IsNullOrEmpty(text)) return lines;
        List<string> tokens = Tokenize(text);
        StringBuilder cur = new StringBuilder();
        foreach (string token in tokens)
        {
            if (token == "\n")
            {
                lines.Add(cur.ToString().TrimEnd());
                cur.Length = 0;
                continue;
            }
            if (token == " ")
            {
                if (cur.Length == 0) continue;
                if (MeasureWidth(g, cur.ToString() + " ", font) > maxWidth)
                {
                    lines.Add(cur.ToString().TrimEnd());
                    cur.Length = 0;
                }
                else cur.Append(' ');
                continue;
            }
            int tokenWidth = MeasureWidth(g, token, font);
            if (cur.Length > 0 && MeasureWidth(g, cur.ToString() + token, font) > maxWidth)
            {
                lines.Add(cur.ToString().TrimEnd());
                cur.Length = 0;
            }
            if (tokenWidth <= maxWidth)
            {
                cur.Append(token);
                continue;
            }
            // 单个英文/数字串比卡片还宽时才逐字符拆分，避免把 10-20、Lv.10~20 从中间拆开。
            foreach (char ch in token)
            {
                string cs = ch.ToString();
                if (cur.Length > 0 && MeasureWidth(g, cur.ToString() + cs, font) > maxWidth)
                {
                    lines.Add(cur.ToString().TrimEnd());
                    cur.Length = 0;
                }
                cur.Append(cs);
            }
        }
        if (cur.Length > 0) lines.Add(cur.ToString().TrimEnd());
        return lines;
    }

    private static List<string> Tokenize(string text)
    {
        List<string> tokens = new List<string>();
        int i = 0;
        while (i < text.Length)
        {
            char ch = text[i];
            if (ch == '\r') { i++; continue; }
            if (ch == '\n') { tokens.Add("\n"); i++; continue; }
            if (ch == ' ' || ch == '\u3000') { tokens.Add(" "); i++; continue; }
            if (IsWordChar(ch))
            {
                int start = i;
                while (i < text.Length && IsWordChar(text[i])) i++;
                tokens.Add(text.Substring(start, i - start));
                continue;
            }
            tokens.Add(ch.ToString());
            i++;
        }
        return tokens;
    }

    private static bool IsWordChar(char ch)
    {
        if ((ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z')) return true;
        return ch == '.' || ch == '-' || ch == '~' || ch == '_' || ch == '/' || ch == ':' || ch == '+' || ch == '%';
    }

    private static string Ellipsize(Graphics g, string text, Font font, int maxWidth)
    {
        const string ell = "…";
        if (MeasureWidth(g, text + ell, font) <= maxWidth) return text + ell;
        for (int len = text.Length - 1; len >= 0; len--)
        {
            string s = text.Substring(0, len).TrimEnd() + ell;
            if (MeasureWidth(g, s, font) <= maxWidth) return s;
        }
        return ell;
    }

    public sealed class PlanTileItems
    {
        private readonly PlanTileList _owner;
        private readonly List<string> _items = new List<string>();
        internal PlanTileItems(PlanTileList owner) { _owner = owner; }
        public int Count { get { return _items.Count; } }
        public string this[int index]
        {
            get { return _items[index]; }
            set { _items[index] = value ?? ""; _owner.Invalidate(); }
        }
        public void Add(string value) { _items.Add(value ?? ""); _owner.Invalidate(); }
        public void AddRange(IEnumerable<string> values)
        {
            if (values == null) return;
            foreach (string s in values) _items.Add(s ?? "");
            _owner.Invalidate();
        }
        public void Clear() { _items.Clear(); _owner.NotifyItemsCleared(); }
        public void RemoveAt(int index) { _items.RemoveAt(index); _owner.NotifyItemRemoved(index); }
    }
}
