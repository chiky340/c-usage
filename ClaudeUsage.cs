// Claude usage in the Windows taskbar tray. Built by build.sh with the .NET Framework compiler (C# 5).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

class Limit
{
    public string Name;
    public double Percent;
    public string Resets;
}

class Usage
{
    public List<Limit> Limits = new List<Limit>();
    public string Error;

    static readonly Regex Line = new Regex(
        @"^Current (?<name>[^:]+): (?<pct>\d+(\.\d+)?)% used(.*?\bresets (?<reset>.+?))?\s*$",
        RegexOptions.Multiline);

    public static Usage Parse(string text)
    {
        var u = new Usage();
        foreach (Match m in Line.Matches(text.Replace("\r", "")))
        {
            string name = m.Groups["name"].Value;
            u.Limits.Add(new Limit
            {
                Name = char.ToUpper(name[0]) + name.Substring(1),
                Percent = double.Parse(m.Groups["pct"].Value, CultureInfo.InvariantCulture),
                // Drop the trailing "(Area/City)": times are already local.
                Resets = Regex.Replace(m.Groups["reset"].Value, @"\s*\([^)]*\)$", "")
            });
        }
        if (u.Limits.Count == 0) u.Error = FirstLine(text) ?? "Claude returned no usage data";
        return u;
    }

    public static Usage Fetch()
    {
        try
        {
            var psi = new ProcessStartInfo("wsl.exe",
                "-d " + Config.Distro + " --cd ~ --exec bash -lc \"timeout 45 claude -p /usage" +
                " --no-session-persistence --strict-mcp-config --setting-sources= </dev/null\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.EnvironmentVariables["WSL_UTF8"] = "1";
            using (var p = Process.Start(psi))
            {
                Task<string> stdout = p.StandardOutput.ReadToEndAsync();
                Task<string> stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000))
                {
                    try { p.Kill(); } catch (InvalidOperationException) { }
                    return new Usage { Error = "Timed out asking Claude for usage" };
                }
                if (p.ExitCode == 124) return new Usage { Error = "Timed out asking Claude for usage" };
                string output = stdout.Result;
                if (p.ExitCode != 0)
                    return new Usage { Error = FirstLine(stderr.Result) ?? FirstLine(output) ?? "claude exited with code " + p.ExitCode };
                return Parse(output);
            }
        }
        catch (Exception e)
        {
            return new Usage { Error = e.Message };
        }
    }

    static string FirstLine(string s)
    {
        foreach (string line in s.Split('\n'))
            if (line.Trim().Length > 0) return line.Trim();
        return null;
    }
}

static class Theme
{
    public static bool Light
    {
        get
        {
            object v = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme", 0);
            return v is int && (int)v == 1;
        }
    }
    public static Color Back { get { return Light ? Color.FromArgb(243, 243, 243) : Color.FromArgb(36, 36, 36); } }
    public static Color Text { get { return Light ? Color.FromArgb(27, 27, 27) : Color.White; } }
    public static Color Dim { get { return Light ? Color.FromArgb(95, 95, 95) : Color.FromArgb(170, 170, 170); } }
    public static Color Track { get { return Light ? Color.FromArgb(214, 214, 214) : Color.FromArgb(68, 68, 68); } }

    public static Color Level(double pct, Color normal)
    {
        if (pct >= 90) return Light ? Color.FromArgb(196, 43, 28) : Color.FromArgb(255, 110, 100);
        if (pct >= 75) return Light ? Color.FromArgb(157, 93, 0) : Color.FromArgb(255, 190, 80);
        return normal;
    }
    public static Color Accent { get { return Light ? Color.FromArgb(190, 90, 60) : Color.FromArgb(217, 119, 87); } }
}

