// The folder chooser Windows uses today (instead of the old tree box), and Sill's own colour card.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Folders
{
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    class OpenDialog { }

    // the methods have to stay in this order; only a few are used
    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder();
        void SetFolder(IShellItem folder);
        void GetFolder(); void GetCurrentSelection(); void SetFileName(); void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel(); void SetFileNameLabel();
        void GetResult(out IShellItem item);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(); void GetParent();
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid type, out IShellItem item);

    // the folder picked, or null when cancelled
    public static string Pick(IWin32Window owner, string start, string title)
    {
        try
        {
            IFileDialog d = (IFileDialog)new OpenDialog();
            try
            {
                uint options;
                d.GetOptions(out options);
                d.SetOptions(options | 0x20 | 0x40);   // folders, real ones only
                if (title != null) d.SetTitle(title);
                IShellItem at;
                Guid type = typeof(IShellItem).GUID;
                if (!string.IsNullOrEmpty(start) && SHCreateItemFromParsingName(start, IntPtr.Zero, ref type, out at) == 0) d.SetFolder(at);
                if (d.Show(owner == null ? IntPtr.Zero : owner.Handle) != 0) return null;
                IShellItem chosen;
                d.GetResult(out chosen);
                string path;
                chosen.GetDisplayName(0x80058000, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(d); }
        }
        catch (Exception)
        {
            using (FolderBrowserDialog old = new FolderBrowserDialog())
            {
                old.SelectedPath = start ?? "";
                if (title != null) old.Description = title;
                return old.ShowDialog(owner) == DialogResult.OK ? old.SelectedPath : null;
            }
        }
    }
}

class Surface : Panel
{
    public Surface() { DoubleBuffered = true; }
}

