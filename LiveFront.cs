using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Timer = System.Windows.Forms.Timer;

// The scene window hides the page under it. This see-through window of Sill's own sits above
// the scene and carries the page's clock, search box and links.
class Front : Form
{
    public Action<Point, bool> Clicked;

    public Front()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x80000 | 0x8000000 | 0x80;   // layered, never takes focus, not in Alt+Tab
            return p;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // clicking does not activate it
        base.WndProc(ref m);
    }

    // see-through pixels never get here: Windows passes those clicks on to the scene
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (Clicked == null) return;
        if (e.Button == MouseButtons.Left) Clicked(e.Location, (ModifierKeys & Keys.Control) != 0);
        else if (e.Button == MouseButtons.Middle) Clicked(e.Location, true);
    }

    // The page is photographed on black and on white. Where the two differ, it is see-through.
    public static byte[] Merge(byte[] black, byte[] white)
    {
        for (int i = 0; i < black.Length; i += 4)
        {
            int alpha = 255 - (white[i + 1] - black[i + 1]);
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            for (int c = 0; c < 3; c++)
                if (black[i + c] > alpha) black[i + c] = (byte)alpha;
            black[i + 3] = (byte)alpha;
        }
        return black;
    }

    public static bool MostlyClear(byte[] pixels)
    {
        int solid = 0;
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] > 200) solid++;
        return solid < pixels.Length / 4 * 0.35;
    }

    // pixels: blue, green, red, alpha, already multiplied by alpha, top row first
    public void Draw(byte[] pixels, Size size, Point at)
    {
        shown = pixels;
        shownSize = size;
        Push(pixels, size, at);
    }

    byte[] shown;
    Size shownSize;

    public void Restore() { if (shown != null) Push(shown, shownSize, Location); }

    // typed text goes straight onto the see-through search bar, so no box ever covers it
    public void Typed(Rectangle bar, int textLeft, string text, string beforeCaret, bool caretOn, Color colour, Font font)
    {
        if (shown == null) return;
        int wide = shownSize.Width, end = bar.Right - bar.Height / 2;
        var area = Rectangle.Intersect(new Rectangle(bar.X + textLeft - 2, bar.Y + 3, end - bar.X - textLeft + 2, bar.Height - 6),
            new Rectangle(Point.Empty, shownSize));
        if (area.Width < 8 || area.Height < 8) return;
        byte[] copy = (byte[])shown.Clone();
        // rub out the placeholder with the empty colour from the right-hand end of the same row
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                Buffer.BlockCopy(shown, (y * wide + area.Right - 1) * 4, copy, (y * wide + x) * 4, 4);
        var pin = GCHandle.Alloc(copy, GCHandleType.Pinned);
        try
        {
            using (var image = new Bitmap(wide, shownSize.Height, wide * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, pin.AddrOfPinnedObject()))
            using (var g = Graphics.FromImage(image))
            using (var brush = new SolidBrush(colour))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.SetClip(area);
                float caret = g.MeasureString(beforeCaret, font, PointF.Empty, format).Width;
                float x = bar.X + textLeft - Math.Max(0, caret - area.Width + 8);   // long text slides left
                float y = bar.Y + (bar.Height - font.GetHeight(g)) / 2f;
                g.DrawString(text, font, brush, new PointF(x, y), format);
                if (caretOn) g.FillRectangle(brush, x + caret, y + 2, 2, font.GetHeight(g) - 4);
            }
        }
        finally { pin.Free(); }
        Push(copy, shownSize, Location);
    }

    void Push(byte[] pixels, Size size, Point at)
    {
        var header = new Win.Header();
        header.size = 40;
        header.width = size.Width;
        header.height = -size.Height;
        header.planes = 1;
        header.bits = 32;
        IntPtr memory = Win.CreateCompatibleDC(IntPtr.Zero), bits;
        IntPtr bitmap = Win.CreateDIBSection(memory, ref header, 0, out bits, IntPtr.Zero, 0);
        if (bitmap != IntPtr.Zero)
        {
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            IntPtr old = Win.SelectObject(memory, bitmap);
            Point from = Point.Empty;
            var blend = new Win.Blend();
            blend.alpha = 255;
            blend.format = 1;
            Bounds = new Rectangle(at, size);
            Win.UpdateLayeredWindow(Handle, IntPtr.Zero, ref at, ref size, memory, ref from, 0, ref blend, 2);
            Win.SelectObject(memory, old);
            Win.DeleteObject(bitmap);
        }
        Win.DeleteDC(memory);
    }
}

partial class Browser
{
    Front front;
    bool frontBusy;
    string frontKey = "";
    Size frontSize;   // the size of the web view the front was drawn for

