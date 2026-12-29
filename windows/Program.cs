using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Threading;

static class Program
{
    public static readonly string Exe = Process.GetCurrentProcess().MainModule.FileName;
    const string Id = @"Local\CatCursor.App";
    static Tray tray;

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        string After(string flag) { int i = Array.IndexOf(args, flag); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (After("--guard") is string pid) return Guard(int.Parse(pid));
        bool testing = args.Any(a => a.EndsWith("test") || a == "--sheet" || a == "--heroes" || a == "--icon");
        try
        {
            if (After("--sheet") is string sheet) { Still.Sheet(sheet); Toys.Sheet(Path.ChangeExtension(sheet, null) + "-toys.png"); Still.Rodents(Path.ChangeExtension(sheet, null) + "-rodents.png"); return 0; }
            if (After("--heroes") is string heroes) { Still.Heroes(heroes); return 0; }
            if (After("--icon") is string icon) { Still.Ico(Style.Builtins[0], icon); return 0; }
            if (After("--logictest") is string log) return SelfTest.Logic(log) ? 0 : 1;
            if (After("--colourtest") is string colours) return ColourPickerTests.Run(colours) ? 0 : 1;
            if (After("--screentest") is string shots) return SelfTest.Screen(shots) ? 0 : 1;
            if (After("--studiotest") is string win) return SelfTest.StudioTest(win) ? 0 : 1;
            return Run(args);
        }
        catch (Exception e)
        {
            SystemPointer.Restore();
            if (testing) { File.AppendAllText(Path.Combine(Path.GetTempPath(), "catcursor-error.txt"), e + "\n"); return 3; }
            Oops(e); return 2;
        }
    }

