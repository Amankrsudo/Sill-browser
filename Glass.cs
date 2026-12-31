using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// One blurred, tinted picture the size of the window; each control paints the piece behind itself
static class Glass
{
    public static Form Window;
    public static Bitmap Picture;   // null means the normal theme

    // on glass a highlight is a faint wash of the text colour
    public static Color Tone(Color solid, int alpha) { return Picture == null ? solid : Color.FromArgb(alpha, Theme.Ink); }

    // The piece of a picture that lies behind a control, copied pixel for pixel. .NET 10 otherwise samples
    // half a pixel off, which left a pale line along the top and left of everything drawn on glass.
    public static void Copy(Graphics g, Image picture, Point at, Size size)
    {
        GraphicsState before = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(picture, new Rectangle(Point.Empty, size), new Rectangle(at, size), GraphicsUnit.Pixel);
        g.Restore(before);
    }

    // The wallpaper's most noticeable colour, so the glass takes after it even when most of the picture is
    // dark. Empty when the picture is as good as grey.
    public static Color MainColour(Bitmap picture)
    {
        double[] weight = new double[12], red = new double[12], green = new double[12], blue = new double[12];
        int seen = 0;
        for (int y = 0; y < picture.Height; y += 4)
            for (int x = 0; x < picture.Width; x += 4)
            {
                Color c = picture.GetPixel(x, y);
                seen++;
                int high = Math.Max(c.R, Math.Max(c.G, c.B)), low = Math.Min(c.R, Math.Min(c.G, c.B));
                if (high < 40 || high - low < high / 4) continue;   // near black, white or grey
                double strength = (high - low) / (double)high, w = strength * strength * high / 255;
                int hue = (int)(c.GetHue() / 30) % 12;
                weight[hue] += w;
                red[hue] += c.R * w;
                green[hue] += c.G * w;
                blue[hue] += c.B * w;
            }
        int best = 0;
        for (int i = 1; i < 12; i++) if (weight[i] > weight[best]) best = i;
        if (weight[best] <= seen * 0.004) return Color.Empty;
        double r = red[best] / weight[best], g = green[best] / weight[best], b = blue[best] / weight[best];
        double full = 255 / Math.Max(1, Math.Max(r, Math.Max(g, b)));
        return Color.FromArgb((int)(r * full), (int)(g * full), (int)(b * full));
    }

    // The theme colour pushed towards a hue without making it lighter or darker, so text stays readable.
    public static Color Coloured(Color theme, Color hue)
    {
        if (hue.IsEmpty) return theme;
        double light = 0.299 * hue.R + 0.587 * hue.G + 0.114 * hue.B;
        return Color.FromArgb(Within(theme.R + (hue.R - light) * 0.7), Within(theme.G + (hue.G - light) * 0.7), Within(theme.B + (hue.B - light) * 0.7));
    }

    static int Within(double v) { return (int)Math.Max(0, Math.Min(255, v)); }

    public static bool Paint(Graphics g, Control c)
    {
        if (Picture == null || Window == null || !c.IsHandleCreated || c.FindForm() != Window) return false;
        Point at = Window.PointToClient(c.PointToScreen(Point.Empty));
        Copy(g, Picture, at, c.Size);
        return true;
    }
}

// on glass this is drawn like the home page search bar: a see-through pill, with a soft dark glow on bright wallpapers
class PillButton : SoftButton
{

    public static PillButton Like(Button from)
    {
        PillButton b = new PillButton();
        b.Text = from.Text;
        b.Size = from.Size;
        b.Margin = from.Margin;
        b.FlatStyle = from.FlatStyle;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = from.FlatAppearance.MouseOverBackColor;
        b.FlatAppearance.MouseDownBackColor = from.FlatAppearance.MouseDownBackColor;
        b.TextAlign = from.TextAlign;
        b.Font = from.Font;
        b.UseMnemonic = false;
        b.TabStop = false;
        b.Cursor = from.Cursor;
        from.Dispose();
        return b;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        if (!Glass.Paint(g, this)) { base.OnPaint(e); return; }
        Point middle = Glass.Window.PointToClient(PointToScreen(new Point(Width / 2, Height / 2)));
        bool bright = Glass.Picture.GetPixel(Math.Max(0, Math.Min(Glass.Picture.Width - 1, middle.X)),
            Math.Max(0, Math.Min(Glass.Picture.Height - 1, middle.Y))).GetBrightness() > 0.45f;
        Rectangle pill = new Rectangle(3, 2, Width - 7, Height - 5);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (bright)
            for (int i = 2; i >= 1; i--)
            {
                Rectangle glow = Rectangle.Inflate(pill, i, i);
                using (GraphicsPath path = Theme.Shape(glow, glow.Height))
                using (Pen pen = new Pen(Color.FromArgb(i == 2 ? 22 : 40, Color.Black), 1.6f)) g.DrawPath(pen, path);
            }
        using (GraphicsPath path = Theme.Shape(pill, pill.Height))
        using (Brush fill = new SolidBrush(Color.FromArgb(bright ? (Over ? 190 : 150) : (Over ? 56 : 30), Color.White)))
        using (Pen edge = new Pen(Color.FromArgb(bright ? 40 : 60, bright ? Color.Black : Color.White)))
        {
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }
        TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            (TextAlign == ContentAlignment.MiddleCenter ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
        Rectangle words = TextAlign == ContentAlignment.MiddleCenter ? pill : new Rectangle(pill.X + Ui.S(12), pill.Y, pill.Width - Ui.S(14), pill.Height);
        TextRenderer.DrawText(g, Text, Font, words, bright ? Color.FromArgb(22, 22, 26) : Color.White, flags);
    }
}

partial class Browser
{
    Timer glassTimer;
    Bitmap glassSource, glassCanvas;
    string glassKey = "";
    Color glassTint;
    int glassWait;
    bool glassBusy;

