// Sill's own look for pop-ups: a rounded frosted card, pill buttons and pill text boxes, in place of the plain Windows ones.
// Radii are concentric: the card's corner (28) is the button's (16) plus the gap between them (12).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

// a button with a rounded highlight; a BackColor that differs from its surroundings shows as a pill
class SoftButton : Button
{
    protected bool Over, Down;
    public bool Main;   // the accent-filled choice on a card

    protected override void OnMouseEnter(EventArgs e) { Over = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { Over = false; Down = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { Down = true; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { Down = false; base.OnMouseUp(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Card card = FindForm() as Card;
        Color around = Parent == null ? Theme.Back : Parent.BackColor;
        if (card != null) card.PaintBack(g, this);
        else if (!Glass.Paint(g, this)) g.Clear(around.A == 0 ? Theme.Back : around);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill = Color.Empty;
        if (Main) fill = Over ? ControlPaint.Light(Theme.Accent, 0.3f) : Theme.Accent;
        else if (Enabled && (Over || Down)) fill = Down ? Theme.Soft : Theme.Glow;
        else if (BackColor.A == 255 && BackColor != around) fill = BackColor;
        if (!fill.IsEmpty)
            using (GraphicsPath pill = Theme.Shape(r, Math.Min(r.Height, Ui.S(32))))
            using (Brush paint = new SolidBrush(fill)) g.FillPath(paint, pill);

        if (Focused && ShowFocusCues) Browser.Frame(g, Main ? Theme.Ink : Theme.Accent, r, Math.Min(r.Height, Ui.S(32)));

        Color ink = !Enabled ? Theme.Muted : Main ? (Theme.Accent.GetBrightness() > 0.65f ? Color.Black : Color.White) : ForeColor;
        bool middle = TextAlign == ContentAlignment.MiddleCenter;
        int left = Ui.S(8);
        if (Image != null)
        {
            int x = Text == "" ? (Width - Image.Width) / 2 : left;
            g.DrawImage(Image, x, (Height - Image.Height) / 2, Image.Width, Image.Height);
            left = x + Image.Width + Ui.S(8);
        }
        TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
            (middle ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
        Rectangle words = middle ? r : new Rectangle(left, 0, Math.Max(1, Width - left - Ui.S(4)), Height);
        TextRenderer.DrawText(g, Text, Font, words, ink, flags);
    }
}

class Card : Form
{
    public static int Edge { get { return Ui.S(56); } }   // corner diameter
    Bitmap back;
    readonly Rim rim;

    [DllImport("dwmapi.dll")]
    static extern int DwmFlush();

    public Card(int width, int height)
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Back;
        ForeColor = Theme.Ink;
        KeyPreview = true;
        DoubleBuffered = true;
        Size = new Size(width, height);
        rim = new Rim(this);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        rim.Fit(Edge, back, Theme.Back, Theme.Line);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        using (GraphicsPath round = Theme.Shape(new Rectangle(0, 0, Width, Height), Edge)) Region = new Region(round);
        Frost();
    }

    // one blurred still of whatever is behind the card, so it reads as glass
    void Frost()
    {
        if (Browser.On("opaque")) return;
        try
        {
            DwmFlush();   // let a menu or card that has just closed leave the screen
            using (Bitmap seen = new Bitmap(Width, Height))
            {
                using (Graphics g = Graphics.FromImage(seen)) g.CopyFromScreen(Location, Point.Empty, seen.Size);
                using (Bitmap tiny = Browser.Shrunk(seen, Math.Max(8, Width / 24), Math.Max(8, Height / 24)))
                    back = Browser.Shrunk(tiny, Width, Height);
                using (Graphics g = Graphics.FromImage(back))
                using (Brush wash = new SolidBrush(Color.FromArgb(175, Theme.Back))) g.FillRectangle(wash, 0, 0, Width, Height);
            }
        }
        catch (Exception) { }   // a plain card
    }

    // the part of the card behind a control
    public void PaintBack(Graphics g, Control c)
    {
        if (back == null) { g.Clear(Theme.Back); return; }
        Point at = c == this ? Point.Empty : PointToClient(c.PointToScreen(Point.Empty));
        Glass.Copy(g, back, at, c.Size);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        PaintBack(e.Graphics, this);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath edge = Theme.Shape(new Rectangle(0, 0, Width - 1, Height - 1), Edge))
        using (Pen pen = new Pen(Theme.Line)) e.Graphics.DrawPath(pen, edge);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyCode != Keys.Escape) return;
        e.Handled = e.SuppressKeyPress = true;
        if (Modal) DialogResult = DialogResult.Cancel;
        else Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && back != null) { back.Dispose(); back = null; }
        base.Dispose(disposing);
    }

    // a label that lets the glass show through
    public Label Words(string text, Font font, Color ink, int x, int y, int w, int h)
    {
        Label l = new GlassLabel();
        l.BackColor = Color.Transparent;
        l.ForeColor = ink;
        l.Font = font;
        l.UseMnemonic = false;
        l.AutoEllipsis = true;
        l.Text = text;
        l.SetBounds(x, y, w, h);
        Controls.Add(l);
        return l;
    }

    public SoftButton Choice(string text, DialogResult result, bool main, int x, int y, int w)
    {
        SoftButton b = new SoftButton();
        b.Text = text;
        b.DialogResult = result;
        b.Main = main;
        b.BackColor = Theme.Lift;
        b.ForeColor = Theme.Ink;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.TextAlign = ContentAlignment.MiddleCenter;
        b.UseMnemonic = false;
        b.Cursor = Cursors.Hand;
        b.SetBounds(x, y, w, Ui.S(32));
        Controls.Add(b);
        return b;
    }
}

// A label on a card. The plain see-through Label draws its letters without smoothing, so this one
// paints the card behind itself and then the text, the way the buttons do.
class GlassLabel : Label
{
    public GlassLabel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        Card card = FindForm() as Card;
        if (card != null) card.PaintBack(e.Graphics, this);
        else e.Graphics.Clear(Theme.Back);
        TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
        if (AutoEllipsis) flags |= TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, flags);
    }
}

