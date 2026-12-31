// Customising a scene wallpaper: its own options (from project.json) are shown here, sent to the running
// scene with Wallpaper Engine's applyProperties command, and remembered for each wallpaper.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

class PaperOption
{
    public string Key, Label, Type, Condition;
    public object Start;   // the wallpaper's own setting
    public double Min, Max = 100, Step = 1;
    public double Order;
    public readonly List<KeyValuePair<string, object>> Choices = new List<KeyValuePair<string, object>>();
}

// a setting row with a bar that is dragged; the value is sent when the mouse is let go
class SliderRow : Control
{
    public double Min, Max, Step, Value;
    public event EventHandler Picked;
    bool dragging;

    public SliderRow()
    {
        DoubleBuffered = true;
        Size = new Size(Ui.S(450), Ui.S(46));
        Margin = new Padding(0, 0, 0, Ui.S(6));
        Cursor = Cursors.Hand;
    }

    Rectangle Track { get { return new Rectangle(Ui.S(220), Height / 2 - Ui.S(3), Width - Ui.S(300), Ui.S(6)); } }

    void Drag(int x)
    {
        double part = Math.Max(0, Math.Min(1, (x - Track.X) / (double)Track.Width));
        Value = Math.Max(Min, Math.Min(Max, Min + Math.Round(part * (Max - Min) / Step) * Step));
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button != MouseButtons.Left || e.X < Track.X - Ui.S(10)) return; dragging = true; Drag(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { if (dragging) Drag(e.X); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging) return;
        dragging = false;
        if (Picked != null) Picked(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Back);
        Browser.Round(g, Theme.Soft, new Rectangle(0, 0, Width - 1, Height - 1), Ui.S(14));
        TextRenderer.DrawText(g, Text, Font, new Rectangle(Ui.S(16), 0, Ui.S(196), Height), Theme.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        Rectangle track = Track;
        Browser.Round(g, Theme.Line, track, track.Height);
        int at = track.X + (int)(track.Width * (Max > Min ? (Value - Min) / (Max - Min) : 0));
        Browser.Round(g, Theme.Accent, new Rectangle(track.X, track.Y, Math.Max(track.Height, at - track.X), track.Height), track.Height);
        using (Brush knob = new SolidBrush(Theme.Accent)) g.FillEllipse(knob, at - Ui.S(8), Height / 2 - Ui.S(8), Ui.S(16), Ui.S(16));
        TextRenderer.DrawText(g, Value.ToString("0.##", CultureInfo.InvariantCulture), Font, new Rectangle(Width - Ui.S(72), 0, Ui.S(56), Height), Theme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
    }
}

partial class Browser
{
    static string Word(object value) { return Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""; }

    static double Number(object value, double otherwise)
    {
        if (value is bool) return (bool)value ? 1 : 0;
        double n;
        return double.TryParse(Word(value), NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n : otherwise;
    }

    // labels may carry web markup, or be one of Wallpaper Engine's own names
    static string PlainLabel(string label, Dictionary<string, object> words)
    {
        object found;
        if (words != null && words.TryGetValue(label, out found)) label = Word(found);
        if (label.StartsWith("ui_"))
        {
            label = label.Replace("ui_browse_properties_", "").Replace("ui_", "").Replace('_', ' ');
            if (label.Length > 0) label = char.ToUpper(label[0]) + label.Substring(1);
        }
        label = System.Net.WebUtility.HtmlDecode(Regex.Replace(label, "<[^>]*>", " "));
        return Regex.Replace(label, "\\s+", " ").Trim();
    }

    static List<PaperOption> ReadOptions(string folder)
    {
        List<PaperOption> found = new List<PaperOption>();
        try
        {
            object project = Js.Tree(File.ReadAllText(Path.Combine(folder, "project.json")));
            Dictionary<string, object> all = Dig(project, "general", "properties") as Dictionary<string, object>;
            if (all == null) return found;
            Dictionary<string, object> words = Dig(project, "general", "localization", "en-us") as Dictionary<string, object>;
            int at = 0;
            // some wallpapers give "order" to only some settings; the rest are placed by "index" on the same scale
            double shift = 0;
            foreach (object value in all.Values)
                if (Dig(value, "order") != null && Dig(value, "index") != null) { shift = Number(Dig(value, "order"), 0) - Number(Dig(value, "index"), 0); break; }
            foreach (KeyValuePair<string, object> p in all)
            {
                Dictionary<string, object> map = p.Value as Dictionary<string, object>;
                if (map == null) continue;
                PaperOption o = new PaperOption();
                o.Key = p.Key;
                o.Type = Field(map, "type").ToLowerInvariant();
                o.Label = PlainLabel(Field(map, "text"), words);
                o.Condition = Field(map, "condition");
                map.TryGetValue("value", out o.Start);
                object item;
                o.Order = map.TryGetValue("order", out item) ? Number(item, at) : map.TryGetValue("index", out item) ? Number(item, at) + shift : at;
                at++;
                if (o.Type == "combo")
                {
                    object[] choices = Dig(map, "options") as object[];
                    if (choices != null)
                        foreach (object c in choices)
                        {
                            object value = Dig(c, "value");
                            if (value != null) o.Choices.Add(new KeyValuePair<string, object>(PlainLabel(Word(Dig(c, "label")), words), value));
                        }
                    if (o.Choices.Count == 0) continue;
                }
                else if (o.Type == "slider")
                {
                    o.Min = map.TryGetValue("min", out item) ? Number(item, 0) : 0;
                    o.Max = map.TryGetValue("max", out item) ? Number(item, 100) : 100;
                    if (o.Max <= o.Min) continue;
                    bool fine = o.Min != Math.Floor(o.Min) || o.Max != Math.Floor(o.Max) || Number(o.Start, 0) != Math.Floor(Number(o.Start, 0))
                        || (map.TryGetValue("fraction", out item) && Equals(item, true));
                    o.Step = map.TryGetValue("step", out item) && Number(item, 0) > 0 ? Number(item, 1) : fine ? (o.Max - o.Min) / 100 : 1;
                }
                // "text" is a heading; "" is how some wallpapers write one. Files and folders are not offered yet.
                else if (o.Type == "text" || o.Type == "" || o.Type == "group") { o.Type = "text"; if (o.Label == "") continue; }
                else if (o.Type != "bool" && o.Type != "color" && o.Type != "textinput") continue;
                if (o.Label == "") o.Label = o.Key;
                found.Add(o);
            }
            // a stable sort: equal numbers keep the order of the file
            List<PaperOption> read = new List<PaperOption>(found);
            found.Sort(delegate(PaperOption a, PaperOption b) { int by = a.Order.CompareTo(b.Order); return by != 0 ? by : read.IndexOf(a).CompareTo(read.IndexOf(b)); });
        }
        catch (Exception) { }
        return found;
    }

    // Options can depend on others ("mode.value == 'a'"). The text comes from the wallpaper, so it is only
    // read here, never run. Anything not understood leaves the option showing.
    static bool Shows(string condition, Dictionary<string, object> values)
    {
        if (string.IsNullOrWhiteSpace(condition)) return true;
        List<string> words = new List<string>();
        foreach (Match m in Regex.Matches(condition, "===|!==|==|!=|<=|>=|&&|\\|\\||[<>!()]|'[^']*'|\"[^\"]*\"|-?[\\d.]+|[\\w.]+|\\S"))
            words.Add(m.Value);
        try
        {
            int at = 0;
            object result = Either(words, ref at, values, 0);
            return at != words.Count || Truth(result);
        }
        catch (Exception) { return true; }
    }

    static bool Truth(object v)
    {
        if (v is bool) return (bool)v;
        string s = Word(v);
        double n;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n != 0 : s != "";
    }

    static object Either(List<string> w, ref int at, Dictionary<string, object> values, int depth)
    {
        object v = Both(w, ref at, values, depth);
        while (at < w.Count && w[at] == "||") { at++; object other = Both(w, ref at, values, depth); v = Truth(v) || Truth(other); }
        return v;
    }

    static object Both(List<string> w, ref int at, Dictionary<string, object> values, int depth)
    {
        object v = Compare(w, ref at, values, depth);
        while (at < w.Count && w[at] == "&&") { at++; object other = Compare(w, ref at, values, depth); v = Truth(v) && Truth(other); }
        return v;
    }

    static object Compare(List<string> w, ref int at, Dictionary<string, object> values, int depth)
    {
        object left = One(w, ref at, values, depth);
        if (at >= w.Count) return left;
        string op = w[at];
        if (op != "==" && op != "===" && op != "!=" && op != "!==" && op != "<" && op != ">" && op != "<=" && op != ">=") return left;
        at++;
        object right = One(w, ref at, values, depth);
        double a = Number(left, double.NaN), b = Number(right, double.NaN);
        bool numbers = !double.IsNaN(a) && !double.IsNaN(b);
        bool same = numbers ? a == b : Word(left) == Word(right);
        if (op[0] == '=') return same;
        if (op[0] == '!') return !same;
        if (!numbers) throw new FormatException();
        return op == "<" ? a < b : op == ">" ? a > b : op == "<=" ? a <= b : a >= b;
    }

    static object One(List<string> w, ref int at, Dictionary<string, object> values, int depth)
    {
        if (depth > 20) throw new FormatException();
        string word = w[at++];
        if (word == "!") return !Truth(One(w, ref at, values, depth + 1));
        if (word == "(")
        {
            object inside = Either(w, ref at, values, depth + 1);
            if (w[at++] != ")") throw new FormatException();
            return inside;
        }
        if (word.Length > 1 && (word[0] == '\'' || word[0] == '"')) return word.Substring(1, word.Length - 2);
        if (word == "true") return true;
        if (word == "false") return false;
        double n;
        if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return n;
        if (word.EndsWith(".value")) return values[word.Substring(0, word.Length - 6)];
        throw new FormatException();
    }

    // The command line Wallpaper Engine reads. "~" is written as a code so that no value can close the
    // RAW~( )~END wrapper early and add commands of its own.
    static string PropertyArgs(Dictionary<string, object> values, string window)
    {
        return "-control applyProperties -properties RAW~(" + Js.Write(values).Replace("~", "\\u007e") + ")~END -location \"" + window + "\"";
    }

    static string OptionsKey(string folder) { return "weopt:" + StableKey(folder.ToLowerInvariant()); }

    static Dictionary<string, object> SavedOptions(string folder)
    {
        try
        {
            string kept = Get(OptionsKey(folder));
            if (kept != "") return (Dictionary<string, object>)Js.Tree(kept);
        }
        catch (Exception) { }
        return new Dictionary<string, object>();
    }

    void SendOptions(Dictionary<string, object> values)
    {
        if (values.Count == 0 || liveWindow == IntPtr.Zero || liveExe == "" || Engine() == null) return;
        try
        {
            string args = PropertyArgs(values, LiveName());
            Note("Options: " + args);
            Process.Start(new ProcessStartInfo(liveExe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(liveExe) }).Dispose();
            // the glass takes a new still once the scene has changed
            glassKey = "";
            liveShown = DateTime.Now;
        }
        catch (Exception ex) { Note("Options: " + ex.Message); }
    }

    // a scene that has just opened is given the remembered choices, twice in case it was still loading
    void RestoreOptions(IntPtr window, string folder)
    {
        int left = 2;
        Timer later = new Timer();
        later.Interval = 800;
        later.Tick += delegate
        {
            if (liveWindow != window || --left < 0) { later.Dispose(); return; }
            SendOptions(SavedOptions(folder));
            later.Interval = 5000;
            if (left == 0) later.Dispose();
        };
        later.Start();
    }

    void CustomisePaper()
    {
        string folder = Get("wepaper");
        Paper paper = Directory.Exists(folder) ? ReadPaper(folder) : null;
        if (paper == null || paper.Type != "scene") { Toast("Choose a live scene wallpaper first."); return; }
        List<PaperOption> options = ReadOptions(folder);
        bool none = !options.Exists(delegate(PaperOption o) { return o.Type != "text"; });
        PaperOption speed = new PaperOption();
        speed.Key = "rate";
        speed.Label = "Playback speed";
        speed.Type = "slider";
        speed.Min = 10;
        speed.Max = 200;
        speed.Start = 100;
        if (!options.Exists(delegate(PaperOption o) { return o.Key == "rate"; })) options.Insert(0, speed);

        Dictionary<string, object> saved = SavedOptions(folder), values = new Dictionary<string, object>();
        foreach (PaperOption o in options)
        {
            object kept;
            values[o.Key] = saved.TryGetValue(o.Key, out kept) ? kept : o.Start;
        }
        using (Form f = new Form())
        {
            f.Text = "Customise wallpaper";
            f.Font = Font;
            f.ClientSize = new Size(Ui.S(490), Math.Min(Ui.S(560), Height - Ui.S(80)));
            f.MinimizeBox = f.MaximizeBox = false;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            // to the right of the window, so the wallpaper can be seen changing
            f.StartPosition = FormStartPosition.Manual;
            Rectangle screen = Screen.FromControl(this).WorkingArea;
            f.Location = new Point(Math.Max(screen.Left, Math.Min(Right, screen.Right) - f.Width - Ui.S(24)), Math.Max(screen.Top, Top + Ui.S(70)));
            f.KeyPreview = true;
            f.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) f.Close(); };
            f.BackColor = Theme.Back;
            f.ForeColor = Theme.Ink;
            FlowLayoutPanel body = new FlowLayoutPanel();
            body.Dock = DockStyle.Fill;
            body.FlowDirection = FlowDirection.TopDown;
            body.WrapContents = false;
            body.AutoScroll = true;
            body.Padding = new Padding(Ui.S(10), Ui.S(10), 0, Ui.S(10));
            f.Controls.Add(body);

            List<KeyValuePair<PaperOption, Control>> rows = new List<KeyValuePair<PaperOption, Control>>();
            Action refresh = delegate
            {
                body.SuspendLayout();
                foreach (KeyValuePair<PaperOption, Control> row in rows)
                {
                    row.Value.Visible = Shows(row.Key.Condition, values);
                    row.Value.Invalidate();
                }
                body.ResumeLayout();
            };
            Action<PaperOption, object> change = delegate(PaperOption o, object value)
            {
                values[o.Key] = value;
                saved[o.Key] = value;
                cfg[OptionsKey(folder)] = Js.Write(saved);
                WriteCfg();
                Dictionary<string, object> one = new Dictionary<string, object>();
                one[o.Key] = value;
                SendOptions(one);
                refresh();
            };
            if (none)
            {
                Label empty = new Label();
                empty.Text = "This wallpaper has no settings of its own.";
                empty.ForeColor = Theme.Muted;
                empty.Size = new Size(Ui.S(450), Ui.S(28));
                body.Controls.Add(empty);
            }
            foreach (PaperOption option in options)
            {
                PaperOption o = option;
                if (o.Type == "text")
                {
                    Label head = new Label();
                    head.Text = o.Label;
                    head.UseMnemonic = false;
                    head.AutoEllipsis = true;
                    head.ForeColor = Theme.Muted;
                    head.Size = new Size(Ui.S(450), Ui.S(28));
                    head.TextAlign = ContentAlignment.BottomLeft;
                    body.Controls.Add(head);
                    rows.Add(new KeyValuePair<PaperOption, Control>(o, head));
                    continue;
                }
                Control made;
                if (o.Type == "slider")
                {
                    SliderRow r = new SliderRow();
                    r.Min = o.Min;
                    r.Max = o.Max;
                    r.Step = o.Step;
                    r.Value = Math.Max(o.Min, Math.Min(o.Max, Number(values[o.Key], o.Min)));
                    r.Picked += delegate
                    {
                        double v = Math.Round(r.Value, 4);
                        change(o, v == Math.Floor(v) ? (object)(long)v : v);
                    };
                    made = r;
                }
                else
                {
                    SettingRow r = new SettingRow();
                    if (o.Type == "bool")
                    {
                        r.State = delegate { return Truth(values[o.Key]); };
                        r.Click += delegate { change(o, !Truth(values[o.Key])); };
                    }
                    else if (o.Type == "combo")
                    {
                        r.Value = delegate
                        {
                            foreach (KeyValuePair<string, object> c in o.Choices) if (Word(c.Value) == Word(values[o.Key])) return c.Key;
                            return Word(values[o.Key]);
                        };
                        r.Click += delegate
                        {
                            ContextMenuStrip m = new ContextMenuStrip();
                            foreach (KeyValuePair<string, object> c in o.Choices)
                            {
                                object picked = c.Value;
                                Item(m.Items, c.Key, delegate { change(o, picked); }).Checked = Word(picked) == Word(values[o.Key]);
                            }
                            Present(m);
                        };
                    }
                    else if (o.Type == "color")
                    {
                        r.Value = delegate { return HexText(WallpaperColour(values[o.Key])); };
                        r.Click += delegate
                        {
                            Color picked = WallpaperColour(values[o.Key]);
                            if (PickColour(ref picked))
                                change(o, string.Format(CultureInfo.InvariantCulture, "{0:0.#####} {1:0.#####} {2:0.#####}", picked.R / 255.0, picked.G / 255.0, picked.B / 255.0));
                        };
                    }
                    else
                    {
                        r.Value = delegate { return Word(values[o.Key]); };
                        r.Click += delegate
                        {
                            string typed = Ask(o.Label);
                            if (typed != "") change(o, typed);
                        };
                    }
                    made = r;
                }
                made.Text = o.Label;
                body.Controls.Add(made);
                rows.Add(new KeyValuePair<PaperOption, Control>(o, made));
            }

            Button reset = Plain("Reset to original", Ui.S(450));
            reset.Height = Ui.S(34);
            reset.TextAlign = ContentAlignment.MiddleCenter;
            reset.BackColor = Theme.Lift;
            reset.ForeColor = Theme.Ink;
            reset.Click += delegate
            {
                Dictionary<string, object> own = new Dictionary<string, object>();
                foreach (PaperOption o in options) if (o.Type != "text" && o.Start != null && saved.ContainsKey(o.Key)) own[o.Key] = o.Start;
                saved.Clear();
                cfg.Remove(OptionsKey(folder));
                WriteCfg();
                SendOptions(own);
                f.DialogResult = DialogResult.Retry;   // opened again with the original values showing
            };
            body.Controls.Add(reset);
            f.Shown += delegate
            {
                Dress(f);
                SetWindowTheme(body.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
                refresh();
            };
            if (f.ShowDialog(this) != DialogResult.Retry) return;
        }
        BeginInvoke((Action)CustomisePaper);
    }

    // Wallpaper Engine writes a colour as three numbers from 0 to 1
    static Color WallpaperColour(object value)
    {
        string[] parts = Word(value).Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return Color.White;
        int[] c = new int[3];
        for (int i = 0; i < 3; i++) c[i] = (int)Math.Round(255 * Math.Max(0, Math.Min(1, Number(parts[i], 1))));
        return Color.FromArgb(c[0], c[1], c[2]);
    }
}
