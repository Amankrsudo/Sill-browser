using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Sill")]
[assembly: AssemblyProduct("Sill")]
[assembly: AssemblyDescription("A small, quiet browser")]
[assembly: AssemblyCompany("Sill")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

// Start-up safety: one running copy, and errors go to a log instead of a crash dialog.
static class Launch
{
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);

    static Mutex mutex;
    static DateTime warned;

    // links: what Sill was asked to open; a running copy takes them over
    public static bool Start(System.Collections.Generic.List<string> links)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log(e.Exception); };

        bool first;
        mutex = new Mutex(true, "SillBrowser", out first);
        if (first) { LagLog.Start(); return true; }
        // the other copy may still be starting or closing, so keep trying for a few seconds
        for (int tries = 0; links.Count > 0 && tries < 25; tries++)
        {
            while (links.Count > 0 && HandOver.Send(links[0])) links.RemoveAt(0);
            if (links.Count == 0) return false;
            try { if (mutex.WaitOne(200)) { LagLog.Start(); return true; } }
            catch (AbandonedMutexException) { LagLog.Start(); return true; }
        }
        // A restart (new profile, engine crash) begins before the old copy has finished closing.
        try { if (mutex.WaitOne(4000)) { LagLog.Start(); return true; } }
        catch (AbandonedMutexException) { LagLog.Start(); return true; }
        Process me = Process.GetCurrentProcess();
        foreach (Process other in Process.GetProcessesByName(me.ProcessName))
        {
            if (other.Id == me.Id || other.MainWindowHandle == IntPtr.Zero) continue;
            if (IsIconic(other.MainWindowHandle)) ShowWindow(other.MainWindowHandle, 9);
            SetForegroundWindow(other.MainWindowHandle);
            break;
        }
        return false;
    }

    static void Log(Exception error)
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sill");
        string file = Path.Combine(folder, "errors.log");
        try
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(file) && new FileInfo(file).Length > 500000) File.Delete(file);
            File.AppendAllText(file, DateTime.Now + "  " + error + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception) { }
        // E_ABORT is only a web view closed while loading, so stay quiet about it.
        COMException com = error as COMException;
        if (com != null && com.ErrorCode == unchecked((int)0x80004004)) return;
        if ((DateTime.Now - warned).TotalMinutes < 1) return;
        warned = DateTime.Now;
        MessageBox.Show("Something went wrong, but Sill is still running.\n\nDetails were saved to:\n" + file, "Sill");
    }
}

// Writes a line whenever the interface freezes, with the last thing you did. No web addresses.
static class LagLog
{
    public static bool Enabled = true;
    static string last = "starting Sill";
    static DateTime when = DateTime.Now;
    static readonly Stopwatch gap = new Stopwatch();

    public static void Note(string action) { last = action; when = DateTime.Now; }

    public static void Start()
    {
        System.Windows.Forms.Timer beat = new System.Windows.Forms.Timer();
        beat.Interval = 50;
        beat.Tick += delegate
        {
            long ms = gap.ElapsedMilliseconds;
            gap.Reset();
            gap.Start();
            if (!Enabled || ms < 150 || ms > 10000) return;   // over 10 s is the laptop sleeping
            try
            {
                string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sill", "lag.log");
                if (File.Exists(file) && new FileInfo(file).Length > 300000) File.Delete(file);
                File.AppendAllText(file, string.Format("{0:dd MMM HH:mm:ss}  froze {1} ms, {2:0.0} s after {3}{4}",
                    DateTime.Now, ms, (DateTime.Now - when).TotalSeconds, last, Environment.NewLine));
            }
            catch (Exception) { }
        };
        beat.Start();
    }
}
