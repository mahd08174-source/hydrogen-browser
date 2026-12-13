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

    int hoverTab = -1, hoverButton = -1;

    Rectangle ButtonRect(int i) => new(Width - P(46) * (3 - i), 0, P(46), P(34));
    int HitButton(Point p)
    {
        for (int i = 0; i < 3; i++) if (ButtonRect(i).Contains(p)) return i;
        return -1;
    }

    // Let empty space and the top edge fall through to the form, so it can drag and resize.
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x84) return; // WM_NCHITTEST
        var p = PointToClient(new Point(unchecked((int)(long)m.LParam)));
        bool topEdge = p.Y < P(5) && FindForm()?.WindowState != FormWindowState.Maximized;
        if (topEdge || (HitTab(p) < 0 && !PlusRect.Contains(p) && HitButton(p) < 0)) m.Result = -1;
    }
    bool hoverClose, hoverPlus;

    public TabStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Strip;
        Dock = DockStyle.Top;
        Font = new Font("Segoe UI", 10f);
    }

    int P(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    int TabW => Tabs.Count == 0 ? 0 : Math.Clamp((Width - P(240)) / Tabs.Count - P(2), P(100), P(240));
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
        int button = HitButton(e.Location);
        if (button != hoverButton) { hoverButton = button; Invalidate(); }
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
        hoverTab = -1; hoverButton = -1; hoverClose = false; hoverPlus = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int button = HitButton(e.Location);
        if (button >= 0 && e.Button == MouseButtons.Left && FindForm() is { } f)
        {
            if (button == 0) f.WindowState = FormWindowState.Minimized;
            else if (button == 1) f.WindowState = f.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            else f.Close();
            return;
        }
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
        using var icons = new Font("Segoe MDL2 Assets", 7.5f);
        bool max = FindForm()?.WindowState == FormWindowState.Maximized;
        string[] glyphs = { "\uE921", max ? "\uE923" : "\uE922", "\uE8BB" };
        for (int i = 0; i < 3; i++)
        {
            if (i == hoverButton)
            {
                using var hb = new SolidBrush(i == 2 ? Color.FromArgb(196, 43, 28) : Color.FromArgb(45, 45, 45));
                g.FillRectangle(hb, ButtonRect(i));
            }
            TextRenderer.DrawText(g, glyphs[i], icons, ButtonRect(i), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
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

sealed class RoundButton : Button
{
    bool hover;
    protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (hover && Enabled)
        {
            using var br = new SolidBrush(Theme.Hover);
            g.FillEllipse(br, 0, 0, Width - 1, Height - 1);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? ForeColor : Color.FromArgb(115, 115, 115),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

sealed class DarkRenderer : ToolStripProfessionalRenderer
{
    public DarkRenderer() : base(new DarkColors()) { RoundedEdges = true; }

    // The default draws disabled items (such as Undo and Redo) almost black.
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var color = e.Item.Enabled ? Theme.Text : Color.FromArgb(140, 140, 140);
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, color, e.TextFormat);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = MainForm.Round(new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1), 16);
        using var pen = new Pen(Color.FromArgb(80, 80, 80));
        e.Graphics.DrawPath(pen, path);
    }

    public static void RoundCorners(ToolStripDropDown m) => m.Opened += (_, _) =>
    {
        using var path = MainForm.Round(new Rectangle(0, 0, m.Width, m.Height), 16);
        m.Region = new Region(path);
    };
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

    public static readonly string Token = Guid.NewGuid().ToString("N");

    public static string History(Store s)
    {
        var sb = new StringBuilder("<div class=\"list\"><h1>History</h1><p><button data-m=\"all\">Clear all history</button></p>");
        foreach (var en in s.History.Take(500))
            sb.Append("<div class=\"row\"><span class=\"when\">" + E(DateTimeOffset.FromUnixTimeSeconds(en.Time).ToLocalTime().ToString("g")) +
                "</span><span style=\"flex:1;min-width:0\"><a href=\"" + E(en.Url) + "\">" + E(string.IsNullOrWhiteSpace(en.Title) ? en.Url : en.Title) +
                "</a><div class=\"url\">" + E(en.Url) + "</div></span><button data-m=\"one\" data-u=\"" + E(en.Url) + "\">Remove</button></div>");
        if (s.History.Count == 0) sb.Append("<p class=\"empty\">Nothing here yet.</p>");
        sb.Append("</div><style>button{background:#000;color:#eee;border:1px solid #555;border-radius:6px;padding:4px 12px;cursor:pointer}</style>");
        sb.Append("<script>onclick=e=>{const b=e.target.closest('button');if(!b)return;const all=b.dataset.m=='all';chrome.webview.postMessage(['" + Token +
            "',b.dataset.m,b.dataset.u||'']);if(all)document.querySelectorAll('.row').forEach(r=>r.remove());else b.closest('.row').remove()}</script>");
        return Doc("History", sb.ToString());
    }
    public static string Bookmarks(Store s) => List("Bookmarks", s.Bookmarks, false);
}

sealed class Inspector : Form
{
    public static TextBox Output() => new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false,
        BackColor = Color.Black, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 10f),
        MaxLength = 0,
    };

    public Inspector(CoreWebView2 core)
    {
        Text = "Hydrogen Developer Tools";
        Size = new Size(900, 560);
        BackColor = Color.Black;
        var tabs = new TabControl { Dock = DockStyle.Fill };
        TextBox Page(string name)
        {
            var page = new TabPage(name) { BackColor = Color.Black };
            var box = Output();
            page.Controls.Add(box);
            tabs.TabPages.Add(page);
            return box;
        }
        var console = Page("Console");
        var network = Page("Network");
        var source = Page("Source");
        var input = new TextBox
        {
            Dock = DockStyle.Bottom, BackColor = Color.FromArgb(18, 18, 18), ForeColor = Theme.Text,
            Font = new Font("Consolas", 11f), PlaceholderText = "Run JavaScript on this page, then press Enter",
        };
        console.Parent!.Controls.Add(input);
        Controls.Add(tabs);

        void Log(TextBox box, string line) { if (!box.IsDisposed) box.AppendText(line + "\r\n"); }
        static string Value(JsonElement r) =>
            r.TryGetProperty("value", out var v) ? v.ToString()
            : r.TryGetProperty("description", out var d) ? d.ToString() : r.GetProperty("type").ToString();
        async Task<string> Eval(string js)
        {
            try
            {
                var json = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                    JsonSerializer.Serialize(new { expression = js, returnByValue = true, replMode = true }));
                using var doc = JsonDocument.Parse(json);
                return Value(doc.RootElement.GetProperty("result"));
            }
            catch (Exception ex) { return ex.Message; }
        }

        input.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            var js = input.Text;
            input.Clear();
            Log(console, "> " + js);
            Log(console, await Eval(js));
        };

        var logs = core.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled");
        void OnLog(object? o, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            Log(console, string.Join(" ", doc.RootElement.GetProperty("args").EnumerateArray().Select(Value)));
        }
        void OnResponse(object? o, CoreWebView2WebResourceResponseReceivedEventArgs e) =>
            Log(network, $"{e.Response.StatusCode}  {e.Request.Method}  {e.Request.Uri}");

        logs.DevToolsProtocolEventReceived += OnLog;
        core.WebResourceResponseReceived += OnResponse;
        FormClosed += (_, _) =>
        {
            try
            {
                logs.DevToolsProtocolEventReceived -= OnLog;
                core.WebResourceResponseReceived -= OnResponse;
            }
            catch { }
        };
        Shown += async (_, _) =>
        {
            Log(console, "Connected to " + core.DocumentTitle);
            Log(network, "Reload the page to record its requests.");
            input.Focus();
            try { await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}"); }
            catch (Exception ex) { Log(console, ex.Message); }
        };
        tabs.SelectedIndexChanged += async (_, _) =>
        {
            if (tabs.SelectedIndex == 2)
                source.Text = (await Eval("document.documentElement.outerHTML")).ReplaceLineEndings("\r\n");
        };
    }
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

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool IsZoomed(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    // Removes the Windows title bar (tabs take its place) while keeping resize borders and snapping.
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x83 && m.WParam != IntPtr.Zero && !full) // WM_NCCALCSIZE
        {
            int top = System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam, 4);
            base.WndProc(ref m);
            if (IsZoomed(Handle))
                top += GetSystemMetricsForDpi(33, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi);
            System.Runtime.InteropServices.Marshal.WriteInt32(m.LParam, 4, top);
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == 0x84 && m.Result == 1 && !full) // WM_NCHITTEST on the client area
        {
            var p = PointToClient(new Point(unchecked((int)(long)m.LParam)));
            if (p.Y < Dpi(5) && !IsZoomed(Handle)) m.Result = 12; // top edge
            else if (p.Y < strip.Height) m.Result = 2; // caption
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, black = 0;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));  // dark title bar
        DwmSetWindowAttribute(Handle, 35, ref black, sizeof(int)); // black caption (Windows 11)
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x27); // apply the new frame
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
        home = Glyph("", "Home", (_, _) => Active?.View.CoreWebView2?.NavigateToString(Pages.Start(store)));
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
        star.Size = new Size(Dpi(28), Dpi(28));
        LayoutBar();
    }

    internal static GraphicsPath Round(Rectangle r, int d)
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
        star.Location = new Point(omni.Width - star.Width - Dpi(8), (omni.Height - star.Height) / 2);
        addr.Width = Math.Max(40, omni.Width - star.Width - Dpi(30));
        addr.Location = new Point(Dpi(16), (omni.Height - addr.Height) / 2);
        using var path = Round(new Rectangle(0, 0, omni.Width, omni.Height), omni.Height);
        omni.Region = new Region(path);
    }

    Button Glyph(string glyph, string tip, EventHandler click)
    {
        var b = new RoundButton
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
            Renderer = new DarkRenderer(),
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
        Item("Downloads", "Ctrl+J", ShowDownloads);
        m.Items.Add(new ToolStripSeparator());
        Item("Print...", "Ctrl+P", Print);
        Item("Developer tools", "F12", OpenInspector);
        Item("Full screen", "F11", () => SetFullscreen(!full));
        m.Items.Add(new ToolStripSeparator());
        var priv = new ToolStripMenuItem("Privacy and security") { ForeColor = Theme.Text };
        var drop = (ToolStripDropDownMenu)priv.DropDown;
        drop.ShowImageMargin = false;
        drop.ShowCheckMargin = true;
        drop.BackColor = Theme.Bar;
        drop.Renderer = new DarkRenderer();
        DarkRenderer.RoundCorners(drop);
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
        DarkRenderer.RoundCorners(m);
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
        s.AreDevToolsEnabled = false; // replaces Edge DevTools with Hydrogen's own
        core.WebMessageReceived += (_, e) =>
        {
            try
            {
                var m = JsonSerializer.Deserialize<string[]>(e.WebMessageAsJson);
                if (m == null || m.Length != 3 || m[0] != Pages.Token) return;
                if (m[1] == "all") store.History.Clear();
                else store.History.RemoveAll(h => h.Url == m[2]);
                store.Save();
            }
            catch (JsonException) { }
        };
        core.DownloadStarting += (_, e) =>
        {
            e.Handled = true; // no Edge download popup
            downloads.Insert(0, e.DownloadOperation);
            ShowDownloads();
        };
        core.ContextMenuRequested += (_, e) => ShowContextMenu(t, e);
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
        wv.KeyDown += (_, e) =>
        {
            var key = e.KeyCode;
            bool ctrl = e.Control, shift = e.Shift;
            bool ours = key is Keys.F6 or Keys.F11 or Keys.F12 ||
                (ctrl && key is Keys.T or Keys.W or Keys.L or Keys.D or Keys.H or Keys.J or Keys.P or Keys.Tab) ||
                (ctrl && shift && key == Keys.I);
            if (!ours) return;
            e.Handled = true;
            BeginInvoke(new Action(() => HandleHotkey(key, ctrl, shift)));
        };
    }

    bool HandleHotkey(Keys k, bool ctrl, bool shift)
    {
        if (ctrl && k == Keys.T) { AddTab(null); addr.Focus(); return true; }
        if (ctrl && k == Keys.W) { if (Active != null) CloseTab(Active); return true; }
        if ((ctrl && k == Keys.L) || k == Keys.F6) { addr.Focus(); addr.SelectAll(); return true; }
        if (k == Keys.F12 || (ctrl && shift && k == Keys.I)) { OpenInspector(); return true; }
        if (ctrl && k == Keys.J) { ShowDownloads(); return true; }
        if (ctrl && k == Keys.P) { Print(); return true; }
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

    readonly List<CoreWebView2DownloadOperation> downloads = new();
    Form? downloadsWindow;

    void Print() => Active?.View.CoreWebView2?.ShowPrintUI(CoreWebView2PrintDialogKind.System);

    void OpenInspector()
    {
        if (Active?.View.CoreWebView2 is not { } c) return;
        try { new Inspector(c).Show(this); }
        catch (Exception ex) { MessageBox.Show("Developer tools failed to open:\n" + ex.Message, "Hydrogen"); }
    }

    void ShowDownloads()
    {
        if (downloadsWindow is { IsDisposed: false }) { downloadsWindow.Activate(); return; }
        var f = new Form { Text = "Downloads - Hydrogen", Size = new Size(Dpi(640), Dpi(360)), BackColor = Color.Black };
        var box = Inspector.Output();
        var timer = new System.Windows.Forms.Timer { Interval = 700, Enabled = true };
        void Refresh()
        {
            var text = downloads.Count == 0 ? "No downloads this session." : string.Join("\r\n\r\n", downloads.Select(d =>
            {
                try { return $"{System.IO.Path.GetFileName(d.ResultFilePath)}  -  {d.State}  {d.BytesReceived / 1048576.0:0.0} MB\r\n{d.ResultFilePath}"; }
                catch { return "(tab closed)"; }
            }));
            if (box.Text != text) box.Text = text;
        }
        timer.Tick += (_, _) => Refresh();
        f.FormClosed += (_, _) => timer.Dispose();
        f.Controls.Add(box);
        Refresh();
        downloadsWindow = f;
        f.Show(this);
    }

    void ShowContextMenu(BrowserTab t, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var keep = new[] { "back", "forward", "reload", "openLinkInNewWindow", "copyLinkLocation", "saveLinkAs",
            "copyImage", "saveImageAs", "undo", "redo", "cut", "copy", "paste", "selectAll", "saveAs" };
        var deferral = e.GetDeferral();
        e.Handled = true;
        var m = new ContextMenuStrip
        {
            Renderer = new DarkRenderer(), BackColor = Color.Black, ShowImageMargin = false,
        };
        foreach (var item in e.MenuItems.Where(i => keep.Contains(i.Name)))
        {
            var id = item.CommandId;
            var it = new ToolStripMenuItem(item.Label) { ForeColor = Theme.Text, Enabled = item.IsEnabled };
            it.Click += (_, _) => e.SelectedCommandId = id;
            m.Items.Add(it);
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("Developer tools", null, (_, _) => OpenInspector()) { ForeColor = Theme.Text });
        DarkRenderer.RoundCorners(m);
        m.Closed += (_, _) => BeginInvoke(new Action(deferral.Complete));
        m.Show(t.View, e.Location);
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