// A window cut to a rounded shape is cut on whole pixels, so its corners look stepped. This thin ring
// sits just behind such a window and finishes the edge softly. The window is then cut 2 px inside the
// ring, over identical pixels, so only the ring's smooth outer edge shows. Clicks pass through it.
class Rim : NativeWindow
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend { public byte Op, Flags, Alpha, Format; }

    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, IntPtr at, ref Size size, IntPtr from, ref Point start, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, int which);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    readonly Form over;

    public Rim(Form form)
    {
        over = form;
        form.LocationChanged += delegate { Place(); };
        form.Activated += delegate { Place(); };
        form.VisibleChanged += delegate { if (!over.Visible && Handle != IntPtr.Zero) ShowWindow(Handle, 0); };
        form.Disposed += delegate { if (Handle != IntPtr.Zero) DestroyHandle(); };
    }

    // cuts the window and draws its edge; call once the window is showing, and again when its size changes
    public void Fit(int edge, Image back, Color fill, Color line)
    {
        if (!over.Visible) return;
        Rectangle all = new Rectangle(Point.Empty, over.Size);
        bool drawn = false;
        try
        {
            if (Handle == IntPtr.Zero)
            {
                CreateParams p = new CreateParams();
                p.Style = unchecked((int)0x80000000);   // a popup with no frame
                p.ExStyle = 0x80000 | 0x20 | 0x80 | 0x08000000;   // layered, clicks pass through, not in Alt+Tab, never active
                p.Parent = GetWindow(over.Handle, 4);   // the same owner, so they stay together
                CreateHandle(p);
            }
            using (Bitmap art = Ring(all.Size, edge, back, fill, line)) drawn = Push(Handle, art);
            if (drawn) Place();
        }
        catch (Exception) { }   // the plain cut corners
        Cut(drawn ? Rectangle.Inflate(all, -2, -2) : all, drawn ? edge - 4 : edge);
    }

    void Cut(Rectangle shape, int edge)
    {
        Region stale = over.Region;
        using (GraphicsPath round = Theme.Shape(shape, edge)) over.Region = new Region(round);
        if (stale != null) stale.Dispose();
    }

    void Place()
    {
        if (Handle == IntPtr.Zero || !over.Visible) return;
        // just below its window: no resizing or activating, and the owner stays where it is
        SetWindowPos(Handle, over.Handle, over.Left, over.Top, 0, 0, 0x1 | 0x10 | 0x40 | 0x200);
    }

    public static Bitmap Ring(Size size, int edge, Image back, Color fill, Color line)
    {
        Bitmap art = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        Rectangle all = new Rectangle(Point.Empty, size);
        using (Graphics g = Graphics.FromImage(art))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (GraphicsPath shape = Theme.Shape(all, edge))
            using (Brush paint = back != null ? (Brush)new TextureBrush(back) : new SolidBrush(fill)) g.FillPath(paint, shape);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            using (GraphicsPath shape = Theme.Shape(new Rectangle(0, 0, size.Width - 1, size.Height - 1), edge))
            using (Pen pen = new Pen(line)) g.DrawPath(pen, shape);
            // only the ring is kept, so it can never hide what is in the window
            g.CompositingMode = CompositingMode.SourceCopy;
            using (GraphicsPath inner = Theme.Shape(Rectangle.Inflate(all, -4, -4), edge - 8))
            using (Brush clear = new SolidBrush(Color.Transparent)) g.FillPath(clear, inner);
        }
        return art;
    }

    // shows a picture with see-through pixels in a layered window
    public static bool Push(IntPtr window, Bitmap art)
    {
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), picture = art.GetHbitmap(Color.FromArgb(0));
        IntPtr was = SelectObject(memory, picture);
        try
        {
            Size size = art.Size;
            Point start = Point.Empty;
            Blend blend = new Blend();
            blend.Alpha = 255;
            blend.Format = 1;   // each pixel has its own see-through
            return UpdateLayeredWindow(window, screen, IntPtr.Zero, ref size, memory, ref start, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memory, was);
            DeleteObject(picture);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}

