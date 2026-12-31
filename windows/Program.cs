using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

static class Program
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Typewriter");

    [STAThread]
    static void Main()
    {
        // One window at a time: two would overwrite each other's draft.
        using (var mutex = new Mutex(true, @"Local\TypewriterApp", out bool first))
        {
            if (!first) { ShowRunningWindow(); return; }
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                var data = Resource(new AssemblyName(args.Name).Name + ".dll");
                return data == null ? null : Assembly.Load(data);
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Run();
        }
    }

    // Kept apart from Main so WebView2 is only looked for once AssemblyResolve is in place.
    static void Run() => Application.Run(new Window());

    public static byte[] Resource(string name)
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            if (stream == null) return null;
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    static void ShowRunningWindow()
    {
        var me = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var other in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
        {
            if (other.Id == me.Id || other.MainWindowHandle == IntPtr.Zero) continue;
            if (IsIconic(other.MainWindowHandle)) ShowWindow(other.MainWindowHandle, 9);
            SetForegroundWindow(other.MainWindowHandle);
        }
    }
}

class Window : Form
{
    const string Origin = "https://typewriter.example/";
    const string Filter = "Word document (*.docx)|*.docx|Plain text (*.txt)|*.txt";
    readonly WebView2 view = new WebView2 { Dock = DockStyle.Fill };
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    readonly string placement = Path.Combine(Program.Folder, "window.txt");
    static readonly string Try = Environment.GetEnvironmentVariable("TW_TRY") ?? "";
    bool ready, quitting;
    FormWindowState before;

    public Window()
    {
        Text = "Typewriter";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = view.DefaultBackgroundColor = Color.FromArgb(58, 42, 22);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(480, 360);
        RestorePlacement();
        Controls.Add(view);
        Load += async (sender, args) =>
        {
            try { await Start(); }
            catch (WebView2RuntimeNotFoundException)
            {
                MessageBox.Show("Typewriter needs Microsoft Edge WebView2, which is missing from this computer. It is a free download from Microsoft: search for \"WebView2 Runtime\".", Text);
                quitting = true; Close();
            }
            catch (Exception error)
            {
                MessageBox.Show("Typewriter could not start.\n\n" + error.Message, Text);
                quitting = true; Close();
            }
        };
        FormClosing += OnClosing;
        var t = Try;
        if (t.Contains("hide")) Resize += (o, e) => { var show = WindowState != FormWindowState.Minimized; if (view.Visible != show) view.Visible = show; };
        if (t.Contains("keep"))
        {
            view.Dock = DockStyle.None;
            Action fit = () => { if (WindowState != FormWindowState.Minimized && ClientSize.Width > 0) view.Bounds = ClientRectangle; };
            Layout += (o, e) => fit();
        }
        if (t.Contains("nudge")) Resize += (o, e) => { if (ready && WindowState != FormWindowState.Minimized) BeginInvoke(new Action(() => { var d = view.Dock; view.Dock = DockStyle.None; view.Width -= 1; view.Width += 1; view.Dock = d; })); };
        if (t.Contains("focus")) Activated += (o, e) => { if (ready) view.Focus(); };
    }