    // hides everything except the clock, search box and links, on a plain background
    const string Bare = "(function(back){var s=document.getElementById('sillfront');" +
        "if(!s){s=document.createElement('style');s.id='sillfront';document.documentElement.appendChild(s)}" +
        "s.textContent='body{background:'+back+'!important}body>:not(.wrap){display:none!important}.card .del,#drop{opacity:.45!important}';if(window.c)c()})";

    void HideFront()
    {
        if (typing != null) typing.Close();
        if (front != null) front.Hide();
    }

    // another Sill window over the page must stay on top, so wait until it has gone
    bool Covered(Rectangle area)
    {
        if (!Win.IsWindowEnabled(Handle)) return true;
        foreach (Form f in Application.OpenForms)
            if (f != this && f != front && f != typing && !(f is NoteForm) && f.Visible && f.Bounds.IntersectsWith(area)) return true;
        return false;
    }

    void ShowFront()
    {
        Control view = current.View;
        Point at = view.PointToScreen(Point.Empty);
        string key = view.ClientSize + " " + (On("noclock") ? "" : DateTime.Now.ToString("HH:mm"));
        if (key != frontKey && typing == null && !frontBusy && !glassBusy && (DateTime.Now - liveSwitched).TotalMilliseconds > 600) { frontKey = key; RefreshFront(current); }
        if (front == null) return;
        if (frontSize != view.ClientSize) { front.Hide(); return; }
        if (front.Location != at) front.Location = at;
        ClipFront(new Rectangle(at, frontSize));
        if (!front.Visible && !Covered(new Rectangle(at, frontSize))) front.Show();
    }

    string frontCut = "";

    // the sidebar can open over the page, and the clock must not draw on top of it
    void ClipFront(Rectangle area)
    {
        Rectangle cut = side.Visible ? Rectangle.Intersect(area, side.RectangleToScreen(side.ClientRectangle)) : Rectangle.Empty;
        if (cut.Width <= 0 || cut.Height <= 0) cut = Rectangle.Empty;
        else cut.Offset(-area.X, -area.Y);
        if (cut.ToString() + area.Size == frontCut) return;
        frontCut = cut.ToString() + area.Size;
        if (cut.IsEmpty) { front.Region = null; return; }
        Region shape = new Region(new Rectangle(Point.Empty, area.Size));
        shape.Exclude(cut);
        front.Region = shape;
    }

