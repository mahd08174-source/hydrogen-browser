using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Hydrogen;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args.FirstOrDefault()));
    }
}

static class Theme
{
    public static readonly Color Strip = Color.Black;
    public static readonly Color Bar = Color.Black;
    public static readonly Color Field = Color.Black;
    public static readonly Color Hover = Color.FromArgb(72, 74, 80);
    public static readonly Color Text = Color.FromArgb(232, 234, 237);
    public static readonly Color Muted = Color.FromArgb(154, 160, 166);
    public static readonly Color Gold = Color.FromArgb(250, 204, 21);
}

sealed class Entry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public long Time { get; set; }
}

sealed class Store
{
    public List<Entry> Bookmarks { get; set; } = new();
    public List<Entry> History { get; set; } = new();
    public bool HttpsOnly { get; set; } = true;
    public bool BlockTrackers { get; set; } = true;
    public bool BlockPermissions { get; set; } = true;
    public bool SendGpc { get; set; } = true;
    public bool ClearOnExit { get; set; }

    public static string Dir => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HydrogenBrowser");
    static string FilePath => System.IO.Path.Combine(Dir, "browser.json");
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static Store Load()
    {
        try { return JsonSerializer.Deserialize<Store>(File.ReadAllText(FilePath)) ?? new Store(); }
        catch { return new Store(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }

    public bool IsBookmarked(string url) => Bookmarks.Any(b => b.Url == url);

    public void ToggleBookmark(string url, string title)
    {
        int i = Bookmarks.FindIndex(b => b.Url == url);
        if (i >= 0) Bookmarks.RemoveAt(i);
        else Bookmarks.Insert(0, new Entry { Url = url, Title = title, Time = Now });
        Save();
    }

    public void AddHistory(string url, string title)
    {
        if (History.Count > 0 && History[0].Url == url) { History[0].Title = title; History[0].Time = Now; return; }
        History.Insert(0, new Entry { Url = url, Title = title, Time = Now });
        if (History.Count > 3000) History.RemoveRange(3000, History.Count - 3000);
    }
}

sealed class BrowserTab
{
    public readonly WebView2 View = new();
    public string Title = "New Tab";
    public string Url = "";
    public Image? Icon;
    public bool Loading;
    public Task Ready = Task.CompletedTask;
}

sealed class TabStrip : Control
{
    public List<BrowserTab> Tabs { get; } = new();
    public BrowserTab? Active { get; set; }
    public event Action<BrowserTab>? TabSelected;
    public event Action<BrowserTab>? TabClosed;
    public event Action? NewTabRequested;

    int hoverTab = -1;
    bool hoverClose, hoverPlus;

    public TabStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Strip;
        Font = new Font("Segoe UI", 10f);
    }

    int P(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    int TabW => Tabs.Count == 0 ? 0 : Math.Clamp((Width - P(64)) / Tabs.Count - P(2), P(100), P(240));
    Rectangle TabRect(int i) => new Rectangle(P(8) + i * (TabW + P(2)), P(6), TabW, P(34));
    Rectangle CloseRect(int i) { var r = TabRect(i); return new Rectangle(r.Right - P(26), r.Top + P(8), P(18), P(18)); }
    Rectangle PlusRect => new Rectangle(P(8) + Tabs.Count * (TabW + P(2)) + P(4), P(8), P(28), P(28));

    int HitTab(Point p)
    {
        for (int i = 0; i < Tabs.Count; i++) if (TabRect(i).Contains(p)) return i;
        return -1;
    }

    static GraphicsPath TopRound(Rectangle r, int d)
    {
        var p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
        p.CloseFigure();
        return p;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = HitTab(e.Location);
        bool c = h >= 0 && CloseRect(h).Contains(e.Location);
        bool pl = PlusRect.Contains(e.Location);
        if (h != hoverTab || c != hoverClose || pl != hoverPlus)
        {
            hoverTab = h; hoverClose = c; hoverPlus = pl;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hoverTab = -1; hoverClose = false; hoverPlus = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int h = HitTab(e.Location);
        if (h >= 0)
        {
            var t = Tabs[h];
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && CloseRect(h).Contains(e.Location)))
                TabClosed?.Invoke(t);
            else if (e.Button == MouseButtons.Left)
                TabSelected?.Invoke(t);
        }
        else if (e.Button == MouseButtons.Left && PlusRect.Contains(e.Location))
        {
            NewTabRequested?.Invoke();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        for (int i = 0; i < Tabs.Count; i++)
        {
            var t = Tabs[i];
            var r = TabRect(i);
            bool act = t == Active;
            if (act || i == hoverTab)
            {
                using var path = TopRound(r, P(10));
                using var br = new SolidBrush(act ? Color.FromArgb(34, 34, 34) : Color.FromArgb(18, 18, 18));
                g.FillPath(br, path);
            }
            var ir = new Rectangle(r.Left + P(10), r.Top + P(9), P(16), P(16));
            if (t.Icon != null) g.DrawImage(t.Icon, ir);
            else
            {
                using var pen = new Pen(Theme.Muted, 1.3f);
                g.DrawEllipse(pen, ir);
                g.DrawLine(pen, ir.Left, ir.Top + ir.Height / 2, ir.Right, ir.Top + ir.Height / 2);
            }
            var tr = new Rectangle(r.Left + P(32), r.Top, Math.Max(10, r.Width - P(32) - P(30)), r.Height);
            TextRenderer.DrawText(g, t.Title, Font, tr, act ? Theme.Text : Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.Left);
            var cr = CloseRect(i);
            if (hoverTab == i && hoverClose)
            {
                using var hb = new SolidBrush(Theme.Hover);
                g.FillEllipse(hb, cr);
            }
            using var xp = new Pen(act || hoverTab == i ? Theme.Text : Theme.Muted, 1.5f);
            int m = P(5);
            g.DrawLine(xp, cr.Left + m, cr.Top + m, cr.Right - m, cr.Bottom - m);
            g.DrawLine(xp, cr.Left + m, cr.Bottom - m, cr.Right - m, cr.Top + m);
        }
        var pr = PlusRect;
        if (hoverPlus)
        {
            using var hb = new SolidBrush(Theme.Hover);
            g.FillEllipse(hb, pr);
        }
        using var pp = new Pen(Theme.Text, 1.6f);
        int c = P(8);
        g.DrawLine(pp, pr.Left + c, pr.Top + pr.Height / 2, pr.Right - c, pr.Top + pr.Height / 2);
        g.DrawLine(pp, pr.Left + pr.Width / 2, pr.Top + c, pr.Left + pr.Width / 2, pr.Bottom - c);
    }
}

sealed class DarkColors : ProfessionalColorTable
{
    static readonly Color Sel = Color.FromArgb(72, 74, 80);
    public override Color MenuItemSelected => Sel;
    public override Color CheckBackground => Color.Silver;
    public override Color CheckSelectedBackground => Color.White;
    public override Color CheckPressedBackground => Color.White;
    public override Color MenuItemSelectedGradientBegin => Sel;
    public override Color MenuItemSelectedGradientEnd => Sel;
    public override Color MenuItemBorder => Sel;
    public override Color MenuBorder => Color.FromArgb(80, 82, 88);
    public override Color ToolStripDropDownBackground => Theme.Bar;
    public override Color ImageMarginGradientBegin => Theme.Bar;
    public override Color ImageMarginGradientMiddle => Theme.Bar;
    public override Color ImageMarginGradientEnd => Theme.Bar;
    public override Color SeparatorDark => Color.FromArgb(80, 82, 88);
    public override Color SeparatorLight => Color.FromArgb(80, 82, 88);
}

static class Pages
{
    const string Css = """
        *{box-sizing:border-box}
        body{margin:0;background:#000;color:#e8eaed;font:16px 'Segoe UI',system-ui,sans-serif}
        a{color:#8ab4f8;text-decoration:none}a:hover{text-decoration:underline}
        .start{max-width:640px;margin:32vh auto 0;padding:0 20px;text-align:center}
        .logo{width:150px;margin:0 0 24px;mix-blend-mode:screen}
        h1{font-weight:500;font-size:44px;margin:0 0 28px;letter-spacing:.5px}
        input{width:100%;height:50px;border-radius:25px;border:1px solid #5f6368;background:#000;color:#e8eaed;padding:0 22px;font-size:17px;outline:none}
        input:focus{border-color:#8ab4f8}
        .tiles{display:grid;grid-template-columns:repeat(4,1fr);gap:14px;margin-top:38px}
        .tile{display:flex;flex-direction:column;align-items:center;gap:8px;padding:14px 6px;border-radius:12px;color:#e8eaed;font-size:13px}
        .tile:hover{background:#161616;text-decoration:none}
        .dot{width:46px;height:46px;border-radius:50%;background:#3c4043;display:flex;align-items:center;justify-content:center;font-size:20px;font-weight:600}
        .list{max-width:900px;margin:0 auto;padding:30px 20px}
        .list h1{font-size:28px;text-align:left;margin-bottom:18px}
        .row{display:flex;gap:16px;padding:10px 8px;border-bottom:1px solid #3c4043;align-items:baseline}
        .when{color:#9aa0a6;font-size:13px;width:150px;flex:none}
        .url{color:#9aa0a6;font-size:13px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
        .empty{color:#9aa0a6}
        """;

    const string Js = """
        <script>
        document.forms[0].onsubmit=function(e){var v=this.q.value.trim();
        if(/^https?:\/\//i.test(v)||/^[^\s\/]+\.[a-z]{2,}(\/\S*)?$/i.test(v)){e.preventDefault();location.href=/^https?:/i.test(v)?v:'https://'+v;}};
        </script>
        """;

    public static Stream Res(string name) => typeof(Pages).Assembly.GetManifestResourceStream(name)!;

    static string Asset(string name)
    {
        using var m = new MemoryStream();
        using (var s = Res(name)) s.CopyTo(m);
        return "data:image/jpeg;base64," + Convert.ToBase64String(m.ToArray());
    }

    static string E(string s) => WebUtility.HtmlEncode(s);

    static string Doc(string title, string body) =>
        "<!doctype html><html><head><meta charset=\"utf-8\"><title>" + E(title) + "</title><style>" + Css +
        "</style></head><body>" + body + "</body></html>";

    static string Letter(string title, string url)
    {
        var s = string.IsNullOrWhiteSpace(title) ? url : title;
        return s.Length > 0 ? s.Substring(0, 1).ToUpperInvariant() : "?";
    }

    public static string Start(Store store)
    {
        var tiles = new StringBuilder();
        var items = store.Bookmarks.Take(8).Select(b => (b.Title, b.Url));
        foreach (var (name, url) in items)
        {
            var label = name.Length > 16 ? name.Substring(0, 15) + "..." : name;
            tiles.Append("<a class=\"tile\" href=\"" + E(url) + "\"><span class=\"dot\">" + E(Letter(name, url)) +
                         "</span><span>" + E(label) + "</span></a>");
        }
        var body = "<style>body{background:#000 url(" + Asset("background.jpg") + ") left top/cover fixed}</style><main class=\"start\"><form action=\"https://search.brave.com/search\" method=\"get\">" +
                   "<input name=\"q\" autofocus autocomplete=\"off\" placeholder=\"Search Brave or type a URL\"></form>" +
                   "<div class=\"tiles\">" + tiles + "</div></main>" + Js;
        return Doc("New Tab", body);
    }

    static string List(string title, IEnumerable<Entry> entries, bool showTime)
    {
        var sb = new StringBuilder("<div class=\"list\"><h1>" + E(title) + "</h1>");
        int n = 0;
        foreach (var en in entries)
        {
            n++;
            var when = showTime ? DateTimeOffset.FromUnixTimeSeconds(en.Time).ToLocalTime().ToString("g") : "";
            var name = string.IsNullOrWhiteSpace(en.Title) ? en.Url : en.Title;
            sb.Append("<div class=\"row\"><span class=\"when\">" + E(when) + "</span><span><a href=\"" + E(en.Url) + "\">" +
                      E(name) + "</a><div class=\"url\">" + E(en.Url) + "</div></span></div>");
        }
        if (n == 0) sb.Append("<p class=\"empty\">Nothing here yet.</p>");
        sb.Append("</div>");
        return Doc(title, sb.ToString());
    }

    public static string History(Store s) => List("History", s.History.Take(500), true);
    public static string Bookmarks(Store s) => List("Bookmarks", s.Bookmarks, false);
}

sealed class MainForm : Form
{
    readonly Store store = Store.Load();
    readonly string? startArg;
    CoreWebView2Environment? env;

    readonly TabStrip strip = new();
    readonly Panel content = new() { Dock = DockStyle.Fill, BackColor = Theme.Strip };
    readonly Panel bar = new() { Dock = DockStyle.Top, BackColor = Theme.Bar };
    readonly Panel omni = new() { BackColor = Theme.Field };
    readonly TextBox addr = new()
    {
        BorderStyle = BorderStyle.None,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        Font = new Font("Segoe UI", 11.5f),
    };
    readonly ToolTip tips = new();
    readonly ContextMenuStrip menu;
    readonly Button back, fwd, reload, home, star, menuBtn;
    bool full;
    FormWindowState prevState;

    BrowserTab? Active => strip.Active;

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, black = 0;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));  // dark title bar
        DwmSetWindowAttribute(Handle, 35, ref black, sizeof(int)); // black caption (Windows 11)
    }

    public MainForm(string? arg)
    {
        startArg = arg;
        Text = "Hydrogen";
        using (var s = Pages.Res("logo.jpg"))
        using (var img = Image.FromStream(s))
        using (var bmp = new Bitmap(img, 64, 64))
            Icon = System.Drawing.Icon.FromHandle(bmp.GetHicon());
        if (store.ClearOnExit) store.History.Clear();
        BackColor = Theme.Strip;
        Size = new Size(1360, 860);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        back = Glyph("", "Back", (_, _) => Active?.View.CoreWebView2?.GoBack());
        fwd = Glyph("", "Forward", (_, _) => Active?.View.CoreWebView2?.GoForward());
        reload = Glyph("", "Reload", (_, _) =>
        {
            var c = Active?.View.CoreWebView2;
            if (c == null) return;
            if (Active!.Loading) c.Stop(); else c.Reload();
        });
        home = Glyph("", "Home", (_, _) => Navigate("https://search.brave.com"));
        star = Glyph("", "Bookmark this tab (Ctrl+D)", (_, _) => ToggleBookmark());
        star.BackColor = Theme.Field;
        star.FlatAppearance.MouseOverBackColor = Theme.Hover;
        menuBtn = Glyph("", "Menu", (_, _) => menu!.Show(menuBtn, new Point(menuBtn.Width - menu.Width, menuBtn.Height)));

        menu = BuildMenu();

        omni.Controls.Add(addr);
        omni.Controls.Add(star);
        foreach (var b in new[] { back, fwd, reload, home, menuBtn }) bar.Controls.Add(b);
        bar.Controls.Add(omni);

        Controls.Add(content);
        Controls.Add(bar);
        Controls.Add(strip);

        addr.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Navigate(addr.Text); }
            else if (e.KeyCode == Keys.Escape) { addr.Text = Active?.Url ?? ""; }
        };
        addr.GotFocus += (_, _) => BeginInvoke(new Action(addr.SelectAll));

        strip.TabSelected += Activate;
        strip.TabClosed += CloseTab;
        strip.NewTabRequested += () => { AddTab(null); addr.Focus(); };

        bar.Resize += (_, _) => LayoutBar();
        Shown += async (_, _) => { ApplyDpi(); await StartAsync(); };
        FormClosing += (_, _) => { if (store.ClearOnExit) store.History.Clear(); store.Save(); };
        omni.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Round(new Rectangle(0, 0, omni.Width - 1, omni.Height - 1), omni.Height - 1);
            using var pen = new Pen(Color.FromArgb(70, 70, 70));
            e.Graphics.DrawPath(pen, path);
        };
    }

    int Dpi(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpi();
    }

    void ApplyDpi()
    {
        strip.Height = Dpi(44);
        bar.Height = Dpi(46);
        foreach (var b in new[] { back, fwd, reload, home, menuBtn }) b.Size = new Size(Dpi(36), Dpi(36));
        star.Size = new Size(Dpi(32), Dpi(32));
        LayoutBar();
    }

    static GraphicsPath Round(Rectangle r, int d)
    {
        var p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    void LayoutBar()
    {
        int x = Dpi(8);
        foreach (var b in new[] { back, fwd, reload, home }) { b.Location = new Point(x, Dpi(5)); x += Dpi(38); }
        menuBtn.Location = new Point(bar.ClientSize.Width - Dpi(44), Dpi(5));
        int right = bar.ClientSize.Width - Dpi(52);
        int h = Dpi(34);
        omni.SetBounds(x + Dpi(6), Dpi(6), Math.Max(Dpi(120), right - x - Dpi(6)), h);
        star.Location = new Point(omni.Width - star.Width - Dpi(2), (omni.Height - star.Height) / 2);
        addr.Width = Math.Max(40, omni.Width - star.Width - Dpi(30));
        addr.Location = new Point(Dpi(16), (omni.Height - addr.Height) / 2);
        using var path = Round(new Rectangle(0, 0, omni.Width, omni.Height), omni.Height);
        omni.Region = new Region(path);
    }

    Button Glyph(string glyph, string tip, EventHandler click)
    {
        var b = new Button
        {
            Text = glyph,
            Font = new Font("Segoe MDL2 Assets", 12f),
            ForeColor = Theme.Text,
            BackColor = Theme.Bar,
            FlatStyle = FlatStyle.Flat,
            TabStop = false,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            Size = new Size(36, 36),
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Theme.Hover;
        b.FlatAppearance.MouseDownBackColor = Theme.Hover;
        b.Click += click;
        tips.SetToolTip(b, tip);
        return b;
    }

    ContextMenuStrip BuildMenu()
    {
        var m = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkColors()),
            BackColor = Theme.Bar,
            ForeColor = Theme.Text,
            Font = new Font("Segoe UI", 10.5f),
            ShowImageMargin = false,
        };
        void Item(string text, string keys, Action act)
        {
            var it = new ToolStripMenuItem(text) { ForeColor = Theme.Text, ShortcutKeyDisplayString = keys };
            it.Click += (_, _) => { try { act(); } catch (Exception ex) { MessageBox.Show(ex.Message); } };
            m.Items.Add(it);
        }
        Item("New tab", "Ctrl+T", () => { AddTab(null); addr.Focus(); });
        m.Items.Add(new ToolStripSeparator());
        Item("History", "Ctrl+H", () => _ = OpenInNewTab(Pages.History(store)));
        Item("Bookmarks", "", () => _ = OpenInNewTab(Pages.Bookmarks(store)));
        Item("Downloads", "", () => Active?.View.CoreWebView2?.OpenDefaultDownloadDialog());
        m.Items.Add(new ToolStripSeparator());
        Item("Print...", "Ctrl+P", () => Active?.View.CoreWebView2?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser));
        Item("Developer tools", "F12", () => Active?.View.CoreWebView2?.OpenDevToolsWindow());
        Item("Full screen", "F11", () => SetFullscreen(!full));
        m.Items.Add(new ToolStripSeparator());
        var priv = new ToolStripMenuItem("Privacy and security") { ForeColor = Theme.Text };
        var drop = (ToolStripDropDownMenu)priv.DropDown;
        drop.ShowImageMargin = false;
        drop.ShowCheckMargin = true;
        drop.BackColor = Theme.Bar;
        void Toggle(string text, bool on, Action<bool> set)
        {
            var it = new ToolStripMenuItem(text) { ForeColor = Theme.Text, CheckOnClick = true, Checked = on };
            it.CheckedChanged += (_, _) =>
            {
                set(it.Checked);
                store.Save();
                foreach (var t in strip.Tabs) if (t.View.CoreWebView2 is { } c) ApplyPrivacy(c);
            };
            priv.DropDownItems.Add(it);
        }
        Toggle("HTTPS-only mode", store.HttpsOnly, v => store.HttpsOnly = v);
        Toggle("Strict tracker blocking", store.BlockTrackers, v => store.BlockTrackers = v);
        Toggle("Block camera, mic, location, notifications", store.BlockPermissions, v => store.BlockPermissions = v);
        Toggle("Send Global Privacy Control", store.SendGpc, v => store.SendGpc = v);
        Toggle("Clear history and site data between sessions", store.ClearOnExit, v => store.ClearOnExit = v);
        m.Items.Add(priv);
        Item("Clear browsing data...", "", async () =>
        {
            if (MessageBox.Show("Delete history, cookies, cache and site data?", "Hydrogen",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            store.History.Clear();
            store.Save();
            var c = Active?.View.CoreWebView2;
            if (c != null) await c.Profile.ClearBrowsingDataAsync();
        });
        m.Items.Add(new ToolStripSeparator());
        Item("Exit", "", Close);
        return m;
    }

    void ApplyPrivacy(CoreWebView2 c)
    {
        c.Profile.PreferredTrackingPreventionLevel = store.BlockTrackers
            ? CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;
        c.Settings.IsReputationCheckingRequired = true;
    }

    bool cleared;

    async Task StartAsync()
    {
        try
        {
            env = await CoreWebView2Environment.CreateAsync(null, System.IO.Path.Combine(Store.Dir, "WebView2"));
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageBox.Show("The Microsoft WebView2 Runtime is required. Open the download page?", "Hydrogen",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true });
            Close();
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not start the browser engine:\n" + ex.Message, "Hydrogen");
            Close();
            return;
        }
        AddTab(string.IsNullOrWhiteSpace(startArg) ? null : ToUrl(startArg));
    }

    static string ToUrl(string input)
    {
        var s = input.Trim();
        if (s.Length == 0) return "about:blank";
        if (Uri.TryCreate(s, UriKind.Absolute, out var u) &&
            (u.Scheme == "http" || u.Scheme == "https" || u.Scheme == "file" || u.Scheme == "about" ||
             u.Scheme == "edge" || u.Scheme == "chrome" || u.Scheme == "view-source"))
            return s;
        bool local = s.StartsWith("localhost", StringComparison.OrdinalIgnoreCase);
        bool ip = System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{1,3}(\.\d{1,3}){3}(:\d+)?(/.*)?$");
        if (!s.Contains(' ') && (local || ip)) return "http://" + s;
        if (!s.Contains(' ') && s.Contains('.')) return "https://" + s;
        return "https://search.brave.com/search?q=" + Uri.EscapeDataString(s);
    }

    void Navigate(string input)
    {
        var c = Active?.View.CoreWebView2;
        if (c == null) return;
        try { c.Navigate(ToUrl(input)); }
        catch { c.Navigate("https://search.brave.com/search?q=" + Uri.EscapeDataString(input)); }
        c.GetType();
        Active!.View.Focus();
    }

    static string DisplayUrl(string src) =>
        string.IsNullOrEmpty(src) || src.StartsWith("about:") || src.StartsWith("data:") ? "" : src;

    BrowserTab AddTab(string? url, bool blank = false)
    {
        var t = new BrowserTab();
        t.View.Dock = DockStyle.Fill;
        t.View.Visible = false;
        t.View.DefaultBackgroundColor = Color.Black;
        strip.Tabs.Add(t);
        content.Controls.Add(t.View);
        Activate(t);
        t.Ready = InitTab(t, url, blank);
        return t;
    }

    void Activate(BrowserTab t)
    {
        foreach (var o in strip.Tabs) if (o != t) o.View.Visible = false;
        t.View.Visible = true;
        t.View.BringToFront();
        strip.Active = t;
        addr.Text = t.Url;
        Text = t.Title + " - Hydrogen";
        UpdateNav();
        strip.Invalidate();
        if (t.View.CoreWebView2 != null) t.View.Focus();
    }

    void CloseTab(BrowserTab t)
    {
        int i = strip.Tabs.IndexOf(t);
        if (i < 0) return;
        bool wasActive = strip.Active == t;
        strip.Tabs.RemoveAt(i);
        content.Controls.Remove(t.View);
        t.View.Dispose();
        if (strip.Tabs.Count == 0) { Close(); return; }
        if (wasActive) Activate(strip.Tabs[Math.Min(i, strip.Tabs.Count - 1)]);
        strip.Invalidate();
    }

    void CycleTab(int dir)
    {
        if (strip.Tabs.Count < 2 || Active == null) return;
        int i = strip.Tabs.IndexOf(Active);
        Activate(strip.Tabs[(i + dir + strip.Tabs.Count) % strip.Tabs.Count]);
    }

    async Task OpenInNewTab(string html)
    {
        var t = AddTab(null, true);
        await t.Ready;
        t.View.CoreWebView2?.NavigateToString(html);
    }

    async Task InitTab(BrowserTab t, string? url, bool blank)
    {
        try { await t.View.EnsureCoreWebView2Async(env); }
        catch (Exception ex)
        {
            MessageBox.Show("Tab failed to start:\n" + ex.Message, "Hydrogen");
            return;
        }
        var core = t.View.CoreWebView2;
        var s = core.Settings;
        s.AreDevToolsEnabled = true;
        s.IsPasswordAutosaveEnabled = true;
        s.IsGeneralAutofillEnabled = true;
        s.IsStatusBarEnabled = true;
        s.IsZoomControlEnabled = true;
        s.IsSwipeNavigationEnabled = true;
        HookKeys(t.View);

        core.DocumentTitleChanged += (_, _) =>
        {
            t.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "New Tab" : core.DocumentTitle;
            if (store.History.Count > 0 && store.History[0].Url == core.Source) store.History[0].Title = t.Title;
            if (t == Active) Text = t.Title + " - Hydrogen";
            strip.Invalidate();
        };
        core.SourceChanged += (_, _) =>
        {
            t.Url = DisplayUrl(core.Source);
            if (t == Active && !addr.Focused) addr.Text = t.Url;
            UpdateNav();
        };
        ApplyPrivacy(core);
        string upgraded = "";
        var upgradedAt = DateTime.MinValue;
        core.NavigationStarting += (_, e) =>
        {
            if (store.HttpsOnly && Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Scheme == "http" &&
                !u.IsLoopback && u.HostNameType == UriHostNameType.Dns && u.Host.Contains('.'))
            {
                e.Cancel = true;
                // A site that bounces https back to http would loop forever, so stop on a repeat.
                bool loop = upgraded == e.Uri && DateTime.UtcNow - upgradedAt < TimeSpan.FromSeconds(10);
                upgraded = e.Uri;
                upgradedAt = DateTime.UtcNow;
                var secure = new UriBuilder(u) { Scheme = "https", Port = u.IsDefaultPort ? -1 : u.Port }.Uri.AbsoluteUri;
                BeginInvoke(new Action(() =>
                {
                    if (loop) core.NavigateToString("<body style='background:#000;color:#eee;font:16px Segoe UI;padding:40px'>This site only offers an insecure connection. Turn off HTTPS-only mode to visit it.");
                    else core.Navigate(secure);
                }));
                return;
            }
            t.Loading = true;
            if (t == Active) UpdateNav();
        };
        core.PermissionRequested += (_, e) =>
        {
            if (store.BlockPermissions && e.PermissionKind is CoreWebView2PermissionKind.Camera
                or CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Geolocation
                or CoreWebView2PermissionKind.Notifications)
            {
                e.State = CoreWebView2PermissionState.Deny;
                e.SavesInProfile = false;
            }
        };
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
        core.WebResourceRequested += (_, e) => { if (store.SendGpc) e.Request.Headers.SetHeader("Sec-GPC", "1"); };
        if (store.ClearOnExit && !cleared)
        {
            cleared = true;
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllSite |
                CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.BrowsingHistory |
                CoreWebView2BrowsingDataKinds.DownloadHistory);
        }
        core.NavigationCompleted += (_, e) =>
        {
            t.Loading = false;
            var src = core.Source;
            if (e.IsSuccess && (src.StartsWith("http://") || src.StartsWith("https://")))
                store.AddHistory(src, core.DocumentTitle);
            if (t == Active) UpdateNav();
        };
        core.HistoryChanged += (_, _) => { if (t == Active) UpdateNav(); };
        core.NewWindowRequested += async (_, e) =>
        {
            var d = e.GetDeferral();
            try
            {
                var nt = AddTab(null, true);
                await nt.Ready;
                e.NewWindow = nt.View.CoreWebView2;
                e.Handled = true;
            }
            catch { }
            finally { d.Complete(); }
        };
        core.WindowCloseRequested += (_, _) => BeginInvoke(new Action(() => CloseTab(t)));
        core.ContainsFullScreenElementChanged += (_, _) => SetFullscreen(core.ContainsFullScreenElement);
        core.FaviconChanged += async (_, _) =>
        {
            try
            {
                using var st = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (st == null) { t.Icon = null; }
                else
                {
                    using var img = Image.FromStream(st);
                    t.Icon = new Bitmap(img, 16, 16);
                }
                strip.Invalidate();
            }
            catch { }
        };

        if (!blank)
        {
            if (url != null) core.Navigate(url);
            else core.NavigateToString(Pages.Start(store));
        }
    }

    void HookKeys(WebView2 wv)
    {
        var ctl = typeof(WebView2).GetProperty("CoreWebView2Controller")?.GetValue(wv) as CoreWebView2Controller;
        if (ctl == null) return;
        ctl.AcceleratorKeyPressed += (_, e) =>
        {
            if (e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown && e.KeyEventKind != CoreWebView2KeyEventKind.SystemKeyDown) return;
            bool ctrl = (Control.ModifierKeys & Keys.Control) != 0;
            bool shift = (Control.ModifierKeys & Keys.Shift) != 0;
            if (HandleHotkey((Keys)e.VirtualKey, ctrl, shift)) e.Handled = true;
        };
    }

    bool HandleHotkey(Keys k, bool ctrl, bool shift)
    {
        if (ctrl && k == Keys.T) { AddTab(null); addr.Focus(); return true; }
        if (ctrl && k == Keys.W) { if (Active != null) CloseTab(Active); return true; }
        if ((ctrl && k == Keys.L) || k == Keys.F6) { addr.Focus(); addr.SelectAll(); return true; }
        if (ctrl && k == Keys.D) { ToggleBookmark(); return true; }
        if (ctrl && k == Keys.H) { _ = OpenInNewTab(Pages.History(store)); return true; }
        if (ctrl && k == Keys.Tab) { CycleTab(shift ? -1 : 1); return true; }
        if (k == Keys.F11) { SetFullscreen(!full); return true; }
        return false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var k = keyData & Keys.KeyCode;
        if (HandleHotkey(k, (keyData & Keys.Control) != 0, (keyData & Keys.Shift) != 0)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void ToggleBookmark()
    {
        var a = Active;
        if (a == null || string.IsNullOrEmpty(a.Url)) return;
        store.ToggleBookmark(a.Url, a.Title);
        UpdateNav();
    }

    void UpdateNav()
    {
        var a = Active;
        var c = a?.View.CoreWebView2;
        back.Enabled = c?.CanGoBack ?? false;
        fwd.Enabled = c?.CanGoForward ?? false;
        reload.Text = a != null && a.Loading ? "" : "";
        bool starred = a != null && !string.IsNullOrEmpty(a.Url) && store.IsBookmarked(a.Url);
        star.Text = starred ? "" : "";
        star.ForeColor = starred ? Theme.Gold : Theme.Text;
    }

    void SetFullscreen(bool on)
    {
        if (on == full) return;
        full = on;
        strip.Visible = !on;
        bar.Visible = !on;
        if (on)
        {
            prevState = WindowState;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = prevState;
        }
    }
}