static class Painter
{
    // Number = current session. Bar underneath = the week (all models).
    public static Bitmap TrayIcon(Usage u, int size)
    {
        var bmp = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            bool ok = u != null && u.Limits.Count > 0;
            bool stale = u == null || u.Error != null;
            double pct = ok ? u.Limits[0].Percent : 0;
            string text = ok ? Math.Round(pct).ToString(CultureInfo.InvariantCulture) : (u == null ? "…" : "?");
            Color color = stale ? Theme.Dim : Theme.Level(pct, Theme.Text);

            int bar = Math.Max(2, size / 8);
            float em = size * (text.Length > 2 ? 0.56f : 0.80f);
            using (var font = new Font("Segoe UI", em, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            {
                SizeF s = g.MeasureString(text, font, 1000, StringFormat.GenericTypographic);
                g.DrawString(text, font, brush, (size - s.Width) / 2, (size - bar - s.Height) / 2, StringFormat.GenericTypographic);
            }
            if (ok && u.Limits.Count > 1)
            {
                double week = u.Limits[1].Percent;
                using (var track = new SolidBrush(Theme.Track))
                    g.FillRectangle(track, 0, size - bar, size, bar);
                int w = week <= 0 ? 0 : Math.Max(1, (int)Math.Round(size * Math.Min(week, 100) / 100));
                using (var fill = new SolidBrush(stale ? Theme.Dim : Theme.Level(week, Theme.Accent)))
                    g.FillRectangle(fill, 0, size - bar, w, bar);
            }
        }
        return bmp;
    }

    const int Width = 300, Pad = 16, Row = 58, Footer = 20;

    public static Size PanelSize(Usage u, float k)
    {
        int rows = u == null ? 0 : u.Limits.Count;
        return new Size((int)(Width * k), (int)((Pad * 2 + rows * Row + Footer) * k));
    }

    public static void Panel(Graphics g, Usage u, string status, float k)
    {
        g.Clear(Theme.Back);
        g.ScaleTransform(k, k);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float right = Width - Pad, y = Pad;
        using (var body = new Font("Segoe UI", 14, GraphicsUnit.Pixel))
        using (var bold = new Font("Segoe UI Semibold", 14, GraphicsUnit.Pixel))
        using (var small = new Font("Segoe UI", 12, GraphicsUnit.Pixel))
        using (var text = new SolidBrush(Theme.Text))
        using (var dim = new SolidBrush(Theme.Dim))
        using (var far = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far })
        using (var clip = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        {
            if (u != null)
                foreach (Limit l in u.Limits)
                {
                    g.DrawString(l.Name, body, text, Pad, y, StringFormat.GenericTypographic);
                    using (var pct = new SolidBrush(Theme.Level(l.Percent, Theme.Text)))
                        g.DrawString(l.Percent.ToString("0.#", CultureInfo.InvariantCulture) + "%", bold, pct, right, y, far);
                    Bar(g, Pad, y + 22, right - Pad, 6, 100, Theme.Track);
                    Bar(g, Pad, y + 22, right - Pad, 6, l.Percent, Theme.Level(l.Percent, Theme.Accent));
                    if (l.Resets.Length > 0)
                        g.DrawString("Resets " + l.Resets, small, dim, Pad, y + 31, StringFormat.GenericTypographic);
                    y += Row;
                }
            g.DrawString(status, small, dim, new RectangleF(Pad, y + 2, right - Pad, 18), clip);
        }
    }

    static void Bar(Graphics g, float x, float y, float width, float h, double pct, Color c)
    {
        if (pct <= 0) return;
        float w = Math.Max(h, (float)(width * Math.Min(pct, 100) / 100));
        using (var path = new GraphicsPath())
        using (var brush = new SolidBrush(c))
        {
            path.AddArc(x, y, h, h, 90, 180);
            path.AddArc(x + w - h, y, h, h, 270, 180);
            path.CloseFigure();
            g.FillPath(brush, path);
        }
    }
}

class Panel : Form
{
    public Usage Data;
    public string Status = "";
    public DateTime HiddenAt;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public Panel()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        Text = "Claude usage";
    }

    protected override CreateParams CreateParams
    {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80; return p; } // tool window: not in Alt+Tab
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;
        DwmSetWindowAttribute(Handle, 33, ref round, 4); // Windows 11 rounded corners; ignored on 10
    }

    float K { get { using (Graphics g = CreateGraphics()) return g.DpiX / 96f; } }

    public void Place()
    {
        Size = Painter.PanelSize(Data, K);
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        int gap = (int)(12 * K);
        Location = new Point(area.Right - Width - gap, area.Bottom - Height - gap);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) { Painter.Panel(e.Graphics, Data, Status, e.Graphics.DpiX / 96f); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); HiddenAt = DateTime.UtcNow; Hide(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape) Hide(); }
}

class TrayApp : ApplicationContext
{
    const int PollMs = 5 * 60 * 1000, RetryMs = 60 * 1000;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "ClaudeUsage";