    async System.Threading.Tasks.Task Start()
    {
        var app = Path.Combine(Program.Folder, "app");
        Directory.CreateDirectory(app);
        foreach (var name in new[] { "index.html", "WebView2Loader.dll" }) File.WriteAllBytes(Path.Combine(app, name), Program.Resource(name));
        CoreWebView2Environment.SetLoaderDllFolderPath(app);
        await view.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, Path.Combine(Program.Folder, "data"), new CoreWebView2EnvironmentOptions(Try.Contains("occl") ? "--disable-features=CalculateNativeWinOcclusion" : Try.Contains("nogpu") ? "--disable-gpu" : null)));

        var core = view.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;   // no reload or browser search; the page handles its own keys
        core.Settings.IsZoomControlEnabled = false;
        core.ContextMenuRequested += (sender, args) =>
        {
            // Keep spelling suggestions and cut, copy, paste; drop what belongs to a web browser.
            var unwanted = new HashSet<string> { "back", "forward", "reload", "saveAs", "print", "share", "webCapture", "webSelect", "inspectElement", "createQrCode" };
            for (var i = args.MenuItems.Count - 1; i >= 0; i--) if (unwanted.Contains(args.MenuItems[i].Name)) args.MenuItems.RemoveAt(i);
        };
        core.SetVirtualHostNameToFolderMapping("typewriter.example", app, CoreWebView2HostResourceAccessKind.Deny);
        // Only the app's own page may run here, because it can write files.
        core.NavigationStarting += (sender, args) => args.Cancel = !args.Uri.StartsWith(Origin, StringComparison.Ordinal);
        core.NewWindowRequested += (sender, args) => args.Handled = true;
        core.ProcessFailed += (sender, args) => { if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) core.Reload(); };
        core.ContainsFullScreenElementChanged += (sender, args) => FullScreen(core.ContainsFullScreenElement);
        core.WebMessageReceived += (sender, args) =>
        {
            if (!args.Source.StartsWith(Origin, StringComparison.Ordinal)) return;
            var message = json.Deserialize<Dictionary<string, object>>(args.TryGetWebMessageAsString());
            BeginInvoke(new Action(() => Answer(message)));   // dialogs must not open inside the event
        };
        core.NavigationCompleted += (sender, args) => { ready = args.IsSuccess; view.Focus(); };
        core.Navigate(Origin + "index.html?" + DateTime.UtcNow.Ticks);   // never a cached older version
    }

    /* ---------- Requests from the page ---------- */

    void Answer(Dictionary<string, object> message)
    {
        var reply = new Dictionary<string, object> { ["id"] = message["id"] };
        string Get(string key) => message.TryGetValue(key, out var value) ? value as string : null;
        try
        {
            switch (Get("op"))
            {
                case "quit": quitting = true; Close(); return;
                case "stat": reply["stamp"] = Unchanged(Get("path"), Get("stamp")) ? Get("stamp") : Stamp(Get("path")); break;
                case "write": reply["stamp"] = Write(Get("path"), Get("stamp"), Convert.FromBase64String(Get("data"))); break;
                case "pickSave":
                    using (var dialog = new SaveFileDialog { Filter = Filter, FileName = Get("name"), DefaultExt = "docx", FilterIndex = Get("name").EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? 2 : 1 })
                        if (dialog.ShowDialog(this) == DialogResult.OK)
                        {
                            // Windows takes "Vol. 2" to have an extension already and leaves it alone.
                            var path = dialog.FileName;
                            var known = path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
                            if (!known) path += dialog.FilterIndex == 2 ? ".txt" : ".docx";
                            if (!known && File.Exists(path) && MessageBox.Show(this, Path.GetFileName(path) + " already exists. Replace it?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) break;
                            reply["path"] = path; reply["name"] = Path.GetFileName(path);
                        }
                    break;
                case "pickOpen":
                    using (var dialog = new OpenFileDialog { Filter = "Word or text (*.docx;*.txt)|*.docx;*.txt" })
                        if (dialog.ShowDialog(this) == DialogResult.OK)
                        {
                            reply["path"] = dialog.FileName; reply["name"] = Path.GetFileName(dialog.FileName);
                            reply["stamp"] = Stamp(dialog.FileName);
                            // Allow a file that Word has open; it can still be read.
                            using (var file = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            {
                                var copy = new MemoryStream();
                                file.CopyTo(copy);
                                reply["data"] = Convert.ToBase64String(copy.ToArray());
                            }
                        }
                    break;
            }
        }
        catch (ChangedException) { reply["error"] = "Changed"; reply["message"] = "it was changed by another program."; }
        catch (Exception error) { reply["error"] = "Failed"; reply["message"] = error.Message; }
        view.CoreWebView2.PostWebMessageAsJson(json.Serialize(reply));
    }

    class ChangedException : Exception { }

    // Identifies a file by what is in it, so a sync program that only touches its date does not look like a change.
    static string Stamp(string path)
    {
        if (!File.Exists(path)) return null;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(file));
    }

    // The first version identified files by date, so that is still understood.
    static bool Unchanged(string path, string expected) =>
        expected != null && File.Exists(path) && (expected == File.GetLastWriteTimeUtc(path).Ticks.ToString() || expected == Stamp(path));

    // Writes beside the file and then swaps, so a crash or power cut cannot leave it half written.
    static string Write(string path, string expected, byte[] data)
    {
        if (expected != null && !Unchanged(path, expected)) throw new ChangedException();
        var fresh = path + ".typewriter-tmp";
        try
        {
            using (var file = new FileStream(fresh, FileMode.Create)) { file.Write(data, 0, data.Length); file.Flush(true); }
            if (!File.Exists(path)) File.Move(fresh, path);
            else
                try { File.Replace(fresh, path, null); }
                catch (Exception error) when (error is IOException || error is PlatformNotSupportedException) { File.Copy(fresh, path, true); }   // some network and USB drives cannot swap
        }
        finally { if (File.Exists(fresh)) File.Delete(fresh); }
        return Stamp(path);
    }

    /* ---------- Window ---------- */

    void OnClosing(object sender, FormClosingEventArgs args)
    {
        if (!quitting && ready)
        {
            // Let the page save first; it answers "quit". Close anyway if it does not.
            view.CoreWebView2.PostWebMessageAsJson("{\"event\":\"closing\"}");
            if (args.CloseReason == CloseReason.WindowsShutDown)
            {
                // Refusing would hold up the shutdown, so wait here for the save instead.
                var started = Environment.TickCount;
                while (!quitting && Environment.TickCount - started < 3000) { Application.DoEvents(); Thread.Sleep(10); }
                quitting = true;
                SavePlacement();
                return;
            }
            args.Cancel = true;
            var limit = new System.Windows.Forms.Timer { Interval = 4000 };
            limit.Tick += (s, e) => { limit.Stop(); quitting = true; Close(); };
            limit.Start();
            return;
        }
        SavePlacement();
    }

    void FullScreen(bool on)
    {
        if (on == (FormBorderStyle == FormBorderStyle.None)) return;
        if (on)
        {
            before = WindowState;
            WindowState = FormWindowState.Normal;   // otherwise a maximised window keeps the taskbar visible
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        }
        else { FormBorderStyle = FormBorderStyle.Sizable; WindowState = before; }
    }

    void RestorePlacement()
    {
        Size = new Size(1180, 760);
        StartPosition = FormStartPosition.CenterScreen;
        try
        {
            var parts = File.ReadAllText(placement).Split(',');
            var bounds = new Rectangle(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]));
            foreach (var screen in Screen.AllScreens)
                if (screen.WorkingArea.Contains(bounds.Left + bounds.Width / 2, bounds.Top + 10))
                {
                    StartPosition = FormStartPosition.Manual; Bounds = bounds;
                    if (parts[4] == "max") WindowState = FormWindowState.Maximized;
                    return;
                }
        }
        catch { }   // first run, or an unreadable file: use the default
    }

    void SavePlacement()
    {
        try
        {
            var full = FormBorderStyle == FormBorderStyle.None;
            var maximised = (full ? before : WindowState) == FormWindowState.Maximized;
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            File.WriteAllText(placement, $"{bounds.X},{bounds.Y},{bounds.Width},{bounds.Height},{(maximised ? "max" : "normal")}");
        }
        catch { }
    }
}
