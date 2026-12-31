// Address bar suggestions in Sill's own rounded list, in place of the plain Windows one.
// The addresses still come from address.AutoCompleteCustomSource (history, bookmarks, pages visited).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

// the list floats over the page and never takes the keyboard from the address bar
class Drop : Form
{
    public readonly List<string> Found = new List<string>();
    public int Picked = -1;
    int under = -1;
    readonly Rim rim;
    public event Action<string> Chosen;
    public static int Row { get { return Ui.S(32); } }
    public static int Pad { get { return Ui.S(6); } }

    public Drop()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        rim = new Rim(this);
    }

    // the smooth edge, once the list is showing
    public void Finish() { rim.Fit(Ui.S(44), null, Theme.Lift, Theme.Line); }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80;   // no activate, not in Alt+Tab
            return p;
        }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // a click does not move the focus here
        base.WndProc(ref m);
    }

    public void Place(Rectangle below)
    {
        int wide = Math.Max(below.Width, Ui.S(380));
        Rectangle screen = Screen.FromRectangle(below).WorkingArea;
        Bounds = new Rectangle(Math.Max(screen.Left, Math.Min(below.X, screen.Right - wide)), below.Bottom + Ui.S(4), wide, Found.Count * Row + 2 * Pad);
        Region stale = Region;
        // outer corner = the row's corner (16) plus the gap around it (6)
        using (GraphicsPath round = Theme.Shape(new Rectangle(0, 0, Width, Height), Ui.S(44))) Region = new Region(round);
        if (stale != null) stale.Dispose();
        Invalidate();
    }

    int At(int y) { int i = (y - Pad) / Row; return y < Pad || i >= Found.Count ? -1 : i; }
    protected override void OnMouseMove(MouseEventArgs e) { int i = At(e.Y); if (i != under) { under = i; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { under = -1; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        int i = At(e.Y);
        if (e.Button == MouseButtons.Left && i >= 0 && Chosen != null) Chosen(Found[i]);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Lift);
        for (int i = 0; i < Found.Count; i++)
        {
            Rectangle r = new Rectangle(Pad, Pad + i * Row, Width - 2 * Pad, Row);
            if (i == Picked || i == under) Browser.Round(g, Theme.Glow, r, Row);
            TextRenderer.DrawText(g, Found[i], Font, new Rectangle(r.X + Ui.S(12), r.Y, r.Width - Ui.S(24), r.Height), Theme.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        Browser.Frame(g, Theme.Line, new Rectangle(0, 0, Width - 2, Height - 2), Ui.S(44));
    }
}

partial class Browser
{
    Drop drop;

    // addresses that start with what was typed, with or without https:// and www.
    static List<string> Matches(System.Collections.IEnumerable all, string typed, int most)
    {
        List<string> found = new List<string>();
        if (typed.Trim() == "") return found;
        foreach (string url in all)
        {
            if (url == typed || found.Contains(url)) continue;
            int cut = url.IndexOf("://", StringComparison.Ordinal);
            string bare = cut < 0 ? url : url.Substring(cut + 3);
            if (url.StartsWith(typed, StringComparison.OrdinalIgnoreCase) || bare.StartsWith(typed, StringComparison.OrdinalIgnoreCase) ||
                (bare.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && bare.Substring(4).StartsWith(typed, StringComparison.OrdinalIgnoreCase)))
                found.Add(url);
            if (found.Count == most) break;
        }
        return found;
    }

    void WireSuggestions()
    {
        address.TextChanged += delegate { if (address.Focused && address.Modified) Suggest(); };
        address.LostFocus += delegate { Unsuggest(); };
        address.PreviewKeyDown += delegate(object s, PreviewKeyDownEventArgs e)
        {
            if (drop != null && e.KeyCode == Keys.Escape) e.IsInputKey = true;
        };
        address.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (drop == null) return;
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                int n = drop.Found.Count, at = drop.Picked + (e.KeyCode == Keys.Down ? 1 : -1);
                drop.Picked = at < -1 ? n - 1 : at >= n ? -1 : at;
                drop.Invalidate();
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape) { Unsuggest(); e.Handled = e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter)
            {
                if (drop.Picked >= 0) address.Text = drop.Found[drop.Picked];
                Unsuggest();   // the address bar's own Enter then goes there
            }
        };
        LocationChanged += delegate { Unsuggest(); };
        Resize += delegate { Unsuggest(); };
        Deactivate += delegate { Unsuggest(); };
    }

    void Suggest()
    {
        List<string> found = Matches(address.AutoCompleteCustomSource, address.Text, 7);
        if (found.Count == 0) { Unsuggest(); return; }
        bool show = drop == null;
        if (show)
        {
            drop = new Drop();
            drop.Font = address.Font;
            drop.Chosen += delegate(string url)
            {
                Unsuggest();
                if (!Ready()) return;
                current.View.CoreWebView2.Navigate(ToUrl(url));
                current.View.Focus();
            };
        }
        drop.Found.Clear();
        drop.Found.AddRange(found);
        drop.Picked = -1;
        drop.Place(box.RectangleToScreen(box.ClientRectangle));
        if (show) drop.Show(this);
        drop.Finish();
    }

    void Unsuggest()
    {
        if (drop == null) return;
        Drop d = drop;
        drop = null;
        d.Close();
        d.Dispose();
    }
}