    void StartGlass()
    {
        if (glassTimer != null) { glassKey = ""; return; }
        Glass.Window = this;
        HookGlass();
        list.Scroll += delegate { list.Invalidate(true); };
        list.MouseWheel += delegate { list.Invalidate(true); };
        glassTimer = new Timer();
        glassTimer.Interval = 150;
        glassTimer.Tick += delegate { HookGlass(); GlassTick(); };
        glassTimer.Start();
        FormClosed += delegate { glassTimer.Dispose(); };
    }

    readonly List<Control> glassed = new List<Control>();

    void HookGlass()
    {
        Control[] surfaces = new Control[] { this, side, strip, list, nav, box, extBar, tools, marksBar, gap };
        foreach (Control surface in surfaces)
        {
            if (surface == null || glassed.Contains(surface)) continue;
            glassed.Add(surface);
            Control c = surface;
            c.Paint += delegate(object s, PaintEventArgs e)
            {
                if (!Glass.Paint(e.Graphics, c)) return;
                if (c == box)   // the address pill goes back on top
                {
                    Round(e.Graphics, Theme.Lift, new Rectangle(0, Ui.S(3), box.Width - 1, Ui.S(34)), Ui.S(34));
                    Frame(e.Graphics, address.Focused ? Theme.Accent : Theme.Line, new Rectangle(0, Ui.S(3), box.Width - 2, Ui.S(33)), Ui.S(33));
                }
            };
        }
    }

    async void GlassTick()
    {
        if (frontBusy) return;   // the page is being photographed without its background
        bool home = Get("wepaper") != "" && Get("weglass") != "off" && !On("opaque") && current != null && current.Page == null && Has(current) &&
            current.View.CoreWebView2.DocumentTitle == "New tab";
        glassTimer.Interval = home ? 150 : 500;   // nothing to follow away from the home page
        if (!home) { SetGlass(null); return; }
        if (WindowState == FormWindowState.Minimized || ClientSize.Width < 1 || ClientSize.Height < 1) return;

        string wanted = Get("wepaper") + "|" + Get("wallfit") + "|" + Theme.Back.ToArgb();
        // the last still is kept on disk, so it shows at once next time
        string kept = Path.Combine(Dir, "wall", "glass.png");
        if (glassKey != wanted && File.Exists(Get("wepaper")) && Get("glassof") == wanted && File.Exists(kept))
            try
            {
                using (Image old = Image.FromFile(kept))
                {
                    if (glassSource != null) glassSource.Dispose();
                    glassSource = new Bitmap(old);
                }
                glassKey = wanted;
                if (glassCanvas != null) { Glass.Picture = null; glassCanvas.Dispose(); glassCanvas = null; }
            }
            catch (Exception) { }
        // once a live scene has drawn, use what is really on screen so the glass lines up with it
        if (glassKey == wanted + "|live") wanted = glassKey;
        else if (liveWindow != IntPtr.Zero && liveParked == DateTime.MinValue && Form.ActiveForm == this && (DateTime.Now - liveShown).TotalSeconds > 2.5)
            try
            {
                using (Bitmap seen = new Bitmap(stage.Width, stage.Height))
                {
                    using (Graphics g = Graphics.FromImage(seen)) g.CopyFromScreen(stage.PointToScreen(Point.Empty), Point.Empty, seen.Size);
                    using (Bitmap tiny = Shrunk(seen, 48, Math.Max(1, 48 * seen.Height / seen.Width)))
                    {
                        if (glassSource != null) glassSource.Dispose();
                        glassSource = Shrunk(tiny, 384, Math.Max(1, 384 * seen.Height / seen.Width));
                    }
                }
                wanted += "|live";
                glassKey = wanted;
                if (glassCanvas != null) { Glass.Picture = null; glassCanvas.Dispose(); glassCanvas = null; }
            }
            catch (Exception) { }
        // the wallpaper's own picture gives its colours at once, with nothing to photograph
        if (glassKey != wanted)
        {
            string chosen = Get("wepaper");
            Paper paper = Directory.Exists(chosen) ? ReadPaper(chosen) : null;
            if (paper != null && paper.Preview != "")
                try
                {
                    using (Image full = Image.FromFile(Path.Combine(chosen, paper.Preview)))
                    using (Bitmap tiny = Shrunk(full, 48, Math.Max(1, 48 * full.Height / full.Width)))
                    {
                        if (glassSource != null) glassSource.Dispose();
                        glassSource = Shrunk(tiny, 384, Math.Max(1, 384 * full.Height / full.Width));
                    }
                    glassKey = wanted;
                    if (glassCanvas != null) { Glass.Picture = null; glassCanvas.Dispose(); glassCanvas = null; }
                }
                catch (Exception) { }
        }
        if (glassKey != wanted)
        {
            // give the wallpaper a moment to draw, then take one still of it
            if (glassBusy || !current.View.Visible || ++glassWait < 5) { if (glassKey.Split('|')[0] != Get("wepaper")) SetGlass(null); return; }
            glassBusy = true;
            try
            {
                using (MemoryStream shot = new MemoryStream())
                {
                    await current.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, shot);
                    shot.Position = 0;
                    using (Image full = Image.FromStream(shot))
                    using (Bitmap tiny = Shrunk(full, 48, Math.Max(1, 48 * full.Height / full.Width)))
                    {
                        if (glassSource != null) glassSource.Dispose();
                        glassSource = Shrunk(tiny, 384, Math.Max(1, 384 * full.Height / full.Width));
                    }
                }
                glassKey = wanted;
                glassWait = 0;
                Directory.CreateDirectory(Path.Combine(Dir, "wall"));
                glassSource.Save(kept, ImageFormat.Png);
                cfg["glassof"] = wanted;
                WriteCfg();
                if (glassCanvas != null) { Glass.Picture = null; glassCanvas.Dispose(); glassCanvas = null; }
            }
            catch (Exception) { glassWait = 0; }
            finally { glassBusy = false; }
            return;
        }