    readonly NotifyIcon tray = new NotifyIcon();
    readonly Panel panel = new Panel();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    Usage usage;
    DateTime updated;
    bool busy;

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr h);

    public TrayApp()
    {
        IntPtr force = panel.Handle; // needed so BeginInvoke works before the panel is first shown

        var startup = new ToolStripMenuItem("Start with Windows");
        startup.Click += delegate { SetStartup(!StartsWithWindows()); };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Refresh now", null, delegate { Refresh(); });
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, delegate { tray.Visible = false; ExitThread(); });
        menu.Opening += delegate { startup.Checked = StartsWithWindows(); };

        tray.ContextMenuStrip = menu;
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Toggle(); };
        timer.Tick += delegate { Refresh(); };
        Render();
        tray.Visible = true;
        Refresh();
    }

    void Toggle()
    {
        // Clicking the icon while the panel is open first deactivates (hides) it; don't reopen it.
        if (panel.Visible || (DateTime.UtcNow - panel.HiddenAt).TotalMilliseconds < 250) { panel.Hide(); return; }
        if ((DateTime.Now - updated).TotalSeconds > 60) Refresh();
        panel.Place();
        panel.Show();
        panel.Activate();
    }

    void Refresh()
    {
        if (busy) return;
        busy = true;
        timer.Stop();
        Render();
        Task.Factory.StartNew(delegate
        {
            Usage u = Usage.Fetch();
            panel.BeginInvoke((Action)delegate { Done(u); });
        });
    }

    void Done(Usage u)
    {
        busy = false;
        if (u.Error == null) updated = DateTime.Now;
        else if (usage != null) u.Limits = usage.Limits; // keep showing the last good numbers, dimmed
        usage = u;
        timer.Interval = u.Error == null ? PollMs : RetryMs;
        timer.Start();
        Render();
    }

    void Render()
    {
        panel.Data = usage;
        panel.Status = busy || usage == null ? "Updating…"
            : usage.Error != null ? usage.Error
            : "Updated " + updated.ToShortTimeString();
        if (panel.Visible) panel.Place();

        using (Bitmap bmp = Painter.TrayIcon(usage, SystemInformation.SmallIconSize.Width))
        {
            Icon old = tray.Icon;
            tray.Icon = Icon.FromHandle(bmp.GetHicon());
            if (old != null) DestroyIcon(old.Handle);
        }

        var tip = new StringBuilder();
        if (usage != null)
        {
            foreach (Limit l in usage.Limits) tip.AppendLine(l.Name + ": " + l.Percent.ToString("0.#", CultureInfo.InvariantCulture) + "%");
            if (usage.Error != null) tip.Append(usage.Error);
        }
        else tip.Append("Claude usage: loading…");
        string t = tip.ToString().Trim();
        tray.Text = t.Length > 63 ? t.Substring(0, 62) + "…" : t; // Windows Forms limit
    }

    static bool StartsWithWindows()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(RunName) != null;
    }

    static void SetStartup(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue(RunName, false);
    }
}

static class Program
{
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDPIAware();
        if (args.Length >= 2 && args[0] == "--preview") { Preview(args[1], args.Length > 2 ? args[2] : null); return; }
        bool first;
        using (new Mutex(true, "ClaudeUsageTray", out first))
        {
            if (!first) return;
            Application.EnableVisualStyles();
            Application.Run(new TrayApp());
        }
    }

    // --preview <out.png> [sample.txt]: draws the icon (16/20/32px, then 16px enlarged) and the panel to
    // a PNG. Uses live data unless given a file of saved `claude -p /usage` output.
    static void Preview(string file, string sample)
    {
        Usage u = sample == null ? Usage.Fetch() : Usage.Parse(File.ReadAllText(sample, Encoding.UTF8));
        Size s = Painter.PanelSize(u, 2);
        using (var bmp = new Bitmap(s.Width, s.Height + 140))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Theme.Light ? Color.Gainsboro : Color.FromArgb(28, 28, 28));
                int x = 16;
                foreach (int size in new[] { 16, 20, 32 })
                    using (Bitmap i = Painter.TrayIcon(u, size)) { g.DrawImageUnscaled(i, x, 16); x += size + 16; }
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                using (Bitmap i = Painter.TrayIcon(u, 16)) g.DrawImage(i, x + 16, 6, 128, 128);
            }
            using (var p = new Bitmap(s.Width, s.Height))
            {
                using (Graphics g = Graphics.FromImage(p)) Painter.Panel(g, u, u.Error ?? "Updated " + DateTime.Now.ToShortTimeString(), 2);
                using (Graphics g = Graphics.FromImage(bmp)) g.DrawImageUnscaled(p, 0, 140);
            }
            bmp.Save(file);
        }
    }
}
