using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// Draw at the screen's real resolution (no stretching), and scale the layout to match.
static class Ui
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    public static readonly float K;
    static Ui()
    {
        SetProcessDPIAware();
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) K = g.DpiX / 96f;
    }
    public static int S(int v) { return (int)Math.Round(v * K); }
}

static class Theme
{
    public static bool Dark = true, Black, HideClose;
    public static Color Accent = Color.SeaGreen;
    public static Color Tint = Color.Empty;   // set for the coloured dark themes
    static Color Raise(int by) { return Color.FromArgb(Math.Min(255, Tint.R + by), Math.Min(255, Tint.G + by), Math.Min(255, Tint.B + by)); }
    public static Color Back { get { return Black ? Color.Black : Mix(!Tint.IsEmpty ? Tint : Dark ? Color.FromArgb(22, 22, 24) : Color.FromArgb(243, 243, 245), 0.03); } }
    static Color Mix(Color c, double k)
    {
        return Color.FromArgb((int)(c.R + (Accent.R - c.R) * k), (int)(c.G + (Accent.G - c.G) * k), (int)(c.B + (Accent.B - c.B) * k));
    }
    public static Color Lift { get { return !Tint.IsEmpty ? Raise(18) : Black ? Color.FromArgb(24, 24, 24) : Dark ? Color.FromArgb(40, 40, 44) : Color.White; } }
    public static Color Ink { get { return Dark ? Color.FromArgb(228, 228, 231) : Color.FromArgb(32, 32, 36); } }
    public static Color Soft { get { return !Tint.IsEmpty ? Raise(9) : Black ? Color.FromArgb(14, 14, 14) : Dark ? Color.FromArgb(32, 32, 35) : Color.FromArgb(233, 233, 236); } }
    // muted secondary text, hairline borders, and an accent-tinted surface for hover and selection
    public static Color Muted { get { return Dark ? Color.FromArgb(148, 150, 158) : Color.FromArgb(112, 114, 124); } }
    public static Color Line { get { return !Tint.IsEmpty ? Raise(32) : Black ? Color.FromArgb(34, 34, 34) : Dark ? Color.FromArgb(54, 54, 60) : Color.FromArgb(222, 223, 229); } }
    public static Color Glow { get { return Mix(Back, 0.16); } }