// a text box inside a pill, like the address bar
class PillBox : Panel
{
    public readonly TextBox Box = new TextBox();

    public PillBox(int width)
    {
        DoubleBuffered = true;
        Size = new Size(width, Ui.S(36));
        Box.BorderStyle = BorderStyle.None;
        Box.BackColor = Theme.Lift;
        Box.ForeColor = Theme.Ink;
        Box.SetBounds(Ui.S(16), (Height - Box.PreferredHeight) / 2, width - Ui.S(32), Box.PreferredHeight);
        Box.GotFocus += delegate { Invalidate(); };
        Box.LostFocus += delegate { Invalidate(); };
        Controls.Add(Box);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Card card = FindForm() as Card;
        if (card != null) card.PaintBack(g, this);
        else g.Clear(Theme.Back);
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        Browser.Round(g, Theme.Lift, r, Height);
        Browser.Frame(g, Box.Focused ? Theme.Accent : Theme.Line, r, Height);
    }
}

// a short message near the bottom of the window that never takes the keyboard
class NoteForm : Form
{
    readonly string words;
    readonly Timer life = new Timer();
    readonly Rim rim;

    public NoteForm(string text, Font font)
    {
        words = text;
        Font = font;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        int wide = Math.Min(Ui.S(560), TextRenderer.MeasureText(text, font).Width + Ui.S(32));
        Size = new Size(wide, Ui.S(36));
        life.Interval = 1800;
        life.Tick += delegate { Close(); };
        rim = new Rim(this);
    }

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

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        rim.Fit(Height, null, Theme.Lift, Theme.Line);
        life.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Lift);
        Browser.Frame(g, Theme.Line, new Rectangle(0, 0, Width - 2, Height - 2), Height - 2);
        TextRenderer.DrawText(g, words, Font, ClientRectangle, Theme.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) life.Dispose();
        base.Dispose(disposing);
    }
}

partial class Browser
{
    static readonly Font Heading = new Font("Segoe UI Semibold", 11f);
    NoteForm note;

    void Toast(string text)
    {
        if (note != null && !note.IsDisposed) note.Close();
        if (WindowState == FormWindowState.Minimized || !IsHandleCreated) return;
        NoteForm n = note = new NoteForm(text, Font);
        n.Location = PointToScreen(new Point(Ui.S(16), ClientSize.Height - n.Height - Ui.S(16)));
        n.FormClosed += delegate { n.Dispose(); };
        n.Show(this);
    }

    // over the middle of this window, or of the screen when the window is minimised
    void Centre(Form f)
    {
        Rectangle screen = Screen.FromControl(this).WorkingArea;
        Rectangle over = WindowState == FormWindowState.Minimized || !Visible ? screen : Bounds;
        f.Location = new Point(Math.Max(screen.Left, Math.Min(over.Left + (over.Width - f.Width) / 2, screen.Right - f.Width)),
            Math.Max(screen.Top, Math.Min(over.Top + (over.Height - f.Height) / 2, screen.Bottom - f.Height)));
    }

    // the window the question belongs on top of: Settings or a panel when one is open
    Form Asking() { return Form.ActiveForm ?? this; }

