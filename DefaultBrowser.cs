using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// Opening links that come from outside Sill, and offering Sill to Windows as a browser
partial class Browser
{
    readonly List<string> waiting = new List<string>();   // links that arrived before the tabs were ready
    bool takesLinks;

    // The address to open for one command-line argument, or "" for anything Sill will not open.
    // Only web addresses and local .htm and .html files: never script, data or Sill's own pages.
    static string OutsideUrl(string text)
    {
        if (text == null || text.Length == 0 || text.Length > 32000) return "";
        try
        {
            Uri u;
            if (!Uri.TryCreate(text, UriKind.Absolute, out u))
            {
                if (!File.Exists(text)) return "";
                u = new Uri(Path.GetFullPath(text));
            }
            if (u.Scheme == "http" || u.Scheme == "https") return u.AbsoluteUri;
            if (!u.IsFile || u.IsUnc || !File.Exists(u.LocalPath)) return "";
            string kind = Path.GetExtension(u.LocalPath).ToLower();
            return kind == ".htm" || kind == ".html" ? u.AbsoluteUri : "";
        }
        catch (Exception) { return ""; }
    }

    static List<string> LinksFrom(string[] args)
    {
        List<string> links = new List<string>();
        foreach (string arg in args) { string url = OutsideUrl(arg); if (url != "") links.Add(url); }
        return links;
    }

    // called once the saved tabs are back
    void OpenWaiting()
    {
        takesLinks = true;
        foreach (string url in waiting) Open(url);
        waiting.Clear();
    }

    // a second copy of Sill hands its link over to this window
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == HandOver.Message && !secret && detached == null && !leaving)
        {
            string url = OutsideUrl(HandOver.Read(m.LParam));
            if (url != "")
            {
                m.Result = (IntPtr)1;
                if (WindowState == FormWindowState.Minimized) HandOver.ShowWindow(Handle, 9);
                BeginInvoke((Action)delegate { if (takesLinks) Open(url); else waiting.Add(url); });
                return;
            }
        }
        base.WndProc(ref m);
    }

    // Application.Restart would pass the old link again, so start without it
    static void Relaunch()
    {
        if (Environment.GetCommandLineArgs().Length < 2) { Application.Restart(); return; }
        Application.Exit();
        Process.Start(Application.ExecutablePath);
    }

    // ---- offering Sill to Windows ----

    const string Client = @"Software\Clients\StartMenuInternet\Sill";

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int what, uint flags, IntPtr a, IntPtr b);

    static void Put(string key, string name, string value)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue(name, value);
    }

    // for this user only, so no administrator rights are needed
    static void RegisterBrowser()
    {
        string exe = Application.ExecutablePath, icon = exe + ",0", open = "\"" + exe + "\" \"%1\"";
        foreach (string[] kind in new string[][] { new string[] { "SillURL", "Sill address" }, new string[] { "SillHTML", "Sill page" } })
        {
            string key = @"Software\Classes\" + kind[0];
            Put(key, "", kind[1]);
            Put(key + @"\DefaultIcon", "", icon);
            Put(key + @"\shell\open\command", "", open);
        }
        Put(@"Software\Classes\SillURL", "URL Protocol", "");
        Put(Client, "", "Sill");
        Put(Client + @"\DefaultIcon", "", icon);
        Put(Client + @"\shell\open\command", "", "\"" + exe + "\"");
        string can = Client + @"\Capabilities";
        Put(can, "ApplicationName", "Sill");
        Put(can, "ApplicationDescription", "A small, quiet browser");
        Put(can, "ApplicationIcon", icon);
        Put(can + @"\URLAssociations", "http", "SillURL");
        Put(can + @"\URLAssociations", "https", "SillURL");
        Put(can + @"\FileAssociations", ".htm", "SillHTML");
        Put(can + @"\FileAssociations", ".html", "SillHTML");
        Put(can + @"\StartMenu", "StartMenuInternet", "Sill");
        Put(@"Software\RegisteredApplications", "Sill", can);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // tell Windows the list changed
    }

    static void UnregisterBrowser()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
                if (k != null) k.DeleteValue("Sill", false);
            foreach (string key in new string[] { Client, @"Software\Classes\SillURL", @"Software\Classes\SillHTML" })
                Registry.CurrentUser.DeleteSubKeyTree(key, false);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception) { }
    }

    // the program Windows has on record for Sill, or null when it was never offered
    static string RegisteredCommand()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\" + Client + @"\shell\open\command", "", null) as string; }
        catch (Exception) { return null; }
    }

    // if the folder Sill was offered from is gone, point Windows at this copy
    static void KeepRegistration()
    {
        string command = RegisteredCommand();
        if (command == null || File.Exists(command.Trim('"'))) return;
        try { RegisterBrowser(); } catch (Exception) { }
    }

    static bool IsDefaultBrowser()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice",
                "ProgId", null) as string == "SillURL";
        }
        catch (Exception) { return false; }
    }

    // Windows lets only the person pick the default, so take them to the right page
    void MakeDefault()
    {
        try
        {
            RegisterBrowser();
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=Sill") { UseShellExecute = true });
            Toast("In the Windows page that opens, set Sill as your default.");
        }
        catch (Exception ex) { Toast("Could not open Windows settings: " + ex.Message); }
    }
}

// Passes a link from a second copy of Sill to the window that is already open
static class HandOver
{
    public const int Message = 0x004A;   // WM_COPYDATA
    static readonly IntPtr Mark = (IntPtr)0x53494C4C;

    [StructLayout(LayoutKind.Sequential)] struct Parcel { public IntPtr mark; public int bytes; public IntPtr data; }
    delegate bool Seen(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Seen seen, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr a, ref Parcel b, uint flags, uint wait, out IntPtr result);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int show);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    public static string Read(IntPtr data)
    {
        Parcel p = (Parcel)Marshal.PtrToStructure(data, typeof(Parcel));
        if (p.mark != Mark || p.data == IntPtr.Zero || p.bytes <= 0 || p.bytes > 65536) return "";
        return Marshal.PtrToStringUni(p.data, p.bytes / 2);
    }

    // true when a running Sill took the link
    public static bool Send(string url)
    {
        List<uint> others = new List<uint>();
        Process me = Process.GetCurrentProcess();
        foreach (Process p in Process.GetProcessesByName(me.ProcessName))
            if (p.Id != me.Id && p.SessionId == me.SessionId) others.Add((uint)p.Id);
        if (others.Count == 0) return false;
        bool taken = false;
        IntPtr text = Marshal.StringToHGlobalUni(url);
        try
        {
            EnumWindows(delegate(IntPtr window, IntPtr data)
            {
                uint owner;
                GetWindowThreadProcessId(window, out owner);
                if (!others.Contains(owner)) return true;
                Parcel parcel = new Parcel();
                parcel.mark = Mark;
                parcel.bytes = url.Length * 2;
                parcel.data = text;
                IntPtr result;
                if (SendMessageTimeout(window, Message, IntPtr.Zero, ref parcel, 2, 2000, out result) != IntPtr.Zero && result == (IntPtr)1)
                {
                    SetForegroundWindow(window);
                    taken = true;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
        }
        finally { Marshal.FreeHGlobal(text); }
        return taken;
    }
}