    // one rounded-rectangle path, shared by rows, buttons, menus and the address bar
    public static GraphicsPath Shape(Rectangle r, int d)
    {
        d = Math.Max(2, Math.Min(d, Math.Min(r.Width, r.Height)));
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

class TabRow : Control
{
    public Image Icon;
    public bool Active, Pinned, Playing, Tile, Rail;
    public string Mem = "";
    static readonly Font Small = new Font("Segoe UI", 7.5f);
    public event EventHandler Shut, Options, DragMove, DragEnd;
    Point grab;
    public Point Grab { get { return grab; } }
    bool pressed, dragged;
    bool hover, nearClose;

    public TabRow()
    {
        DoubleBuffered = true;
        Size = new Size(Ui.S(220), Ui.S(38));
        Margin = new Padding(0, 2, 0, 2);
        Text = "New tab";
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; nearClose = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        pressed = e.Button == MouseButtons.Left;
        dragged = false;
        grab = e.Location;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (pressed && (dragged || Math.Abs(e.X - grab.X) + Math.Abs(e.Y - grab.Y) > Ui.S(8)))
        {
            dragged = true;
            DragMove(this, e);
            return;
        }
        bool close = !Tile && !Rail && !Theme.HideClose && e.X > Width - Ui.S(32);
        if (close != nearClose) { nearClose = close; Invalidate(); }
    }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        pressed = false;
        if (dragged) { dragged = false; DragEnd(this, e); return; }
        if (e.Button == MouseButtons.Middle || (!Tile && !Rail && !Theme.HideClose && e.Button == MouseButtons.Left && e.X > Width - Ui.S(30))) Shut(this, e);
        else if (e.Button == MouseButtons.Left) OnClick(e);
        else if (e.Button == MouseButtons.Right) Options(this, e);
    }
    protected override void OnMouseClick(MouseEventArgs e) { }
    protected override void OnClick(EventArgs e) { if (e is MouseEventArgs) base.OnClick(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (!Glass.Paint(g, this)) g.Clear(Theme.Back);
        if (Rail)
        {
            // icons-only mode: favicon with the memory figure under it
            if (Active || hover) Browser.Round(g, Active ? Glass.Tone(Theme.Lift, 42) : Glass.Tone(Theme.Glow, 24), new Rectangle(0, 0, Width - 1, Height - 1), Ui.S(14));
            int y = Mem == "" ? (Height - Ui.S(18)) / 2 : Ui.S(6);
            if (Icon != null) g.DrawImage(Icon, (Width - Ui.S(18)) / 2, y, Ui.S(18), Ui.S(18));
            else TextRenderer.DrawText(g, Text.Substring(0, Math.Min(1, Text.Length)).ToUpper(), Font, new Rectangle(0, y, Width, Ui.S(18)), Theme.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            if (Mem != "") TextRenderer.DrawText(g, Mem.Replace(" MB", "M").Replace(" GB", "G"), Small, new Rectangle(-Ui.S(4), y + Ui.S(20), Width + Ui.S(8), Ui.S(14)), Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            if (Active) using (Pen bar = new Pen(Theme.Accent, 2)) g.DrawLine(bar, Width / 2 - Ui.S(7), Height - Ui.S(3), Width / 2 + Ui.S(7), Height - Ui.S(3));
            return;
        }
        if (Tile)
        {
            Browser.Round(g, Active ? Glass.Tone(Theme.Lift, 42) : hover ? Glass.Tone(Theme.Glow, 24) : Glass.Tone(Color.FromArgb(120, Theme.Lift), 14), new Rectangle(0, 0, Width - 1, Height - 1), Ui.S(14));
            if (Icon != null) g.DrawImage(Icon, (Width - Ui.S(18)) / 2, (Height - Ui.S(18)) / 2, Ui.S(18), Ui.S(18));
            else TextRenderer.DrawText(g, Text.Substring(0, Math.Min(1, Text.Length)).ToUpper(), Font, ClientRectangle, Theme.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            if (Active) using (Pen ring = new Pen(Theme.Accent, 2)) g.DrawLine(ring, Width / 2 - Ui.S(8), Height - Ui.S(3), Width / 2 + Ui.S(8), Height - Ui.S(3));
            return;
        }
        if (Active || hover) Browser.Round(g, Active ? Glass.Tone(Theme.Lift, 42) : Glass.Tone(Theme.Glow, 24), new Rectangle(0, 0, Width - 1, Height - 1), Ui.S(14));
        if (Active) Browser.Round(g, Theme.Accent, new Rectangle(2, (Height - Ui.S(16)) / 2, Ui.S(3), Ui.S(16)), Ui.S(3));
        if (Icon != null) g.DrawImage(Icon, Ui.S(12), (Height - Ui.S(16)) / 2, Ui.S(16), Ui.S(16));
        else
        {
            Browser.Round(g, Theme.Dark ? Color.FromArgb(62, 62, 68) : Color.FromArgb(214, 214, 220), new Rectangle(Ui.S(11), (Height - Ui.S(18)) / 2, Ui.S(18), Ui.S(18)), Ui.S(10));
            TextRenderer.DrawText(g, Text.Substring(0, Math.Min(1, Text.Length)).ToUpper(), Font, new Rectangle(Ui.S(11), (Height - Ui.S(18)) / 2, Ui.S(19), Ui.S(18)), Theme.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
        bool cross = hover && !Theme.HideClose;
        int right = cross ? Ui.S(32) : Ui.S(8);
        if (Mem != "" && !cross)
        {
            right = Ui.S(58);
            TextRenderer.DrawText(g, Mem, Small, new Rectangle(Width - Ui.S(60), 0, Ui.S(54), Height), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }
        TextRenderer.DrawText(g, (Playing ? "\u266a " : "") + (Pinned ? "\u2022 " : "") + Text, Font, new Rectangle(Ui.S(34), 0, Math.Max(1, Width - Ui.S(34) - right), Height), Theme.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (cross)
        {
            if (nearClose) Browser.Round(g, Theme.Soft, new Rectangle(Width - Ui.S(31), (Height - Ui.S(22)) / 2, Ui.S(22), Ui.S(22)), Ui.S(22));
            TextRenderer.DrawText(g, "\u2715", Font, new Rectangle(Width - Ui.S(31), 0, Ui.S(22), Height), Theme.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
    }
}

class GlyphButton : Control
{
    bool hover, down;

    public GlyphButton(string glyph)
    {
        DoubleBuffered = true;
        Text = glyph;
        Font = new Font("Segoe MDL2 Assets", 10);
        Size = new Size(Ui.S(30), Ui.S(30));
        Cursor = Cursors.Hand;
        TabStop = false;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (!Glass.Paint(g, this)) g.Clear(Theme.Back);
        if (hover || down) Browser.Round(g, down ? Glass.Tone(Theme.Lift, 42) : Glass.Tone(Theme.Glow, 24), new Rectangle(1, 1, Width - Ui.S(3), Height - Ui.S(3)), Ui.S(12));
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Theme.Ink : Theme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}

class SettingRow : Control
{
    public Func<string> Value;
    public Func<bool> State;
    bool hover;

    public SettingRow()
    {
        DoubleBuffered = true;
        Size = new Size(Ui.S(450), Ui.S(46));
        Margin = new Padding(0, 0, 0, Ui.S(6));
        Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Back);
        Browser.Round(g, hover ? Theme.Glow : Theme.Soft, new Rectangle(0, 0, Width - 1, Height - 1), Ui.S(14));
        TextRenderer.DrawText(g, Text, Font, new Rectangle(Ui.S(16), 0, Ui.S(260), Height), Theme.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (State != null)
        {
            bool on = State();
            int w = Ui.S(40), h = Ui.S(22), x = Width - Ui.S(16) - w, y = (Height - h) / 2;
            Color track = on ? Theme.Accent : Theme.Dark ? Color.FromArgb(74, 74, 82) : Color.FromArgb(198, 200, 208);
            Browser.Round(g, track, new Rectangle(x, y, w, h), h);
            using (Brush knob = new SolidBrush(Color.White)) g.FillEllipse(knob, on ? x + w - h + Ui.S(3) : x + Ui.S(3), y + Ui.S(3), h - Ui.S(6), h - Ui.S(6));
        }
        else if (Value != null)
            TextRenderer.DrawText(g, Value() + "   \u203a", Font, new Rectangle(Ui.S(264), 0, Width - Ui.S(280), Height), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

class MenuColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground { get { return Theme.Lift; } }
    public override Color ImageMarginGradientBegin { get { return Theme.Lift; } }
    public override Color ImageMarginGradientMiddle { get { return Theme.Lift; } }
    public override Color ImageMarginGradientEnd { get { return Theme.Lift; } }
    public override Color MenuItemSelected { get { return Theme.Glow; } }
    public override Color MenuItemBorder { get { return Theme.Accent; } }
    public override Color MenuBorder { get { return Theme.Line; } }
    public override Color SeparatorDark { get { return Theme.Line; } }
    public override Color CheckBackground { get { return Theme.Glow; } }
}

class MenuPaint : ToolStripProfessionalRenderer
{
    public MenuPaint() : base(new MenuColors()) { }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        using (Font glyph = new Font("Segoe MDL2 Assets", 9))
            TextRenderer.DrawText(e.Graphics, "\uE73E", glyph, e.ImageRectangle, Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Theme.Ink : Theme.Muted; base.OnRenderItemText(e); }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Theme.Ink; base.OnRenderArrow(e); }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) { base.OnRenderMenuItemBackground(e); return; }
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = Theme.Shape(new Rectangle(Ui.S(3), 1, e.Item.Width - Ui.S(7), e.Item.Height - 2), Ui.S(10)))
        using (Brush b = new SolidBrush(Theme.Glow))
            g.FillPath(b, p);
    }
}

class Tab
{
    public WebView2 View;
    public TabRow Row;
    public string Url;
    public string Page;   // the Sill page showing now, if any
    public string Own;    // the Sill page this tab was opened for
    public string ExtDetail;
    public double Scroll;
    public bool Loading, Started;
    public DateTime Left = DateTime.Now, Crashed;
    public string Space, Folder = "";
}


class Download
{
    public string Name, Url, Path, State;
    public long Received, Total;
}
