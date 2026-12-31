// Tab search (Ctrl+P).
using System;
using System.Drawing;
using System.Windows.Forms;

partial class Browser
{
    // ---------- tab search (Ctrl+P) ----------

    void BuildTabSearch()
    {
        tabSearch.Size = new Size(Ui.S(470), Ui.S(380));
        tabSearch.Visible = false;
        tabSearch.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Round(g, Theme.Lift, new Rectangle(0, 0, tabSearch.Width - 1, tabSearch.Height - 1), Ui.S(16));
            Frame(g, Theme.Line, new Rectangle(0, 0, tabSearch.Width - 2, tabSearch.Height - 2), Ui.S(16));
        };
        tabSearchBox.BorderStyle = BorderStyle.None;
        tabSearchBox.SetBounds(Ui.S(18), Ui.S(16), Ui.S(430), Ui.S(22));
        tabSearchBox.HandleCreated += delegate { SendMessage(tabSearchBox.Handle, 0x1501, (IntPtr)1, "Search tabs"); };
        tabSearchBox.TextChanged += delegate { FillTabs(tabSearchBox.Text); };
        tabSearchBox.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down && tabList.Items.Count > 0) { e.Handled = true; tabList.SelectedIndex = Math.Min(tabList.Items.Count - 1, tabList.SelectedIndex + 1); }
            else if (e.KeyCode == Keys.Up && tabList.Items.Count > 0) { e.Handled = true; tabList.SelectedIndex = Math.Max(0, tabList.SelectedIndex - 1); }
            else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; PickTab(tabList.SelectedItem as Tab); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseTabSearch(); }
        };
        tabList.BorderStyle = BorderStyle.None;
        tabList.DrawMode = DrawMode.OwnerDrawFixed;
        tabList.ItemHeight = Ui.S(46);
        tabList.IntegralHeight = false;
        tabList.TabStop = false;
        tabList.SetBounds(Ui.S(10), Ui.S(52), Ui.S(450), Ui.S(316));
        tabList.DrawItem += delegate(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            Tab t = tabList.Items[e.Index] as Tab;
            if (t == null) return;
            Graphics g = e.Graphics;
            bool on = (e.State & DrawItemState.Selected) != 0;
            using (Brush fill = new SolidBrush(Theme.Lift)) g.FillRectangle(fill, e.Bounds);
            if (on) Round(g, Theme.Glow, new Rectangle(e.Bounds.X, e.Bounds.Y + 1, e.Bounds.Width - 1, e.Bounds.Height - 3), Ui.S(20));
            Rectangle r = e.Bounds;
            TextRenderer.DrawText(g, t.Row.Text, Font, new Rectangle(r.X + Ui.S(12), r.Y + Ui.S(5), r.Width - Ui.S(24), Ui.S(20)), Theme.Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            string where = (t.Space == "" ? "" : t.Space + "  \u00b7  ") + (t.Url != null ? t.Url : "sill://" + (t.Page ?? ""));
            TextRenderer.DrawText(g, where, Tiny, new Rectangle(r.X + Ui.S(12), r.Y + Ui.S(24), r.Width - Ui.S(24), Ui.S(16)), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        tabList.DoubleClick += delegate { PickTab(tabList.SelectedItem as Tab); };
        tabList.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.Handled = true; PickTab(tabList.SelectedItem as Tab); }
            else if (e.KeyCode == Keys.Escape) { e.Handled = true; CloseTabSearch(); }
        };
        tabSearch.Controls.Add(tabSearchBox);
        tabSearch.Controls.Add(tabList);
        stage.Controls.Add(tabSearch);
    }

    void OpenTabSearch()
    {
        if (tabs.Count == 0) return;
        tabSearchBox.Text = "";
        FillTabs("");
        tabSearch.Location = new Point(Math.Max(Ui.S(8), (stage.ClientSize.Width - tabSearch.Width) / 2), Ui.S(64));
        tabSearch.Visible = true;
        tabSearch.BringToFront();
        tabSearchBox.Focus();
    }

    void FillTabs(string query)
    {
        string q = query.Trim().ToLower();
        tabList.BeginUpdate();
        tabList.Items.Clear();
        foreach (Tab t in tabs)
        {
            if (q != "" && (t.Row.Text + " " + (t.Url ?? "") + " " + t.Space).ToLower().IndexOf(q) < 0) continue;
            tabList.Items.Add(t);
        }
        if (tabList.Items.Count > 0) tabList.SelectedIndex = 0;
        tabList.EndUpdate();
        tabList.Invalidate();
    }

    void CloseTabSearch()
    {
        if (!tabSearch.Visible) return;
        tabSearch.Visible = false;
        if (Ready()) current.View.Focus();
    }

    void PickTab(Tab t)
    {
        CloseTabSearch();
        if (t != null) Show(t);
    }
}