partial class Browser
{
    static Color FromHsv(double hue, double sat, double val)
    {
        double h = (hue % 360) / 60, c = val * sat, x = c * (1 - Math.Abs(h % 2 - 1)), m = val - c, r = 0, g = 0, b = 0;
        if (h < 1) { r = c; g = x; }
        else if (h < 2) { r = x; g = c; }
        else if (h < 3) { g = c; b = x; }
        else if (h < 4) { g = x; b = c; }
        else if (h < 5) { r = x; b = c; }
        else { r = c; b = x; }
        return Color.FromArgb((int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
    }

    static string HexText(Color c) { return "#" + (c.ToArgb() & 0xffffff).ToString("x6"); }

    // "#1a2b3c" or "1a2b3c"
    static bool ReadHex(string text, out Color colour)
    {
        colour = Color.Empty;
        string t = text.Trim().TrimStart('#');
        int value;
        if (t.Length != 6 || !int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out value)) return false;
        colour = Color.FromArgb(255, Color.FromArgb(value));
        return true;
    }

    // a rounded strip or square that can be dragged across
    Panel Slide(Card card, Rectangle where, int corner, Action<Graphics, Rectangle> fill, Func<PointF> mark, Action<float, float> moved)
    {
        Panel p = new Surface();
        p.Bounds = where;
        p.Cursor = Cursors.Cross;
        p.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            card.PaintBack(g, p);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
            using (GraphicsPath shape = Theme.Shape(r, corner))
            {
                g.SetClip(shape);
                fill(g, r);
                g.ResetClip();
            }
            Frame(g, Theme.Line, r, corner);
            PointF at = mark();
            float x = Math.Max(Ui.S(8), Math.Min(p.Width - Ui.S(8), at.X * p.Width)), y = Math.Max(Ui.S(8), Math.Min(p.Height - Ui.S(8), at.Y * p.Height));
            using (Pen dark = new Pen(Color.FromArgb(110, 0, 0, 0), 3f)) g.DrawEllipse(dark, x - Ui.S(7), y - Ui.S(7), Ui.S(14), Ui.S(14));
            using (Pen light = new Pen(Color.White, 2f)) g.DrawEllipse(light, x - Ui.S(7), y - Ui.S(7), Ui.S(14), Ui.S(14));
        };
        MouseEventHandler drag = delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            moved(Math.Max(0f, Math.Min(1f, e.X / (float)p.Width)), Math.Max(0f, Math.Min(1f, e.Y / (float)p.Height)));
        };
        p.MouseDown += drag;
        p.MouseMove += drag;
        card.Controls.Add(p);
        return p;
    }

    // false when cancelled
    bool PickColour(ref Color colour)
    {
        int wide = Ui.S(300);
        float hue = colour.GetHue();
        int most = Math.Max(colour.R, Math.Max(colour.G, colour.B)), least = Math.Min(colour.R, Math.Min(colour.G, colour.B));
        float sat = most == 0 ? 0 : (most - least) / (float)most, val = most / 255f;
        using (Font head = new Font("Segoe UI Semibold", 11f))
        using (Card f = new Card(wide, Ui.S(332)))
        {
            f.Text = "Colour";
            f.Font = Font;
            Centre(f);
            f.Words("Colour", head, Theme.Ink, Ui.S(20), Ui.S(16), wide - Ui.S(40), Ui.S(24));
            PillBox hex = new PillBox(wide - Ui.S(24) - Ui.S(44));
            hex.Location = new Point(Ui.S(56), Ui.S(240));
            Panel square = null, bar = null, dot = null;
            bool typing = false;
            Action show = delegate
            {
                square.Invalidate();
                bar.Invalidate();
                dot.Invalidate();
                if (!typing) hex.Box.Text = HexText(FromHsv(hue, sat, val));
            };
            square = Slide(f, new Rectangle(Ui.S(12), Ui.S(48), wide - Ui.S(24), Ui.S(150)), Ui.S(32), delegate(Graphics g, Rectangle r)
            {
                using (LinearGradientBrush across = new LinearGradientBrush(new Rectangle(-1, 0, r.Width + 3, r.Height + 1), Color.White, FromHsv(hue, 1, 1), 0f))
                    g.FillRectangle(across, r);
                using (LinearGradientBrush down = new LinearGradientBrush(new Rectangle(0, -1, r.Width + 1, r.Height + 3), Color.FromArgb(0, 0, 0, 0), Color.Black, 90f))
                    g.FillRectangle(down, r);
            }, delegate { return new PointF(sat, 1 - val); }, delegate(float x, float y) { sat = x; val = 1 - y; show(); });
            bar = Slide(f, new Rectangle(Ui.S(12), Ui.S(206), wide - Ui.S(24), Ui.S(24)), Ui.S(24), delegate(Graphics g, Rectangle r)
            {
                using (LinearGradientBrush rainbow = new LinearGradientBrush(new Rectangle(-1, 0, r.Width + 3, r.Height + 1), Color.Red, Color.Red, 0f))
                {
                    ColorBlend steps = new ColorBlend(7);
                    for (int i = 0; i < 7; i++) { steps.Colors[i] = FromHsv(i * 60, 1, 1); steps.Positions[i] = i / 6f; }
                    rainbow.InterpolationColors = steps;
                    g.FillRectangle(rainbow, r);
                }
            }, delegate { return new PointF(hue / 360f, 0.5f); }, delegate(float x, float y) { hue = Math.Min(359.9f, x * 360f); show(); });
            dot = new Surface();
            dot.Bounds = new Rectangle(Ui.S(12), Ui.S(240), Ui.S(36), Ui.S(36));
            dot.Paint += delegate(object s, PaintEventArgs e)
            {
                f.PaintBack(e.Graphics, dot);
                Round(e.Graphics, FromHsv(hue, sat, val), new Rectangle(0, 0, dot.Width - 1, dot.Height - 1), dot.Height);
                Frame(e.Graphics, Theme.Line, new Rectangle(0, 0, dot.Width - 1, dot.Height - 1), dot.Height);
            };
            f.Controls.Add(dot);
            f.Controls.Add(hex);
            hex.Box.TextChanged += delegate
            {
                Color typed;
                if (!hex.Box.Focused || !ReadHex(hex.Box.Text, out typed)) return;
                hue = typed.GetHue();
                int high = Math.Max(typed.R, Math.Max(typed.G, typed.B)), low = Math.Min(typed.R, Math.Min(typed.G, typed.B));
                sat = high == 0 ? 0 : (high - low) / (float)high;
                val = high / 255f;
                typing = true;
                show();
                typing = false;
            };
            hex.Box.Text = HexText(colour);
            f.AcceptButton = f.Choice("OK", DialogResult.OK, true, wide - Ui.S(112), Ui.S(288), Ui.S(100));
            f.Choice("Cancel", DialogResult.Cancel, false, wide - Ui.S(220), Ui.S(288), Ui.S(100));
            f.ActiveControl = hex;
            if (f.ShowDialog(Asking()) != DialogResult.OK) return false;
            colour = FromHsv(hue, sat, val);
            return true;
        }
    }
}
