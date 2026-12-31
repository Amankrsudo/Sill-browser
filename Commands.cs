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

partial class Browser
{
    void Command(string name)
    {
        if (name == "settings") ShowSettings();
        else if (name == "split") Split();
        else if (name == "read") Reader();
        else if (name == "capture") Capture();
        else if (name == "translate") Translate();
        else if (name == "private") new Browser(true).Show();
        else if (name == "import") Import();
        else Tell("Commands", ">settings  >split  >read  >capture  >translate  >private  >import");
    }

    void BasicShortcut(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F11)
        {
            BeginInvoke((Action)delegate { SetFull(!full); });
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (!e.Control)
        {
            if (e.KeyCode == Keys.Escape && (findBar.Visible || tabSearch.Visible)) { CloseFind(); CloseTabSearch(); if (Ready()) current.View.Focus(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.F5 && Ready()) { ReloadPage(); e.Handled = true; e.SuppressKeyPress = true; }
            return;
        }
        if (current == null) return;
        if (e.Shift && e.KeyCode == Keys.E) Reader();
        else if (e.Shift && e.KeyCode == Keys.S) BeginInvoke((Action)Capture);
        else if (e.KeyCode == Keys.Oem5) BeginInvoke((Action)Split);
        else if (e.Shift && e.KeyCode == Keys.M) BeginInvoke((Action)ToggleRail);
        else if (e.KeyCode == Keys.M) Mute();
        else if (e.Shift && e.KeyCode == Keys.T) Reopen();
        else if (e.Shift && e.KeyCode == Keys.N) BeginInvoke((Action)delegate { new Browser(true).Show(); });
        else if (e.Shift && e.KeyCode == Keys.D) BeginInvoke((Action)Bookmark);
        else if (e.Shift && e.KeyCode == Keys.O) OpenPage("bookmarks");
        else if (e.KeyCode == Keys.T) Open(null);
        else if (e.KeyCode == Keys.Oemcomma) BeginInvoke((Action)ShowSettings);
        else if (e.Shift && e.KeyCode == Keys.W) Close();
        else if (e.KeyCode == Keys.W) { Tab t = current; BeginInvoke((Action)delegate { Shut(t); }); }
        else if (e.KeyCode == Keys.L) { address.Focus(); address.SelectAll(); }
        else if (e.KeyCode == Keys.S) side.Visible = !side.Visible;
        else if (e.KeyCode == Keys.B) ToggleBlocker();
        else if (e.KeyCode == Keys.F) BeginInvoke((Action)OpenFind);
        else if (e.KeyCode == Keys.R) ReloadPage();
        else if (e.KeyCode == Keys.H) OpenPage("history");
        else if (e.KeyCode == Keys.P) BeginInvoke((Action)OpenTabSearch);
        else if (e.KeyCode == Keys.D0) Zoom(0);
        else if (e.KeyCode == Keys.Oemplus) Zoom(1);
        else if (e.KeyCode == Keys.OemMinus) Zoom(-1);
        else if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D9) Pick(e.KeyCode - Keys.D1 + 1);
        else if (e.KeyCode == Keys.J) OpenPage("downloads");
        else if (e.KeyCode == Keys.D && current.Url != null)
        {
            if (!pins.Remove(current.Url)) pins.Add(current.Url);
            current.Row.Pinned = pins.Contains(current.Url);
            Relist();
        }
        else if (e.KeyCode == Keys.Tab && tabs.Count > 0)
        {
            List<Tab> mine = tabs.FindAll(delegate(Tab x) { return x.Space == space; });
            int at = Math.Max(0, mine.IndexOf(current));
            Show(mine[(at + (e.Shift ? mine.Count - 1 : 1)) % mine.Count]);
        }
        else return;
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    void Pick(int number)
    {
        List<Tab> mine = tabs.FindAll(delegate(Tab x) { return x.Space == space; });
        if (number >= 1 && number <= mine.Count) Show(mine[number - 1]);
    }
}