    // A message with an OK button, or a question with two answers. True for the first answer.
    bool Say(string title, string text, string yes, string no)
    {
        int wide = Ui.S(420), inside = wide - Ui.S(44);
        using (Font head = new Font("Segoe UI Semibold", 11f))
        {
            int tall = TextRenderer.MeasureText(text, Font, new Size(inside, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Ui.S(8);
            bool big = tall > Ui.S(300);
            if (big) tall = Ui.S(300);
            using (Card f = new Card(wide, Ui.S(50) + tall + Ui.S(12) + Ui.S(32) + Ui.S(12)))
            {
                f.Text = title;
                f.Font = Font;
                Centre(f);
                f.Words(title, head, Theme.Ink, Ui.S(20), Ui.S(18), inside, Ui.S(24));
                if (big)
                {
                    TextBox box = new TextBox();   // long text scrolls and can be copied
                    box.Multiline = box.ReadOnly = true;
                    box.ScrollBars = ScrollBars.Vertical;
                    box.BorderStyle = BorderStyle.None;
                    box.BackColor = Theme.Lift;
                    box.ForeColor = Theme.Ink;
                    box.Text = text;
                    box.TabStop = false;
                    box.SetBounds(Ui.S(22), Ui.S(50), inside, tall);
                    box.HandleCreated += delegate { SetWindowTheme(box.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); };
                    f.Controls.Add(box);
                }
                else f.Words(text, Font, Theme.Ink, Ui.S(22), Ui.S(50), inside, tall);
                int y = f.Height - Ui.S(44), w = Ui.S(100);
                // added first, so it has the focus and Enter gives the first answer, as before
                SoftButton first = f.Choice(yes, DialogResult.Yes, true, wide - Ui.S(12) - w, y, w);
                if (no != null) f.Choice(no, DialogResult.No, false, wide - Ui.S(20) - 2 * w, y, w);
                f.ActiveControl = first;
                return f.ShowDialog(Asking()) == DialogResult.Yes;
            }
        }
    }

    void Tell(string title, string text) { Say(title, text, "OK", null); }

    string Ask(string title)
    {
        int wide = Ui.S(340);
        using (Font head = new Font("Segoe UI Semibold", 11f))
        using (Card f = new Card(wide, Ui.S(140)))
        {
            f.Text = title;
            f.Font = Font;
            Centre(f);
            f.Words(title, head, Theme.Ink, Ui.S(20), Ui.S(16), wide - Ui.S(40), Ui.S(24));
            PillBox input = new PillBox(wide - Ui.S(24));
            input.Location = new Point(Ui.S(12), Ui.S(48));
            f.Controls.Add(input);
            f.AcceptButton = f.Choice("OK", DialogResult.OK, true, wide - Ui.S(112), Ui.S(96), Ui.S(100));
            f.Choice("Cancel", DialogResult.Cancel, false, wide - Ui.S(220), Ui.S(96), Ui.S(100));
            f.ActiveControl = input;
            return f.ShowDialog(Asking()) == DialogResult.OK ? input.Box.Text.Trim().Replace("|", "").Replace("\t", " ") : "";
        }
    }

    // ordinary windows (Settings, Peek, wallpapers): title bar in the theme's colour, no stock icon
    static void Dress(Form f)
    {
        f.BackColor = Theme.Back;
        f.ForeColor = Theme.Ink;
        f.ShowIcon = false;
        int dark = Theme.Dark ? 1 : 0;
        DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);
        Color bar = Theme.Back;
        int caption = bar.R | (bar.G << 8) | (bar.B << 16);
        DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
    }

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromDC(IntPtr dc);

    bool tipsDressed;

    // the small hover hints
    void DressTips()
    {
        if (tipsDressed) return;
        tipsDressed = true;
        tips.OwnerDraw = true;
        tips.Popup += delegate(object s, PopupEventArgs e)
        {
            Size words = TextRenderer.MeasureText(tips.GetToolTip(e.AssociatedControl), Font, Size.Empty, TextFormatFlags.NoPrefix);
            e.ToolTipSize = new Size(words.Width + Ui.S(16), words.Height + Ui.S(10));
        };
        tips.Draw += delegate(object s, DrawToolTipEventArgs e)
        {
            Graphics g = e.Graphics;
            IntPtr dc = g.GetHdc();
            IntPtr window = WindowFromDC(dc);
            g.ReleaseHdc(dc);
            int small = 3;
            if (window != IntPtr.Zero) DwmSetWindowAttribute(window, 33, ref small, 4);
            using (Brush fill = new SolidBrush(Theme.Lift)) g.FillRectangle(fill, e.Bounds);
            using (Pen edge = new Pen(Theme.Line)) g.DrawRectangle(edge, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(g, e.ToolTipText, Font, e.Bounds, Theme.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        };
    }
}

// a thin rounded progress bar
class Meter : Control
{
    int value;
    public int Value { get { return value; } set { if (value == this.value) return; this.value = Math.Max(0, Math.Min(100, value)); Invalidate(); } }

    public Meter()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Browser.Round(g, Theme.Lift, new Rectangle(0, 0, Width - 1, Height - 1), Height);
        if (value > 0) Browser.Round(g, Theme.Accent, new Rectangle(0, 0, Math.Max(Height, (Width - 1) * value / 100), Height - 1), Height);
    }
}
