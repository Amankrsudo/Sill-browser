// Smooth rounded corners for the web area. Cutting a window to a shape works in whole pixels and leaves
// steps, so four tiny see-through pieces lie over the corners instead and blend the edge softly.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

class CornerPiece : Control
{
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x80000 | 0x20;   // layered, clicks pass through
            return p;
        }
    }

    protected override void OnPaint(PaintEventArgs e) { }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    // corner: 0 top left, 1 top right, 2 bottom right, 3 bottom left. Outside the curve is the window behind
    // the web area; inside it stays see-through.
    public static Bitmap Art(int corner, int radius, Bitmap behind, Point at, Color plain)
    {
        Bitmap art = new Bitmap(radius, radius, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        float cx = corner == 0 || corner == 3 ? radius : 0, cy = corner < 2 ? radius : 0;
        for (int y = 0; y < radius; y++)
            for (int x = 0; x < radius; x++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                double outside = Math.Max(0, Math.Min(1, Math.Sqrt(dx * dx + dy * dy) - radius + 0.5));
                if (outside <= 0) continue;
                Color c = plain;
                if (behind != null && at.X + x >= 0 && at.Y + y >= 0 && at.X + x < behind.Width && at.Y + y < behind.Height)
                    c = behind.GetPixel(at.X + x, at.Y + y);
                art.SetPixel(x, y, Color.FromArgb((int)Math.Round(outside * 255), c.R, c.G, c.B));
            }
        return art;
    }
}

partial class Browser
{
    CornerPiece[] corners;
    bool cornersFailed;
    string cornerLook = "";
    Bitmap cornerBehind;

    void RoundStage()
    {
        if (full)
        {
            stage.Region = null;
            if (corners != null) foreach (CornerPiece c in corners) c.Visible = false;
            cornerLook = "";
            return;
        }
        if (stage.Width < Ui.S(30) || stage.Height < Ui.S(30)) return;
        int radius = Ui.S(18) / 2;
        if (!cornersFailed && IsHandleCreated && stage.Parent == this)
            try
            {
                if (corners == null)
                {
                    corners = new CornerPiece[4];
                    for (int i = 0; i < 4; i++)
                    {
                        corners[i] = new CornerPiece();
                        corners[i].Size = new Size(radius, radius);
                        Controls.Add(corners[i]);
                        Controls.SetChildIndex(corners[i], Controls.GetChildIndex(stage));   // just above the web area
                    }
                }
                string look = stage.Bounds + " " + Theme.Back.ToArgb();
                if (look == cornerLook && cornerBehind == Glass.Picture) return;
                for (int i = 0; i < 4; i++)
                {
                    Point at = new Point(i == 0 || i == 3 ? stage.Left : stage.Right - radius, i < 2 ? stage.Top : stage.Bottom - radius);
                    corners[i].Location = at;
                    corners[i].Visible = true;
                    using (Bitmap art = CornerPiece.Art(i, radius, Glass.Picture, at, Theme.Back))
                        if (!Rim.Push(corners[i].Handle, art)) throw new InvalidOperationException("corner not drawn");
                }
                cornerLook = look;
                cornerBehind = Glass.Picture;
                Region old = stage.Region;
                stage.Region = null;
                if (old != null) old.Dispose();
                return;
            }
            catch (Exception ex)
            {
                // the plain cut corners, as before
                cornersFailed = true;
                Note("Smooth corners: " + ex.Message);
                if (corners != null) foreach (CornerPiece c in corners) if (c != null) c.Visible = false;
            }
        using (GraphicsPath path = Theme.Shape(new Rectangle(0, 0, stage.Width, stage.Height), radius * 2))
        {
            Region stale = stage.Region;
            stage.Region = new Region(path);
            if (stale != null) stale.Dispose();
        }
    }
}