    static async Task<byte[]> Photograph(CoreWebView2 core, string back, Size[] size)
    {
        await core.ExecuteScriptAsync(Bare + "('" + back + "')");
        await Task.Delay(120);   // let it be drawn
        using (MemoryStream shot = new MemoryStream())
        {
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, shot);
            shot.Position = 0;
            using (Bitmap image = new Bitmap(shot))
            {
                size[0] = image.Size;
                BitmapData data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] pixels = new byte[image.Width * image.Height * 4];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                image.UnlockBits(data);
                return pixels;
            }
        }
    }

    async void RefreshFront(Tab t)
    {
        frontBusy = true;
        CoreWebView2 core = t.View.CoreWebView2;
        Size wanted = t.View.ClientSize;
        try
        {
            Size[] first = new Size[1], second = new Size[1];
            byte[] black = await Photograph(core, "#000", first);
            byte[] white = await Photograph(core, "#fff", second);
            // only if the scene is still showing on the same tab
            byte[] merged = first[0] == second[0] ? await Task.Run(() => Front.Merge(black, white)) : null;
            // a page caught half drawn comes out mostly solid, which would show as a black box
            if (merged != null && !Front.MostlyClear(merged)) { merged = null; frontKey = ""; }
            if (merged != null && liveWindow != IntPtr.Zero && liveParked == DateTime.MinValue && t == current)
            {
                if (front == null)
                {
                    front = new Front();
                    front.Owner = this;
                    front.Cursor = Cursors.Hand;
                    front.Clicked = FrontClick;
                }
                front.Draw(merged, first[0], t.View.PointToScreen(Point.Empty));
                frontSize = wanted;
            }
            else frontKey = "";   // try again
        }
        catch (Exception ex) { Note("Clock and search box: " + ex.Message); }
        try { await core.ExecuteScriptAsync("var s=document.getElementById('sillfront');if(s)s.remove()"); }
        catch (Exception) { }
        frontBusy = false;
    }

    Form typing;

    // the page's own box is under the scene, so a real text box is laid over where it is drawn
    async void TypeSearch(CoreWebView2 core)
    {
        if (typing != null) { typing.Activate(); return; }
        string answer = await core.ExecuteScriptAsync("(function(){var i=document.querySelector('.wrap form input:not([type=hidden])');" +
            "if(!i)return null;var r=i.form.getBoundingClientRect(),d=devicePixelRatio;" +
            "return [r.left*d,r.top*d,r.width*d,r.height*d,(i.getBoundingClientRect().left-r.left)*d]})()");
        double[] r = Js.Read<double[]>(answer);
        if (r == null || r.Length != 5 || typing != null) { if (r == null) { address.Focus(); address.SelectAll(); } return; }

        // the whole pill is replaced while typing, so there is no second box to clash with it
        int wide = (int)r[2], high = (int)r[3], left = (int)r[4];
        Form f = typing = new Form();
        f.AutoScaleMode = AutoScaleMode.None;
        f.FormBorderStyle = FormBorderStyle.None;
        f.ShowInTaskbar = false;
        f.StartPosition = FormStartPosition.Manual;
        f.Opacity = 0.01;
        TextBox text = new TextBox();
        text.BorderStyle = BorderStyle.None;
        text.SetBounds(left, high / 3, wide - left - Ui.S(20), text.PreferredHeight);
        f.Controls.Add(text);
        Brightness();
        Font font = new Font("Segoe UI", 11.5f);
        Color ink = brightSearch ? Color.FromArgb(22, 22, 26) : Color.White;
        Rectangle bar = new Rectangle((int)r[0], (int)r[1], wide, high);
        bool caretOn = true;
        Action draw = delegate
        {
            if (front != null && !f.IsDisposed) front.Typed(bar, left, text.Text, text.Text.Substring(0, text.SelectionStart), caretOn, ink, font);
        };
        Timer blink = new Timer();
        blink.Interval = 500;
        blink.Tick += delegate { caretOn = !caretOn; draw(); };
        text.TextChanged += delegate { caretOn = true; draw(); };
        text.KeyUp += delegate { draw(); };
        Point at = current.View.PointToScreen(new Point((int)r[0], (int)r[1]));
        text.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; f.Close(); }
            if (e.KeyCode != Keys.Enter || text.Text.Trim() == "") return;
            e.SuppressKeyPress = true;
            string query = Js.Write(text.Text);
            f.Close();
            HideFront();
            // submit the page's own form, so the chosen search engine is used
            core.ExecuteScriptAsync("(function(){var i=document.querySelector('.wrap form input:not([type=hidden])');i.value=" + query + ";i.form.requestSubmit()})()");
        };
        f.Deactivate += delegate { if (!f.Disposing && !f.IsDisposed) f.BeginInvoke((Action)f.Close); };
        f.FormClosed += delegate
        {
            typing = null;
            blink.Dispose();
            font.Dispose();
            if (front != null) front.Restore();
        };
        f.Show(this);
        f.Bounds = new Rectangle(at.X, at.Y, wide, high);
        blink.Start();
        draw();
        f.Activate();
        text.Focus();
    }

    async void WriteOnCard(CoreWebView2 core, Point at)
    {
        editTab = current;
        ParkLive();
        current.View.Focus();
        await core.ExecuteScriptAsync("(function(x,y){var e=document.elementFromPoint(x/devicePixelRatio,y/devicePixelRatio),k=e&&e.closest('.card,.goal');" +
            "if(!k)return;var f=e.closest('input,textarea')||k.querySelector('input,textarea');f.blur();f.focus()})(" + at.X + "," + at.Y + ")");
    }

    // ask the page what is under the pointer, then do what clicking it there would have done
    async void FrontClick(Point at, bool newTab)
    {
        try
        {
            CoreWebView2 core = current.View.CoreWebView2;
            string answer = await core.ExecuteScriptAsync("(function(x,y){var e=document.elementFromPoint(x/devicePixelRatio,y/devicePixelRatio);" +
                "if(!e)return '';var a=e.closest('a');if(a)return a.href;" +
                // dashboard cards: buttons are pressed where they are, anything else starts typing
                "var k=e.closest('.card,.goal');if(k){var b=e.closest('button');if(b){b.click();return ''}" +
                "return k.querySelector('textarea,input:not([hidden])')?'write':''}" +
                "return e.closest('form')?'search':''})(" + at.X + "," + at.Y + ")");
            string what = Js.Read<string>(answer);
            if (string.IsNullOrEmpty(what)) return;
            Activate();
            if (what == "search") TypeSearch(core);
            else if (what == "write") WriteOnCard(core, at);
            else if (newTab) Open(what);
            else { HideFront(); core.Navigate(what); }
        }
        catch (Exception ex) { Note("Click: " + ex.Message); }
    }
}
