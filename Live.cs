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

// Experimental: Wallpaper Engine draws a scene in its own window, which is placed over the web area
partial class Browser
{
    Timer liveTimer;
    IntPtr liveWindow;
    string liveFolder = "", liveFailed = "";
    DateTime liveAsked, liveSent, liveStarted;
    string liveExe = "", liveArgs = "";
    int liveTries;
    bool liveOffered, liveAsking;
    System.Drawing.Size liveSize;
    DateTime liveParked, liveShown, liveSwitched, liveMoved;
    Tab liveTab;

    readonly System.Collections.Generic.List<string> liveLog = new System.Collections.Generic.List<string>();
    string liveLast = "";

    void Note(string text)
    {
        if (text == liveLast) return;
        liveLast = text;
        liveLog.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + text);
        if (liveLog.Count > 30) liveLog.RemoveAt(0);
        try
        {
            string file = Path.Combine(Dir, "live.log");
            if (File.Exists(file) && new FileInfo(file).Length > 100000) File.Delete(file);
            File.AppendAllText(file, DateTime.Now.ToString("dd MMM HH:mm:ss") + "  " + text + Environment.NewLine);
        }
        catch (Exception) { }
    }

    bool liveAbsent;   // Wallpaper Engine was closed while a scene was in use
    DateTime liveLooked, liveReopenAt, liveLostSince;
    int liveLost;

    // Its window can vanish: it was closed, it crashed, or it reloaded. False means wait.
    bool LiveStillThere(string folder)
    {
        if (liveAbsent)
        {
            if ((DateTime.Now - liveLooked).TotalSeconds < 3) return true;
            liveLooked = DateTime.Now;
            if (Engine() == null) return true;
            liveAbsent = false;
            liveFailed = "";
            liveAsked = DateTime.MinValue;
            liveStarted = DateTime.Now;   // let it finish loading before the first command
            Note("Wallpaper Engine is back");
        }
        if (liveWindow != IntPtr.Zero && !Win.IsWindow(liveWindow))
        {
            liveWindow = IntPtr.Zero;
            liveAsked = liveParked = DateTime.MinValue;
            HideFront();
            frontKey = "";
            liveReopenAt = DateTime.Now.AddSeconds(3);   // give a closing program time to exit
        }
        if (liveReopenAt == DateTime.MinValue) return true;
        if (DateTime.Now < liveReopenAt) return false;
        liveReopenAt = DateTime.MinValue;
        if (Engine() == null) { LiveGone(); return true; }
        if ((DateTime.Now - liveLostSince).TotalSeconds > 60) { liveLost = 0; liveLostSince = DateTime.Now; }
        if (++liveLost > 3)
        {
            liveFailed = folder;
            Note("The scene window closed 4 times in a minute");
            Toast("This scene keeps closing, so Sill is showing the still picture.");
        }
        return true;
    }

    DateTime liveHeld;

    void LiveGone()
    {
        liveAbsent = true;
        liveLooked = DateTime.Now;
        liveAsked = DateTime.MinValue;
        Note("Wallpaper Engine was closed");
        Toast("Wallpaper Engine closed. The scene returns when you open it again.");
    }

    void StartLive()
    {
        if (liveTimer != null) { frontKey = ""; return; }
        liveTimer = new Timer();
        liveTimer.Interval = 200;
        liveTimer.Tick += delegate { LiveTick(); };
        liveTimer.Start();
        LocationChanged += delegate { if (front != null && front.Visible && current != null) front.Location = current.View.PointToScreen(Point.Empty); };
        // let go of the other program's window before ours is destroyed
        FormClosed += delegate { liveTimer.Dispose(); CloseLive(); };
    }

    void CloseLive()
    {
        IntPtr window = liveWindow != IntPtr.Zero ? liveWindow : FindLive();
        liveWindow = IntPtr.Zero;
        if (window == IntPtr.Zero) return;
        Win.ShowWindow(window, 0);
        Win.SetParent(window, IntPtr.Zero);
        Win.PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE
    }

    void LiveTick()
    {
        if (liveAsking) return;
        string folder = Get("wepaper");
        // nothing chosen and nothing open: nothing to do
        if (folder == "" && liveWindow == IntPtr.Zero && liveAsked == DateTime.MinValue) { liveTimer.Interval = 500; HideFront(); return; }
        if (!LiveStillThere(folder)) return;
        bool wanted = !On("calm") && WindowState != FormWindowState.Minimized && stage.Visible && split == null &&
            !findBar.Visible && !tabSearch.Visible && current != null && current.Page == null && Has(current) &&
            current.View.CoreWebView2.DocumentTitle == "New tab" && Directory.Exists(folder);
        Note(wanted ? "Home tab is ready for a live scene" : "Waiting: " +
                (On("calm") ? "reduce motion is on" : WindowState == FormWindowState.Minimized ? "window minimised" : !stage.Visible ? "web area hidden" : split != null ? "split view" :
                findBar.Visible || tabSearch.Visible ? "a search bar is open" : !Directory.Exists(folder) ? "no scene wallpaper chosen" : "not on a home tab"));
        liveTimer.Interval = wanted ? 200 : 500;
        // typing on the dashboard needs the page itself, so the scene waits out of sight
        if (wanted && editTab == current && liveWindow != IntPtr.Zero && folder == liveFolder) { ParkLive(); return; }
        if (wanted && folder != liveFolder)
        {
            liveAbsent = false;   // a newly picked scene may start Wallpaper Engine
            CloseLive();
            HideFront();
            Paper p = ReadPaper(folder);
            liveFolder = folder;
            liveAsked = DateTime.MinValue;
            if (p == null || p.Type != "scene") { liveFailed = folder; Note("Not a scene wallpaper: " + (p == null ? "unreadable " + paperError : p.Type)); }
        }
        // keep the scene ready for half a minute, so coming back to the tab is instant
        if (!wanted && liveWindow != IntPtr.Zero && folder == liveFolder)
        {
            if (liveParked == DateTime.MinValue) { liveParked = DateTime.Now; HideFront(); Win.ShowWindow(liveWindow, 0); }
            if ((DateTime.Now - liveParked).TotalSeconds < 30) return;
        }
        if (wanted && liveParked != DateTime.MinValue && liveWindow != IntPtr.Zero)
        {
            Win.ShowWindow(liveWindow, 8);   // show without taking the keyboard
            liveSize = System.Drawing.Size.Empty;
            liveShown = DateTime.Now;
        }
        if (wanted) liveParked = DateTime.MinValue;
        if (!wanted || folder == liveFailed || liveAbsent)
        {
            liveParked = DateTime.MinValue;
            HideFront();
            if (liveWindow != IntPtr.Zero || liveAsked != DateTime.MinValue) CloseLive();
            if (!wanted) { liveFailed = ""; liveFolder = ""; }
            // a window that turns up late is still closed for a few seconds
            if ((DateTime.Now - liveAsked).TotalSeconds > 15) liveAsked = DateTime.MinValue;
            return;
        }

        if (liveWindow == IntPtr.Zero)
        {
            if (liveAsked == DateTime.MinValue) { OpenLive(folder); return; }
            IntPtr found = FindLive();
            if (found == IntPtr.Zero)
            {
                if ((DateTime.Now - liveAsked).TotalSeconds > 30)
                {
                    liveFailed = folder;
                    Note("No window named " + LiveName() + " after 30 s. " + EngineWindows());
                    Process engine = Engine();
                    Toast(engine != null && Locked(engine) ?
                        "Wallpaper Engine is running as administrator. Close it and open it normally." :
                        "Wallpaper Engine did not open the scene.");
                }
                // a command sent while Wallpaper Engine is still loading is lost, so ask again
                else if ((DateTime.Now - liveSent).TotalSeconds > 8 && liveTries < 3)
                {
                    if (Engine() == null) LiveGone();   // closed while loading: do not relaunch it
                    else SendLive(folder);
                }
                return;
            }
            liveWindow = found;
            liveShown = DateTime.Now;
            Note("Window found, placing it in Sill");
            liveSize = System.Drawing.Size.Empty;
            Win.SetWindowLong(found, -16, 0x50000000);   // child and visible, no frame
            Win.SetParent(found, stage.Handle);
            // with remembered choices, the scene waits out of sight until it has them
            liveHeld = SavedOptions(folder).Count > 0 ? DateTime.Now.AddSeconds(1.8) : DateTime.MinValue;
            RestoreOptions(found, folder);
        }
        if (liveTab != current)
        {
            liveTab = current;
            liveSize = System.Drawing.Size.Empty;
            liveSwitched = DateTime.Now;
        }
        if (DateTime.Now < liveHeld)
        {
            // just past the edge of the page: still running, but not seen
            Win.SetWindowPos(liveWindow, IntPtr.Zero, stage.ClientSize.Width, 0, stage.ClientSize.Width, stage.ClientSize.Height, 0x0070);
            liveSize = System.Drawing.Size.Empty;
            return;
        }
        // Wallpaper Engine sometimes moves or resizes its window afterwards, so put it back
        Win.Area now;
        System.Drawing.Point home = stage.PointToScreen(System.Drawing.Point.Empty);
        bool moved = Win.GetWindowRect(liveWindow, out now) && (now.left != home.X || now.top != home.Y ||
            now.right - now.left != stage.ClientSize.Width || now.bottom - now.top != stage.ClientSize.Height);
        if (liveSize != stage.ClientSize || (moved && (DateTime.Now - liveMoved).TotalSeconds > 3))
        {
            liveMoved = DateTime.Now;
            liveSize = stage.ClientSize;
            // on top of the web view, without taking the keyboard
            Win.SetWindowPos(liveWindow, IntPtr.Zero, 0, 0, liveSize.Width, liveSize.Height, 0x0070);
        }
        ShowFront();
    }

    void ParkLive()
    {
        if (liveParked == DateTime.MinValue)
        {
            HideFront();
            frontSize = System.Drawing.Size.Empty;   // drawn afresh when the scene returns
            frontKey = "";
            Win.ShowWindow(liveWindow, 0);
        }
        liveParked = DateTime.Now;
    }
}