    static int Run(string[] args)
    {
        using (var one = new Mutex(true, Id, out bool first)) using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".Show"))
        {
            if (!first) { show.Set(); return 0; }       // already running: just open its window
            AppDomain.CurrentDomain.UnhandledException += (o, e) => SystemPointer.Restore(true);
            AppDomain.CurrentDomain.ProcessExit += (o, e) => SystemPointer.Restore();
            int pid = Process.GetCurrentProcess().Id;
            SystemPointer.VisibilityGuard = new EventWaitHandle(false, EventResetMode.ManualReset, Id + ".Hidden." + pid);
            Process.Start(new ProcessStartInfo(Exe, "--guard " + pid) { UseShellExecute = true });
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            var model = new Model(); var overlay = new Overlay(model); tray = new Tray(model, overlay, app);
            model.Toggled += () => { if (model.set.enabled) overlay.Start(); else overlay.Stop(); };
            if (model.set.enabled) overlay.Start();
            if (!args.Contains("--background")) tray.OpenStudio();
            app.SessionEnding += (o, e) => { overlay.Stop(); model.Save(); };
            var wait = ThreadPool.RegisterWaitForSingleObject(show, (o, t) => app.Dispatcher.BeginInvoke(new Action(tray.OpenStudio)), null, -1, false);
            app.Run();
            wait.Unregister(null); overlay.Stop(); model.Save(); tray.Dispose(); return 0;
        }
    }

    /// A second, sleeping copy of the app that gives the arrow back if the first one is killed.
    static int Guard(int pid)
    {
        using (var hidden = new EventWaitHandle(false, EventResetMode.ManualReset, Id + ".Hidden." + pid))
        {
            try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(); } catch (ArgumentException) { }
            Thread.Sleep(150);
            if (Mutex.TryOpenExisting(Id, out var again)) { again.Dispose(); return 0; }
            if (hidden.WaitOne(0)) SystemPointer.RecoverVisibility();
            SystemPointer.Restore(true);
        }
        return 0;
    }

    static int told;
    public static void Oops(Exception e)
    {
        try { File.AppendAllText(Path.Combine(Store.Folder, "errors.txt"), DateTime.Now + " " + e + "\n\n"); } catch (IOException) { }
        if (Interlocked.Exchange(ref told, 1) == 0 && Environment.GetEnvironmentVariable("CATCURSOR_DIR") == null)
            MessageBox.Show(Lang.L("error.stopped", "reason", e.Message) + "\n\n" + Lang.L("error.details", "file", Path.Combine(Store.Folder, "errors.txt")), "Cat Cursor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}

/// The icon in the corner of the taskbar, its menu, and the shortcut.
sealed class Tray : NativeWindow, IDisposable
{
    readonly Model model; readonly Overlay overlay; readonly System.Windows.Application app; readonly NotifyIcon icon; Studio studio; string drawn; IntPtr handle;

    readonly bool spotifyHotKey;

    public Tray(Model m, Overlay o, System.Windows.Application a)
    {
        model = m; overlay = o; app = a; CreateHandle(new CreateParams());
        Native.RegisterHotKey(Handle, 1, 0x4000 | 1 | 2 | 4, 'C');       // Ctrl + Alt + Shift + C
        spotifyHotKey = Native.RegisterHotKey(Handle, 2, 0x4000 | 4, (int)Keys.CapsLock);       // Shift + Caps Lock
        var menu = new ContextMenuStrip();
        TrayMenu.Style(menu, model);
        icon = new NotifyIcon { Text = "Cat Cursor", ContextMenuStrip = menu };
        icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenStudio(); };
        menu.Opening += (s, e) => { TrayMenu.Style(menu, model); Fill(menu.Items); e.Cancel = false; };
        Fill(menu.Items); Draw(); icon.Visible = true; model.Changed += Draw;
        if (model.set.autoUpdate && Environment.GetEnvironmentVariable("CATCURSOR_DIR") == null)
        {
            var delay = new System.Windows.Forms.Timer { Interval = 4000 };
            delay.Tick += (s, e) => { delay.Stop(); delay.Dispose(); Updater.CheckInBackground(true, null, () => app.Dispatcher.BeginInvoke((Action)app.Shutdown)); };
            delay.Start();
        }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312)
        {
            if ((int)m.WParam == 2) ToggleSpotify();
            else model.Toggle(!model.set.enabled);
        }
        base.WndProc(ref m);
    }
    void ToggleSpotify()
    {
        model.set.spotify = !model.set.spotify;
        model.SaveSoon();
        icon.ShowBalloonTip(1200, "Cat Cursor", model.set.spotify ? "Spotify reactions ON" : "Spotify reactions OFF", ToolTipIcon.Info);
    }

    /// The icon follows the chosen style.
    void Draw()
    {
        var s = model.Current; if (drawn == s.Key) return; drawn = s.Key;
        using (var b = Still.Head(s, Math.Max(16, SystemInformation.SmallIconSize.Width))) { var h = b.GetHicon(); icon.Icon = Icon.FromHandle(h); if (handle != IntPtr.Zero) Native.DestroyIcon(handle); handle = h; }
    }
    readonly List<Image> menuImages = new List<Image>();
    void ClearMenu(ToolStripItemCollection l)
    {
        foreach (ToolStripItem item in l)
            if (item is ToolStripMenuItem mi)
            {
                if (mi.DropDown?.Renderer is CatMenuRenderer r) r.Detach();
                foreach (ToolStripItem sub in mi.DropDownItems)
                    if (sub is ToolStripControlHost host) host.Control?.Dispose();
                if (mi.HasDropDownItems) mi.DropDown?.Dispose();
            }
        l.Clear();
        foreach (var img in menuImages) img.Dispose();
        menuImages.Clear();
    }
    Image Keep(Image img) { menuImages.Add(img); return img; }
    void Fill(ToolStripItemCollection l)
    {
        ToolStripMenuItem Add(string t, Action a, bool on = false, string keys = null, bool ok = true, Image img = null)
        {
            var item = new ToolStripMenuItem(t, img, (s, e) => a()) { Checked = on, ShortcutKeyDisplayString = keys, Enabled = ok };
            TrayMenu.Pad(item);
            l.Add(item);
            return item;
        }
        ClearMenu(l);
        Add(Lang.L(model.set.enabled ? "menu.off" : "menu.on"), () => model.Toggle(!model.set.enabled), false, "Ctrl+Alt+Shift+C", img: Keep(TrayMenu.PowerDot(model.set.enabled, model, 20)));
        l.Add(new ToolStripSeparator { Margin = new Padding(0, 3, 0, 3) });
        l.Add(TrayMenu.CreateStyleMenu(model, icon.ContextMenuStrip, img => menuImages.Add(img)));
        var sizes = SizeMenu(model);
        sizes.Image = Keep(TrayMenu.SizeIcon(model, 20));
        TrayMenu.Pad(sizes, true);
        l.Add(sizes);
        Add(Lang.L(overlay.HasYarn ? "menu.yarnAway" : "menu.yarnThrow"), overlay.ToggleYarn, ok: model.set.enabled, img: Keep(TrayMenu.YarnIcon(model, 20)));
        Add(Lang.L("menu.sounds"), () => { model.set.sounds = !model.set.sounds; model.SaveSoon(); model.PreviewSound(); }, model.set.sounds);
        l.Add(new ToolStripSeparator { Margin = new Padding(0, 3, 0, 3) });
        Add(Lang.L("menu.customize"), OpenStudio, img: Keep(TrayMenu.SlidersIcon(model, 20)));
        Add("Check for updates…", () => Updater.CheckInBackground(false, null, () => app.Dispatcher.BeginInvoke((Action)app.Shutdown)), img: Keep(TrayMenu.UpdateIcon(model, 20)));
        Add(Lang.L("menu.quit"), app.Shutdown, img: Keep(TrayMenu.QuitIcon(model, 20)));
    }
    /// Nothing is ticked when the slider was set to something else.
    public static ToolStripMenuItem SizeMenu(Model model)
    {
        var sizes = new ToolStripMenuItem(Lang.L("cursor.size"));
        TrayMenu.Style((ToolStripDropDownMenu)sizes.DropDown, model, 20);
        foreach (var (name, size) in Model.Sizes)
        {
            var pick = new ToolStripMenuItem(Lang.L("size." + name), null, (o, e) => model.Resize(size)) { Checked = Math.Abs(model.set.size - size) < 0.5 };
            TrayMenu.Pad(pick);
            sizes.DropDownItems.Add(pick);
        }
        return sizes;
    }
    public void OpenStudio()
    {
        if (studio == null) { studio = new Studio(model); studio.Closed += (o, e) => studio = null; System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(studio); }
        if (studio.WindowState == System.Windows.WindowState.Minimized) studio.WindowState = System.Windows.WindowState.Normal;
        studio.Show(); studio.Activate();
    }
    public void Dispose() { Native.UnregisterHotKey(Handle, 1); icon.Visible = false; if (icon.ContextMenuStrip != null) ClearMenu(icon.ContextMenuStrip.Items); icon.Dispose(); if (handle != IntPtr.Zero) Native.DestroyIcon(handle); DestroyHandle(); }
}
