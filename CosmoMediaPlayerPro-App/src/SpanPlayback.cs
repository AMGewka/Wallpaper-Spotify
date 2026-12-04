using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace CosmoPlayer
{
    internal enum Playback { Run, Pause, Stop }

    internal sealed partial class MainForm
    {
        private NotifyIcon tray;
        private Playback maximized = Playback.Pause, fullscreen = Playback.Stop;
        private Playback? candidate, current;
        private bool changing, pageReady;
        private static string RulesPath => Path.Combine(UserDir, "span-playback.txt");
        private static string LabelFor(string en, string es) =>
            System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? es : en;

        private string Caption(Playback mode) => mode == Playback.Stop ? LabelFor("Stop · free memory", "Detener · liberar memoria") :
            mode == Playback.Pause ? LabelFor("Pause · still image", "Pausar · imagen fija") : LabelFor("Keep running", "Seguir animando");

        private void ConfigurePlayback(ContextMenuStrip menu)
        {
            try
            {
                if (File.Exists(RulesPath))
                {
                    var lines = File.ReadAllLines(RulesPath);
                    if (lines.Length == 2 && Enum.IsDefined(typeof(Playback), lines[0]) && Enum.IsDefined(typeof(Playback), lines[1]))
                    {
                        maximized = (Playback)Enum.Parse(typeof(Playback), lines[0]);
                        fullscreen = (Playback)Enum.Parse(typeof(Playback), lines[1]);
                    }
                }
            }
            catch (Exception ex) { Log.Write("reading playback rules: " + ex.Message); }

            foreach (bool full in new[] { false, true })
            {
                var group = new ToolStripMenuItem(full ? LabelFor("Full screen", "Pantalla completa") :
                    LabelFor("Maximized window", "Ventana maximizada"));
                foreach (Playback mode in Enum.GetValues(typeof(Playback)))
                {
                    var item = new ToolStripMenuItem(Caption(mode)) { Checked = mode == (full ? fullscreen : maximized) };
                    item.Click += (sender, args) =>
                    {
                        if (full) fullscreen = mode; else maximized = mode;
                        foreach (ToolStripMenuItem option in group.DropDownItems) option.Checked = option == item;
                        try
                        {
                            Directory.CreateDirectory(UserDir);
                            File.WriteAllLines(RulesPath, new[] { maximized.ToString(), fullscreen.ToString() });
                        }
                        catch (Exception ex) { MessageBox.Show(ex.Message, Text); }
                    };
                    group.DropDownItems.Add(item);
                }
                menu.Items.Add(group);
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(LabelFor("Exit Cosmo", "Salir de Cosmo"), null, (s, e) => Close());
        }

        private void ClearSnapshot()
        {
            var image = BackgroundImage;
            BackgroundImage = null;
            image?.Dispose();
        }

        private async Task UpdatePlayback()
        {
            if (changing || tray.ContextMenuStrip.Visible) return;
            var next = Native.ForegroundRule(maximized, fullscreen);
            // Ignore brief focus changes (Alt+Tab, menus) before rebuilding the browser.
            if (candidate != next) { candidate = next; return; }
            if (current == next) return;
            changing = true;
            try
            {
                if (next != Playback.Run)
                {
                    desktopInput?.Dispose();
                    desktopInput = null;
                }
                if (next == Playback.Stop)
                {
                    Native.ShowWindow(Handle, 0);
                    audio?.Dispose();
                    audio = null;
                    controlRects = null;
                    pageReady = isPaused = false;
                    ClearSnapshot();
                    Controls.Remove(web);
                    web.Dispose();
                    web = null;
                }
                else
                {
                    if (web == null)
                    {
                        web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
                        Controls.Add(web);
                        Native.ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE
                        DesktopLayer.Fit(Handle);
                    }
                    if (web.CoreWebView2 == null)
                    {
                        current = null;
                        AttachWeb();
                        await InitAsync();
                        Log.Write("ready");
                    }
                    if (IsDisposed || !pageReady) return;
                    await SetPaused(next == Playback.Pause);
                    if (IsDisposed) return;
                    if (next == Playback.Run)
                    {
                        lastDisplays = null;
                        SendDisplays();
                        desktopInput = new DesktopInput(Handle, SendPointer);
                        if (controlRects != null) desktopInput.SetControls(controlRects);
                    }
                }
                current = next;
                tray.Text = "Cosmo · " + Caption(next);
                Log.Write("span playback: " + next);
            }
            catch (Exception ex)
            {
                Log.Write("span playback failed: " + ex);
                if (!IsDisposed) { fitTimer.Stop(); ShowError(ex); }
            }
            finally { changing = false; }
        }
    }

    internal static partial class Native
    {
        [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr h, int command);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out RECT rect, int size);

        internal static Playback ForegroundRule(Playback maximized, Playback fullscreen)
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero || IsIconic(h)) return Playback.Run;
            var name = new System.Text.StringBuilder(64);
            GetClassNameW(h, name, name.Capacity);
            switch (name.ToString())
            {
                case "Progman": case "WorkerW": case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd":
                    return Playback.Run;
            }
            var bounds = Screen.FromHandle(h).Bounds;
            // Exclude invisible resize borders when checking borderless games.
            if (DwmGetWindowAttribute(h, 9, out RECT r, 16) != 0 && !GetWindowRect(h, out r))
                return Playback.Run;
            bool zoomed = IsZoomed(h);
            bool caption = (GetWindowLongPtr(h, GWL_STYLE).ToInt64() & WS_CAPTION) == WS_CAPTION;
            if ((!zoomed || !caption) && r.Left <= bounds.Left && r.Right >= bounds.Right &&
                r.Top <= bounds.Top && r.Bottom >= bounds.Bottom) return fullscreen;
            return zoomed ? maximized : Playback.Run;
        }
    }
}
