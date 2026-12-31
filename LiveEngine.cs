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

// Finding, starting and talking to the Wallpaper Engine program
partial class Browser
{
    // The Wallpaper Engine that is open now, or null. The oldest one is the app itself:
    // newer ones are short-lived copies that only pass a command on to it.
    static Process Engine()
    {
        int session = Process.GetCurrentProcess().SessionId;
        Process found = null;
        DateTime oldest = DateTime.MaxValue;
        foreach (string name in new string[] { "wallpaper64", "wallpaper32" })
            foreach (Process p in Process.GetProcessesByName(name))
            {
                if (p.SessionId != session) continue;
                DateTime began;
                try { began = p.StartTime; }
                catch (Exception) { began = DateTime.MinValue; }
                if (began < oldest) { oldest = began; found = p; }
            }
        return found;
    }

    // Windows refuses this for a program running as administrator when we are not
    static bool Locked(Process p)
    {
        try { return p.Handle == IntPtr.Zero; }
        catch (Exception) { return true; }
    }

    // every Wallpaper Engine program and window, hidden and unnamed ones too
    static string EngineWindows()
    {
        var names = new System.Collections.Generic.Dictionary<int, string>();
        string list = "Wallpaper Engine programs:";
        foreach (Process p in Process.GetProcesses())
            if (p.ProcessName.IndexOf("wallpaper", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                names[p.Id] = p.ProcessName;
                list += "\r\n  " + p.ProcessName + (Locked(p) ? "  (Sill has no access)" : "");
            }
        if (names.Count == 0) return "Wallpaper Engine is not running.";
        list += "\r\nTheir windows:";
        int shown = 0;
        Win.EnumWindows(delegate(IntPtr window, IntPtr data)
        {
            uint id;
            Win.GetWindowThreadProcessId(window, out id);
            if (!names.ContainsKey((int)id)) return true;
            var title = new System.Text.StringBuilder(200);
            Win.GetWindowText(window, title, 200);
            var kind = new System.Text.StringBuilder(100);
            Win.GetClassName(window, kind, 100);
            list += "\r\n  " + names[(int)id] + ": \"" + title + "\"  [" + kind + (Win.IsWindowVisible(window) ? "]" : ", hidden]");
            return ++shown < 20;
        }, IntPtr.Zero);
        return list;
    }

    void LiveReport()
    {
        string text = string.Join("\r\n", liveLog.ToArray()) + "\r\n\r\n" + EngineWindows();
        Tell("Live scene report", text);
    }

    string LiveName() { return "Sill scene " + Handle.ToInt64(); }

    // any window whose title holds our name, visible or not
    IntPtr FindLive()
    {
        IntPtr found = IntPtr.Zero;
        string name = LiveName();
        Win.EnumWindows(delegate(IntPtr window, IntPtr data)
        {
            var title = new System.Text.StringBuilder(200);
            Win.GetWindowText(window, title, 200);
            if (!title.ToString().Contains(name)) return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    void OpenLive(string folder)
    {
        try
        {
            // ...\steamapps\workshop\content\431960\<id>  ->  ...\steamapps\common\wallpaper_engine
            DirectoryInfo steamapps = new DirectoryInfo(folder).Parent.Parent.Parent.Parent;
            string home = Path.Combine(steamapps.FullName, @"common\wallpaper_engine");
            Process engine = Engine();
            double since = (DateTime.Now - liveStarted).TotalSeconds;
            if (engine == null)
            {
                if (liveStarted != DateTime.MinValue)
                {
                    if (since < 30) return;   // still starting
                    // it was started once already; if it has been closed since, leave it closed
                    liveFailed = folder;
                    Note("Wallpaper Engine is not running");
                    Toast("Open Wallpaper Engine, then come back to this tab.");
                    return;
                }
                string start = Path.Combine(home, Environment.Is64BitOperatingSystem ? "wallpaper64.exe" : "wallpaper32.exe");
                if (!File.Exists(start)) { Note("No program at " + start); liveFailed = folder; Toast("Wallpaper Engine was not found."); return; }
                Note("Wallpaper Engine was not running, starting " + start);
                StartEngine(start);
                return;
            }
            if (since < 8) return;   // give it time to load before the first command
            liveExe = Path.Combine(home, engine.ProcessName.ToLowerInvariant() + ".exe");
            if (!File.Exists(liveExe)) { Note("No program at " + liveExe); liveFailed = folder; Toast("Wallpaper Engine was not found."); return; }
            if (Locked(engine))
            {
                Note(engine.ProcessName + " seems to be running as administrator");
                if (!liveOffered) { RestartEngine(engine, liveExe, folder); return; }
            }
            System.Drawing.Point at = stage.PointToScreen(System.Drawing.Point.Empty);
            liveArgs = "-control openWallpaper -file \"" + Path.Combine(folder, "project.json") + "\" -playInWindow \"" + LiveName() +
                "\" -borderless -width " + stage.ClientSize.Width + " -height " + stage.ClientSize.Height + " -x " + at.X + " -y " + at.Y;
            liveAsked = DateTime.Now;
            liveTries = 0;
            SendLive(folder);
        }
        catch (Exception ex) { Note("Error: " + ex.Message); liveFailed = folder; Toast("Could not start Wallpaper Engine: " + ex.Message); }
    }

    // Start it as an ordinary program, even if it is set to "Run as administrator"
    void StartEngine(string exe)
    {
        liveStarted = DateTime.Now;
        string before = Environment.GetEnvironmentVariable("__COMPAT_LAYER");
        Environment.SetEnvironmentVariable("__COMPAT_LAYER", "RunAsInvoker");
        try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); }
        finally { Environment.SetEnvironmentVariable("__COMPAT_LAYER", before); }
    }

    // Sill cannot control an administrator copy, so offer to swap it for a normal one (asked once)
    void RestartEngine(Process engine, string exe, string folder)
    {
        liveOffered = liveAsking = true;
        try
        {
            if (!Say("Live scenes", "Wallpaper Engine is running as administrator, so live scenes cannot use it.\n\n" +
                "Restart Wallpaper Engine normally? Windows will ask for permission to close it.", "Restart", "Not now"))
            {
                liveFailed = folder;
                Note("Restart declined");
                return;
            }
            var close = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/f /pid " + engine.Id);
            close.Verb = "runas";
            close.UseShellExecute = true;
            close.WindowStyle = ProcessWindowStyle.Hidden;
            using (Process killer = Process.Start(close)) killer.WaitForExit(10000);
            for (int i = 0; i < 50 && StillOpen(engine.Id); i++) System.Threading.Thread.Sleep(100);
            if (StillOpen(engine.Id)) throw new InvalidOperationException("it did not close");
            Note("Closed it, starting it again normally");
            StartEngine(exe);
        }
        catch (Exception ex)
        {
            liveFailed = folder;
            Note("Restart failed: " + ex.Message);
            Toast("Wallpaper Engine was not restarted.");
        }
        finally { liveAsking = false; }
    }

    static bool StillOpen(int id)
    {
        foreach (Process p in Process.GetProcesses())
            if (p.Id == id) return true;
        return false;
    }

    void SendLive(string folder)
    {
        liveSent = DateTime.Now;
        liveTries++;
        try
        {
            Note("Try " + liveTries + ": \"" + liveExe + "\" " + liveArgs);
            Process.Start(new ProcessStartInfo(liveExe, liveArgs) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(liveExe) });
        }
        catch (Exception ex) { Note("Error: " + ex.Message); liveFailed = folder; Toast("Could not start Wallpaper Engine: " + ex.Message); }
    }
}