        if (glassCanvas == null || glassCanvas.Size != ClientSize || glassTint != Theme.Back) BuildGlass();
        SetGlass(glassCanvas);
    }

    public static Bitmap Shrunk(Image from, int width, int height)
    {
        Bitmap to = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(to))
        using (ImageAttributes edges = new ImageAttributes())
        {
            edges.SetWrapMode(WrapMode.TileFlipXY);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(from, new Rectangle(0, 0, width, height), 0, 0, from.Width, from.Height, GraphicsUnit.Pixel, edges);
        }
        return to;
    }

    // lined up with the web area, mirrored outwards behind the sidebar and toolbar
    void BuildGlass()
    {
        Glass.Picture = null;
        if (glassCanvas != null) glassCanvas.Dispose();
        glassCanvas = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
        glassTint = Theme.Back;
        Point at = PointToClient(stage.PointToScreen(Point.Empty));
        using (Graphics g = Graphics.FromImage(glassCanvas))
        using (TextureBrush brush = new TextureBrush(glassSource, WrapMode.TileFlipXY))
        using (SolidBrush tint = new SolidBrush(Color.FromArgb(115, Glass.Coloured(Theme.Back, Glass.MainColour(glassSource)))))
        {
            brush.TranslateTransform(at.X, at.Y);
            brush.ScaleTransform((float)Math.Max(1, stage.Width) / glassSource.Width, (float)Math.Max(1, stage.Height) / glassSource.Height);
            g.FillRectangle(brush, 0, 0, glassCanvas.Width, glassCanvas.Height);
            g.FillRectangle(tint, 0, 0, glassCanvas.Width, glassCanvas.Height);
        }
    }

    static void SeeThrough(Button b)
    {
        b.BackColor = Color.Transparent;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(24, Theme.Ink);
        b.FlatAppearance.MouseDownBackColor = Color.FromArgb(42, Theme.Ink);
    }

    void SetGlass(Bitmap picture)
    {
        foreach (Control c in list.Controls)
        {
            Button b = c as Button;
            if (b == null) continue;
            if (picture != null) { if (b.BackColor != Color.Transparent) SeeThrough(b); }
            else if (b.BackColor == Color.Transparent) { b.BackColor = Theme.Back; b.FlatAppearance.MouseOverBackColor = Theme.Glow; b.FlatAppearance.MouseDownBackColor = Theme.Lift; }
        }
        // buttons that are rebuilt now and then are made see-through here
        Color back = picture == null ? Theme.Back : Color.Transparent;
        // total and spaces normally take their colour from the sidebar
        Color own = picture == null ? Color.Empty : Color.Transparent;
        List<Control> plain = new List<Control>();
        total.BackColor = own;
        spaces.BackColor = own;
        foreach (Control c in extBar.Controls) if (c is Button) plain.Add(c);
        foreach (Control c in plain) if (c.BackColor != back) c.BackColor = back;
        if (Glass.Picture == picture) return;
        Glass.Picture = picture;
        RoundStage();
        Invalidate(true);
    }
}
