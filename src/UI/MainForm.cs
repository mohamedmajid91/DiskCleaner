using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net.Http;
using System.Runtime.InteropServices;
using DiskCleaner.Core;
using DiskCleaner.Services;

namespace DiskCleaner.UI;

public partial class MainForm : Form
{
    private readonly AppSettings _settings;
    private readonly List<CleanCategory> _cats = Cleaner.Build();
    // فئات التنظيف: قائمة بمربعات اختيار (تنعكس صح بالعربي، بعكس لوحة التمرير القديمة)
    private readonly Dictionary<string, ListViewItem> _checks = new();
    private readonly Dictionary<string, ListViewItem.ListViewSubItem> _sizeLabels = new();
    private ListView _catList = null!;
    private HashSet<string> _catUnchecked = new();        // الفئات اللي المستخدم شال علامتها (المصدر الوحيد للحفظ والتنظيف)
    // true لحد ما النافذة تظهر، وأثناء تغيير اللغة: القائمة ترسل ItemChecked وهي بعدها تنبني،
    // وقراءة Checked وقتها ترمي استثناء (index -1)، فما نحفظ الإعدادات بهالفترة
    private bool _loadingSettings = true;
    private readonly Dictionary<string, long> _sizes = new();

    // الهيكل الجديد
    private Panel _titleBar = null!, _sidebar = null!, _content = null!;
    private Label _titleLbl = null!, _credit = null!, _lblDevBy = null!;
    private Button _btnMin = null!, _btnMax = null!, _btnClose = null!, _btnLang = null!;
    private LinkLabel _lnkUpdate = null!;
    private readonly List<(Button nav, Panel panel, string key)> _sections = new();

    // أقسام (لوحات)
    private Panel _tpDashboard = null!, _tpClean = null!, _tpLarge = null!, _tpDup = null!, _tpUninstall = null!,
                 _tpStartup = null!, _tpProc = null!, _tpSched = null!, _tpHistory = null!, _tpUsers = null!,
                 _tpServices = null!, _tpTasks = null!, _tpForce = null!;

    // عناصر تبويب التنظيف
    private Panel _ramBar = null!, _cpuBar = null!, _chart = null!;
    private Label _info = null!, _total = null!, _status = null!;
    private Button _btnAnalyze = null!, _btnClean = null!, _btnRam = null!;
    private CheckBox _chkAuto = null!, _chkRestore = null!;
    private DarkProgress _progress = null!;
    private bool _cleanBusy;

    // اللوحة الرئيسية
    private Label _cardDiskVal = null!, _cardRamVal = null!, _cardCpuVal = null!, _cardFreedVal = null!;
    private Panel _cpuGraph = null!;
    private Label _cpuInfoLbl = null!;
    private Button _btnBoost = null!;
    private readonly List<int> _cpuHistory = new();
    private int _highLoadStreak;
    private string? _prevScheme;
    private bool _boosted;

    private NotifyIcon _tray = null!;
    private ToolStripMenuItem _miShow = null!, _miRam = null!, _miExit = null!;
    private System.Windows.Forms.Timer _ramTimer = null!, _cpuTimer = null!;

    private int _ramPct, _cpuPct;
    private bool _analyzed;
    private long _lastTotal;

    // القائمة الجانبية + اللوحة الرئيسية
    private Label _lblVer = null!;
    private Panel _drivesPanel = null!;
    private List<DriveInfo> _drives = new();
    private DateTime _drivesAt = DateTime.MinValue;
    private double _totalFreed;
    private string _cpuName = "", _winName = "";
    private readonly HashSet<Panel> _loaded = new();      // أقسام انحمّلت قائمتها أول مرة
    private EventWaitHandle? _showEvent;

    /// <summary>تحرير الرام التلقائي يشتغل بس إذا الاستخدام وصل لهالنسبة (التحرير الدائم يبطّئ الجهاز).</summary>
    private const int AutoRamThreshold = 85;

    // Win32 للسحب وتغيير الحجم
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ReleaseCapture();
    [LibraryImport("user32.dll")] private static partial IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public MainForm()
    {
        _settings = AppSettings.Load();
        Loc.Lang = _settings.Lang;
        _totalFreed = History.TotalFreedGb();
        _cpuName = SystemInfo.CpuName();
        _winName = SystemInfo.WindowsVersion();
        BuildUi();
        ApplySettings();
        ApplyLanguage();
        Shown += async (_, _) => { ApplyLanguage(); _loadingSettings = false; ShowSection(0); await CheckUpdate(announce: false); };

        // إذا المستخدم فتح البرنامج مرة ثانية، النسخة الثانية تطلب من هذي تظهر (Program.cs)
        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => { if (IsHandleCreated) BeginInvoke(ShowApp); }, null, -1, false);
        }
        catch (Exception ex) { Logger.Log($"Show event failed: {ex.Message}"); }
    }

    // ===================== الهيكل =====================
    private void BuildUi()
    {
        Text = "Disk & RAM Cleaner";
        ClientSize = new Size(920, 660);
        MinimumSize = new Size(860, 660);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Theme.Dark; ForeColor = Theme.TextCol; Font = Theme.Main;
        try { Icon = Icon.ExtractAssociatedIcon(App.ExePath); } catch { }

        // ---- شريط العنوان المخصّص ----
        _titleBar = new Panel { Location = new(0, 0), Size = new(920, 46), Dock = DockStyle.Top };
        _titleBar.Paint += (_, e) =>
        {
            var r = _titleBar.ClientRectangle; if (r.Width <= 0) return;
            using (var b = new SolidBrush(Theme.TitleBar)) e.Graphics.FillRectangle(b, r);
            using (var a = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(a, 0, r.Height - 2, r.Width, 2);
        };
        _titleBar.MouseDown += TitleDrag;
        _titleBar.MouseDoubleClick += (_, _) => ToggleMaximize();
        Controls.Add(_titleBar);

        // UseMnemonic = false: بدونها علامة & تختفي ("Disk  RAM Cleaner")
        _titleLbl = new Label { Text = "Disk & RAM Cleaner", Font = new Font("Segoe UI", 13F, FontStyle.Bold), UseMnemonic = false,
            ForeColor = Color.White, BackColor = Color.Transparent, Location = new(16, 9), Size = new(360, 28) };
        _titleLbl.MouseDown += TitleDrag;
        _titleBar.Controls.Add(_titleLbl);

        _btnClose = WinBtn("\u2715", Color.FromArgb(210, 70, 70));
        _btnMax   = WinBtn("\u25A1", Theme.GrayH);
        _btnMin   = WinBtn("\u2014", Theme.GrayH);
        _btnClose.Click += (_, _) => Close();
        _btnMax.Click   += (_, _) => ToggleMaximize();
        _btnMin.Click   += (_, _) => WindowState = FormWindowState.Minimized;
        _titleBar.Controls.AddRange(new Control[] { _btnMin, _btnMax, _btnClose });
        LayoutWinButtons();
        _titleBar.Resize += (_, _) => { LayoutWinButtons(); _titleBar.Invalidate(); };

        // ---- القائمة الجانبية ----
        _sidebar = new Panel { Location = new(0, 46), Size = new(180, 614), Dock = DockStyle.Left, BackColor = Theme.Panel };
        Controls.Add(_sidebar);

        // ---- منطقة المحتوى ----
        _content = new Panel { BackColor = Theme.Dark, Dock = DockStyle.Fill };
        Controls.Add(_content);

        // أنشئ الأقسام
        _tpDashboard = NewSection(); _tpClean = NewSection(); _tpLarge = NewSection(); _tpDup = NewSection();
        _tpUninstall = NewSection(); _tpStartup = NewSection(); _tpProc = NewSection(); _tpUsers = NewSection();
        _tpServices = NewSection(); _tpTasks = NewSection(); _tpSched = NewSection(); _tpHistory = NewSection();
        _tpForce = NewSection();

        BuildDashboard(_tpDashboard);
        BuildCleanTab(_tpClean);
        BuildLargeTab(_tpLarge);
        BuildDuplicatesTab(_tpDup);
        BuildForceDeleteTab(_tpForce);
        BuildUninstallTab(_tpUninstall);
        BuildStartupTab(_tpStartup);
        BuildProcessTab(_tpProc);
        BuildUsersTab(_tpUsers);
        BuildServicesTab(_tpServices);
        BuildTasksTab(_tpTasks);
        BuildScheduleTab(_tpSched);
        BuildHistoryTab(_tpHistory);

        // أزرار التنقّل
        AddNav("tabDashboard", _tpDashboard);
        AddNav("tabClean",     _tpClean);
        AddNav("tabLarge",     _tpLarge);
        AddNav("tabDup",       _tpDup);
        AddNav("tabForce",     _tpForce);
        AddNav("tabUninstall", _tpUninstall);
        AddNav("tabStartup",   _tpStartup);
        AddNav("tabProc",      _tpProc);
        AddNav("tabServices",  _tpServices);
        AddNav("tabTasks",     _tpTasks);
        AddNav("tabUsers",     _tpUsers);
        AddNav("tabSchedule",  _tpSched);
        AddNav("tabHistory",   _tpHistory);

        // أسفل القائمة: اللغة + التحديث + الإصدار (مواقعها تنحسب بـ LayoutSidebar حسب ارتفاع النافذة)
        _btnLang = new Button { Size = new(150, 30), FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Gray, ForeColor = Theme.TextCol, Font = Theme.Main, Cursor = Cursors.Hand };
        _btnLang.FlatAppearance.BorderSize = 0;
        _btnLang.Click += (_, _) => { Loc.Lang = Loc.Lang == "ar" ? "en" : "ar"; ApplyLanguage(); SaveSettings(); };
        _sidebar.Controls.Add(_btnLang);

        _lnkUpdate = new LinkLabel { LinkColor = Theme.Link, ActiveLinkColor = Theme.AccentH, Font = Theme.Main, Size = new(160, 20) };
        _lnkUpdate.LinkClicked += async (_, _) => await CheckUpdate();
        _sidebar.Controls.Add(_lnkUpdate);

        _lblDevBy = new Label { ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8F), Size = new(160, 15) };
        _credit = new Label { Text = "Mohammed Majid", ForeColor = Theme.TextCol, Font = new Font("Segoe UI", 10.5F, FontStyle.Bold), Size = new(160, 22) };
        _lblVer = new Label { Text = $"v{App.Version}", ForeColor = Theme.Accent, Font = new Font("Segoe UI", 8F, FontStyle.Bold), Size = new(160, 15) };
        _sidebar.Controls.AddRange(new Control[] { _lblDevBy, _credit, _lblVer });
        _sidebar.Resize += (_, _) => LayoutSidebar();
        LayoutSidebar();

        // مؤقتات: تحرير الرام التلقائي يفحص كل 5 دقائق ويحرّر بس إذا الاستخدام عالي
        _ramTimer = new System.Windows.Forms.Timer { Interval = 300000 };
        _ramTimer.Tick += async (_, _) =>
        {
            if (SystemInfo.GetRam().usedPct < AutoRamThreshold) return;
            await Task.Run(DiskCleaner.Core.NativeMemory.FreeAll);
            UpdateHeader(); _status.Text = $"{Loc.T("ramDone")} @ {DateTime.Now:HH:mm}"; Logger.Log("Auto RAM free (high usage)");
            if (!Visible) _tray.ShowBalloonTip(1500, "Disk & RAM Cleaner", Loc.T("ramDone"), ToolTipIcon.Info);
        };
        _cpuTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _cpuTimer.Tick += (_, _) =>
        {
            _cpuPct = SystemInfo.GetCpuUsage(); _cpuBar.Invalidate();
            _cpuHistory.Add(_cpuPct); if (_cpuHistory.Count > 120) _cpuHistory.RemoveAt(0);
            if (_tpDashboard.Visible) { _cpuGraph.Invalidate(); RefreshDashboard(); }
            if (_cpuPct >= 90) { _highLoadStreak++; if (_highLoadStreak == 6 && !Visible) _tray.ShowBalloonTip(2500, "Disk & RAM Cleaner", $"{Loc.T("cpuHigh")} ({_cpuPct}%)", ToolTipIcon.Warning); }
            else _highLoadStreak = 0;
        };
        _cpuTimer.Start();

        BuildTray();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) { Hide(); _tray.ShowBalloonTip(1500, "Disk & RAM Cleaner", Loc.T("trayMin"), ToolTipIcon.Info); } };
        FormClosing += (_, _) => { SaveSettings(); Logger.Log("Closed"); try { _cpuTimer.Stop(); _tray.Visible = false; _tray.Dispose(); } catch { } };

        // ترتيب الإرساء: العنوان يمتد بعرض النافذة كامل فوق القائمة والمحتوى
        Controls.SetChildIndex(_content, 0);
        Controls.SetChildIndex(_sidebar, 1);
        Controls.SetChildIndex(_titleBar, 2);
    }

    private Panel NewSection()
    {
        // حجم صريح مطابق لمنطقة المحتوى حتى تُحسب مراجع الإرساء (Anchor) بشكل صحيح
        var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Dark, Visible = false, Size = new Size(740, 614), Padding = new Padding(16, 12, 16, 12) };
        _content.Controls.Add(p);
        return p;
    }

    private void AddNav(string key, Panel panel)
    {
        int idx = _sections.Count;
        var b = new Button { Size = new(180, 33), FlatStyle = FlatStyle.Flat, UseMnemonic = false,   // "Users & Groups"
            BackColor = Theme.Panel, ForeColor = Theme.Muted, Font = Theme.Main, Cursor = Cursors.Hand,
            TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(18, 0, 0, 0) };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Theme.GrayH;
        int captured = idx;
        b.Click += (_, _) => ShowSection(captured);
        _sidebar.Controls.Add(b);
        _sections.Add((b, panel, key));
    }

    /// <summary>
    /// يرتّب القائمة الجانبية حسب ارتفاعها الفعلي: الأجزاء السفلية تلتصق بالأسفل، وأزرار الأقسام تتقلّص
    /// إذا المساحة ما تكفي (قبل كان زر اللغة يختفي تحت القائمة على بعض الشاشات).
    /// </summary>
    private void LayoutSidebar()
    {
        int h = _sidebar.ClientSize.Height;
        if (h <= 0 || _lblVer == null) return;
        _lblVer.Location    = new(15, h - 24);
        _credit.Location    = new(15, _lblVer.Top - 23);
        _lblDevBy.Location  = new(15, _credit.Top - 15);
        _lnkUpdate.Location = new(15, _lblDevBy.Top - 30);
        _btnLang.Location   = new(15, _lnkUpdate.Top - 36);

        int n = Math.Max(1, _sections.Count);
        int step = Math.Clamp((_btnLang.Top - 8) / n, 26, 40);
        for (int i = 0; i < _sections.Count; i++)
        {
            _sections[i].nav.Location = new(0, i * step);
            _sections[i].nav.Size = new(_sidebar.ClientSize.Width, step - 2);
        }
    }

    private void ShowSection(int index)
    {
        for (int i = 0; i < _sections.Count; i++)
        {
            bool on = i == index;
            _sections[i].panel.Visible = on;
            _sections[i].nav.BackColor = on ? Theme.Accent : Theme.Panel;
            _sections[i].nav.ForeColor = on ? Color.White : Theme.Muted;
        }
        if (index < 0 || index >= _sections.Count) return;
        var panel = _sections[index].panel;
        panel.BringToFront();
        if (panel == _tpDashboard) { _drivesAt = DateTime.MinValue; RefreshDashboard(); }
        if (panel == _tpProc) RefreshPowerName();

        // أول مرة يفتح القسم: نحمّل القائمة تلقائياً بدل ما تبقى فارغة لحد ما يضغط "تحديث"
        if (_loaded.Add(panel))
        {
            if (panel == _tpStartup) RefreshStartup();
            else if (panel == _tpProc) RefreshProc();
            else if (panel == _tpServices) RefreshSvc();
            else if (panel == _tpTasks) RefreshTasks();
            else if (panel == _tpUsers) _ = RefreshUsers();
            else if (panel == _tpUninstall) _ = RefreshApps();
        }
    }

    private Button WinBtn(string text, Color hover)
    {
        var b = new Button { Size = new(46, 46), Text = text, FlatStyle = FlatStyle.Flat, BackColor = Color.Transparent,
            ForeColor = Color.White, Font = new Font("Segoe UI", 11F), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = hover;
        return b;
    }
    private void LayoutWinButtons()
    {
        int w = _titleBar.ClientSize.Width;
        _btnClose.Location = new(w - 46, 0);
        _btnMax.Location = new(w - 92, 0);
        _btnMin.Location = new(w - 138, 0);
    }
    private void TitleDrag(object? s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessageW(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION
    }
    private void ToggleMaximize()
    {
        if (WindowState == FormWindowState.Normal) { MaximizedBounds = Screen.FromHandle(Handle).WorkingArea; WindowState = FormWindowState.Maximized; }
        else WindowState = FormWindowState.Normal;
    }

    // تغيير الحجم من الحواف (نافذة بلا إطار)
    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x84;
        if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
        {
            base.WndProc(ref m);
            int x = (short)(m.LParam.ToInt64() & 0xFFFF);
            int y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
            var p = PointToClient(new Point(x, y));
            const int g = 6; int w = ClientSize.Width, h = ClientSize.Height;
            bool l = p.X <= g, r = p.X >= w - g, t = p.Y <= g, bo = p.Y >= h - g;
            if (t && l) m.Result = (IntPtr)13; else if (t && r) m.Result = (IntPtr)14;
            else if (bo && l) m.Result = (IntPtr)16; else if (bo && r) m.Result = (IntPtr)17;
            else if (l) m.Result = (IntPtr)10; else if (r) m.Result = (IntPtr)11;
            else if (t) m.Result = (IntPtr)12; else if (bo) m.Result = (IntPtr)15;
            return;
        }
        base.WndProc(ref m);
    }

    // ===================== اللوحة الرئيسية =====================
    private void BuildDashboard(Panel tp)
    {
        var head = new Label { Text = "", Font = new Font("Segoe UI", 16F, FontStyle.Bold), ForeColor = Theme.TextCol, UseMnemonic = false,
            Location = new(4, 4), Size = new(600, 34), Name = "dashHead" };
        tp.Controls.Add(head);

        _cardDiskVal  = AddCard(tp, 4, 52, Theme.Accent, "cardDisk", out _);
        _cardRamVal   = AddCard(tp, 250, 52, Color.FromArgb(45,140,110), "cardRam", out _);
        _cardCpuVal   = AddCard(tp, 4, 168, Color.FromArgb(84,158,168), "cardCpu", out _);
        _cardFreedVal = AddCard(tp, 250, 168, Color.FromArgb(205,160,60), "cardFreed", out _);

        // رسم بياني حيّ للمعالج
        _cpuGraph = new Panel { Location = new(500, 52), Size = new(232, 220), BackColor = Theme.Panel };
        _cpuGraph.Paint += CpuGraph_Paint;
        _cpuGraph.Resize += (_, _) => _cpuGraph.Invalidate();
        tp.Controls.Add(_cpuGraph);

        _cpuInfoLbl = new Label { ForeColor = Theme.Muted, Font = Theme.Main, Location = new(4, 284), Size = new(728, 22) };
        tp.Controls.Add(_cpuInfoLbl);

        _btnBoost = MakeBtn(4, 316, 300, Color.FromArgb(45,140,110), Color.FromArgb(56,160,126)); _btnBoost.Name = "dashBoost";
        _btnBoost.Click += async (_, _) => await RunBoost();
        var bRam = MakeBtn(312, 316, 200, Theme.Purple, Theme.PurpleH); bRam.Name = "dashRam";
        bRam.Click += async (_, _) => await RunFreeRam();
        var bClean = MakeBtn(520, 316, 210, Theme.Accent, Theme.AccentH); bClean.Name = "dashClean";
        bClean.Click += (_, _) => ShowSection(1);
        tp.Controls.AddRange(new Control[] { _btnBoost, bRam, bClean });

        // الأقراص: المساحة المستخدمة لكل قرص (كانت المساحة تحت فارغة)
        _drivesPanel = new Panel { Location = new(4, 372), Size = new(728, 230), BackColor = Theme.Panel,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        _drivesPanel.Paint += DrivesPanel_Paint;
        _drivesPanel.Resize += (_, _) => _drivesPanel.Invalidate();
        tp.Controls.Add(_drivesPanel);
    }

    private void DrivesPanel_Paint(object? sender, PaintEventArgs e)
    {
        // الرسم داخل اللوحة ما ينعكس تلقائياً بالعربي، فنعكسه هنا: الاسم يمين، المعلومات يسار، والشريط يتعبّى من اليمين
        var g = e.Graphics; int w = _drivesPanel.ClientSize.Width;
        if (w <= 0) return;
        bool rtl = Loc.IsRtl;
        using var title = new Font("Segoe UI", 9F, FontStyle.Bold);
        using var small = new Font("Segoe UI", 9F);
        var start = TextFlags(TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        var end   = TextFlags(TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis, alignEnd: true);
        TextRenderer.DrawText(g, Loc.T("drives"), title, new Rectangle(14, 8, w - 28, 22), Theme.Muted, start);

        int y = 38;
        foreach (var d in _drives)
        {
            long total, free; string label;
            try { total = d.TotalSize; free = d.AvailableFreeSpace; label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.Name : $"{d.Name}  {d.VolumeLabel}"; }
            catch { continue; }
            if (total <= 0) continue;
            double used = 1.0 - (double)free / total;
            string info = string.Format(Loc.T("freeOf"), Theme.FormatSize(free), Theme.FormatSize(total));
            var nameRect = new Rectangle(rtl ? w / 2 : 14, y, w / 2 - 14, 20);
            var infoRect = new Rectangle(rtl ? 14 : w / 2, y, w / 2 - 14, 20);
            TextRenderer.DrawText(g, Theme.Ltr(label), small, nameRect, Theme.TextCol, start);
            TextRenderer.DrawText(g, info, small, infoRect, Theme.Muted, end);
            var bar = new Rectangle(14, y + 22, w - 28, 8);
            using (var bg = new SolidBrush(Theme.Gray)) g.FillRectangle(bg, bar);
            var col = used < 0.75 ? Theme.Accent : used < 0.9 ? Color.FromArgb(230, 160, 40) : Color.FromArgb(215, 70, 70);
            int fw = (int)(bar.Width * used);
            using (var fb = new SolidBrush(col)) g.FillRectangle(fb, rtl ? bar.Right - fw : bar.Left, bar.Top, fw, bar.Height);
            y += 44;
            if (y > _drivesPanel.ClientSize.Height - 30) break;
        }
    }

    private Label AddCard(Panel parent, int x, int y, Color accent, string titleName, out Label title)
    {
        var card = new Panel { Location = new(x, y), Size = new(236, 104), BackColor = Theme.Panel };
        var strip = new Panel { Location = new(0, 0), Size = new(5, 104), BackColor = accent };
        title = new Label { Name = titleName, ForeColor = Theme.Muted, Font = Theme.Main, Location = new(18, 16), Size = new(210, 22) };
        var val = new Label { ForeColor = Theme.TextCol, Font = new Font("Segoe UI", 22F, FontStyle.Bold), Location = new(16, 44), Size = new(214, 44) };
        card.Controls.AddRange(new Control[] { strip, title, val });
        parent.Controls.Add(card);
        return val;
    }

    /// <summary>
    /// اتجاه النص للرسم اليدوي (TextRenderer): بالعربي من اليمين ومحاذاة البداية يمين.
    /// <paramref name="alignEnd"/> = محاذاة نهاية السطر (يسار بالعربي، يمين بالإنجليزي).
    /// </summary>
    private static TextFormatFlags TextFlags(TextFormatFlags extra, bool alignEnd = false)
    {
        bool right = Loc.IsRtl ^ alignEnd;
        return extra | (right ? TextFormatFlags.Right : TextFormatFlags.Left) | (Loc.IsRtl ? TextFormatFlags.RightToLeft : 0);
    }

    private void RefreshDashboard()
    {
        _cardDiskVal.Text = Theme.Gb(SystemInfo.GetFreeGB());
        var r = SystemInfo.GetRam();
        _cardRamVal.Text = $"{r.usedPct}%";
        _cardCpuVal.Text = $"{_cpuPct}%";
        _cardFreedVal.Text = Theme.Gb(_totalFreed, "N1");
        var up = SystemInfo.Uptime();
        string upText = up.TotalDays >= 1 ? $"{(int)up.TotalDays}{Loc.T("dayShort")} {up.Hours}{Loc.T("hourShort")}" : $"{up.Hours}{Loc.T("hourShort")} {up.Minutes}{Loc.T("minShort")}";
        // الأجزاء الإنجليزية محمية باتجاه يسار-يمين حتى ما تتلخبط الجملة بالعربي
        _cpuInfoLbl.Text = $"{Theme.Ltr(_cpuName)}  ·  {Theme.Rtl($"{Environment.ProcessorCount} {Loc.T("cores")}")}  ·  {Theme.Ltr(_winName)}  ·  {Theme.Rtl($"{Loc.T("uptime")} {upText}")}";

        // الأقراص كل 30 ثانية بس (قراءتها أبطأ من الرام/المعالج)
        if ((DateTime.Now - _drivesAt).TotalSeconds >= 30)
        {
            _drivesAt = DateTime.Now;
            _drives = SystemInfo.FixedDrives().ToList();
            _drivesPanel.Invalidate();
        }
    }

    private void CpuGraph_Paint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics; int w = _cpuGraph.ClientSize.Width, h = _cpuGraph.ClientSize.Height;
        if (w <= 0 || h <= 0) return;
        using (var bg = new SolidBrush(Theme.Panel)) g.FillRectangle(bg, 0, 0, w, h);
        using (var grid = new Pen(Color.FromArgb(60, 64, 72))) for (int i = 1; i < 4; i++) { int gy = h * i / 4; g.DrawLine(grid, 0, gy, w, gy); }
        using (var f = new Font("Segoe UI", 8F, FontStyle.Bold))
            TextRenderer.DrawText(g, $"{Loc.T("cpuHistory")}  {Theme.Ltr($"{_cpuPct}%")}", f, new Rectangle(6, 4, w - 12, 18), Theme.Muted, TextFlags(TextFormatFlags.VerticalCenter));
        if (_cpuHistory.Count < 2) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int n = _cpuHistory.Count; var pts = new PointF[n];
        for (int i = 0; i < n; i++) { float x = (float)i / (n - 1) * (w - 4) + 2; float y = h - 2 - (_cpuHistory[i] / 100f * (h - 26)); pts[i] = new PointF(x, y); }
        using var pen = new Pen(Theme.Accent, 2f); g.DrawLines(pen, pts);
    }

    // ===================== تبويب التنظيف =====================
    private void BuildCleanTab(Panel tp)
    {
        var wideLR = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        _info = new Label { ForeColor = Theme.Muted, Location = new(4, 4), Size = new(724, 20), Anchor = wideLR };
        tp.Controls.Add(_info);

        _ramBar = new Panel { Location = new(4, 28), Size = new(724, 18), Anchor = wideLR };
        _ramBar.Paint += RamBar_Paint; _ramBar.Resize += (_, _) => _ramBar.Invalidate();
        tp.Controls.Add(_ramBar);

        _cpuBar = new Panel { Location = new(4, 48), Size = new(724, 18), Anchor = wideLR };
        _cpuBar.Paint += CpuBar_Paint; _cpuBar.Resize += (_, _) => _cpuBar.Invalidate();
        tp.Controls.Add(_cpuBar);

        _catList = MakeList(4, 72, 724, 216);
        _catList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _catList.CheckBoxes = true; _catList.HeaderStyle = ColumnHeaderStyle.None;
        var colName = _catList.Columns.Add("", 520);
        var colSize = _catList.Columns.Add("", 170, HorizontalAlignment.Right);
        _catList.Resize += (_, _) => colName.Width = Math.Max(120, _catList.ClientSize.Width - colSize.Width - 4);
        tp.Controls.Add(_catList);
        foreach (var c in _cats)
        {
            var it = new ListViewItem(c.Name(Loc.Lang)) { Checked = true, UseItemStyleForSubItems = false, Tag = c.Key };
            var size = it.SubItems.Add("--"); size.ForeColor = Theme.Muted;
            _catList.Items.Add(it);
            _checks[c.Key] = it; _sizeLabels[c.Key] = size;
        }
        // القائمة تنبني أول مرة يفتح القسم (وتنعاد عند تغيير اللغة) وترسل ItemChecked لكل عنصر وقتها،
        // وقراءة باقي العناصر بهاللحظة ترمي استثناء. فنقرا العنصر نفسه بس، ونحفظ إذا تغيّر فعلاً.
        // وقت التحليل والتنظيف القائمة تبقى مفعلة (المعطلة يرسمها ويندوز بيضاء) بس ما تتغير اختياراتها
        _catList.ItemCheck += (_, e) => { if (_cleanBusy) e.NewValue = e.CurrentValue; };
        _catList.ItemChecked += (_, e) =>
        {
            if (e.Item.Tag is not string key) return;
            bool chk; try { chk = e.Item.Checked; } catch { return; }
            bool changed = chk ? _catUnchecked.Remove(key) : _catUnchecked.Add(key);
            if (changed && !_loadingSettings) SaveSettings();
        };

        _total = new Label { Font = Theme.Bold, ForeColor = Theme.AccentH, Location = new(4, 296), Size = new(724, 22),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        tp.Controls.Add(_total);

        _chart = new Panel { Location = new(4, 322), Size = new(724, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        _chart.Paint += Chart_Paint; _chart.Resize += (_, _) => _chart.Invalidate();
        tp.Controls.Add(_chart);

        _progress = new DarkProgress { Location = new(4, 348), Size = new(724, 14), Visible = false,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        tp.Controls.Add(_progress);

        _status = new Label { ForeColor = Theme.Muted, Location = new(4, 366), Size = new(724, 20),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        tp.Controls.Add(_status);

        _btnAnalyze = MakeBtn(4, 392, 210, Theme.Gray, Theme.GrayH);
        _btnClean   = MakeBtn(224, 392, 220, Theme.Accent, Theme.AccentH);
        _btnRam     = MakeBtn(454, 392, 230, Theme.Purple, Theme.PurpleH);
        foreach (var b in new[] { _btnAnalyze, _btnClean, _btnRam }) b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _btnAnalyze.Click += async (_, _) => await RunAnalyze();
        _btnClean.Click   += async (_, _) => await RunClean();
        _btnRam.Click     += async (_, _) => await RunFreeRam();
        tp.Controls.AddRange(new Control[] { _btnAnalyze, _btnClean, _btnRam });

        _chkAuto = new CheckBox { ForeColor = Theme.TextCol, Font = Theme.Main, Location = new(4, 444), Size = new(680, 22), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _chkAuto.CheckedChanged += Auto_Changed;
        tp.Controls.Add(_chkAuto);
        _chkRestore = new CheckBox { ForeColor = Theme.TextCol, Font = Theme.Main, Location = new(4, 470), Size = new(680, 22), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _chkRestore.CheckedChanged += (_, _) => SaveSettings();
        tp.Controls.Add(_chkRestore);
    }

    // ===================== أدوات مشتركة =====================
    private Button MakeBtn(int x, int y, int w, Color baseCol, Color hover)
    {
        var b = new Button { Size = new(w, 42), Location = new(x, y), FlatStyle = FlatStyle.Flat, BackColor = baseCol,
            ForeColor = Color.White, Font = Theme.Bold, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0;
        b.MouseEnter += (_, _) => b.BackColor = hover;
        b.MouseLeave += (_, _) => b.BackColor = baseCol;
        return b;
    }
    private static ListView MakeList(int x, int y, int w, int h)
    {
        var lv = new ListView { Location = new(x, y), Size = new(w, h), View = View.Details, FullRowSelect = true,
            BackColor = Theme.Panel, ForeColor = Theme.TextCol, BorderStyle = BorderStyle.FixedSingle };
        Theme.DarkList(lv);   // رؤوس الأعمدة كانت بيضاء
        return lv;
    }

    private void BuildTray()
    {
        var ctx = new ContextMenuStrip();
        _miShow = new ToolStripMenuItem("Show app", null, (_, _) => ShowApp());
        _miRam  = new ToolStripMenuItem("Free RAM now", null, async (_, _) =>
        {
            await Task.Run(DiskCleaner.Core.NativeMemory.FreeAll);
            _ramPct = SystemInfo.GetRam().usedPct; _ramBar.Invalidate();
            _tray.ShowBalloonTip(1500, "Disk & RAM Cleaner", Loc.T("ramDone"), ToolTipIcon.Info);
        });
        _miExit = new ToolStripMenuItem("Exit", null, (_, _) => Close());
        ctx.Items.AddRange(new ToolStripItem[] { _miShow, _miRam, new ToolStripSeparator(), _miExit });
        _tray = new NotifyIcon { Icon = Icon ?? SystemIcons.Application, Text = "Disk & RAM Cleaner", Visible = true, ContextMenuStrip = ctx };
        _tray.DoubleClick += (_, _) => ShowApp();
    }
    private void ShowApp() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    // ===================== الرسوم =====================
    private void RamBar_Paint(object? sender, PaintEventArgs e) => DrawBar(e, _ramBar, _ramPct, "RAM", _ramPct < 70 ? Color.FromArgb(0,180,120) : _ramPct < 88 ? Color.FromArgb(230,160,40) : Color.FromArgb(215,70,70));
    private void CpuBar_Paint(object? sender, PaintEventArgs e) => DrawBar(e, _cpuBar, _cpuPct, "CPU", _cpuPct < 60 ? Color.FromArgb(0,170,200) : _cpuPct < 85 ? Color.FromArgb(230,160,40) : Color.FromArgb(215,70,70));
    private static void DrawBar(PaintEventArgs e, Panel bar, int pct, string label, Color col)
    {
        int w = bar.ClientSize.Width, h = bar.ClientSize.Height; if (w <= 0 || h <= 0) return;
        var g = e.Graphics;
        using (var bg = new SolidBrush(Theme.Gray)) g.FillRectangle(bg, 0, 0, w, h);
        int fw = w * pct / 100;
        if (fw > 0) using (var fb = new SolidBrush(col)) g.FillRectangle(fb, 0, 0, fw, h);
        using var f = new Font("Segoe UI", 8F, FontStyle.Bold);
        using var tb = new SolidBrush(Color.White);
        g.DrawString($"{label}  {pct}%", f, tb, 6, 1);
    }

    private void Chart_Paint(object? sender, PaintEventArgs e)
    {
        int w = _chart.ClientSize.Width, h = _chart.ClientSize.Height; if (w <= 0 || h <= 0) return;
        var g = e.Graphics;
        using (var bg = new SolidBrush(Theme.Gray)) g.FillRectangle(bg, 0, 0, w, h);
        if (!_analyzed || _lastTotal <= 0) return;
        double x = 0; int idx = 0;
        foreach (var c in _cats)
        {
            long sz = _sizes.TryGetValue(c.Key, out var v) ? v : 0;
            if (sz > 0) { double seg = (double)w * sz / _lastTotal; using var b = new SolidBrush(Theme.Palette[idx % Theme.Palette.Length]); g.FillRectangle(b, (int)x, 0, Math.Max(1, (int)seg), h); x += seg; }
            idx++;
        }
    }

    // ===================== اللغة =====================
    private void UpdateHeader()
    {
        var (pct, freeGb) = SystemInfo.GetRam();
        _ramPct = pct;
        _info.Text = $"{Loc.T("diskFree")} {Theme.Gb(SystemInfo.GetFreeGB())}    |    {Loc.T("ramUsed")} {pct}%  ({Loc.T("free")} {Theme.Gb(freeGb)})";
        _ramBar.Invalidate();
    }

    private void ApplyLanguage()
    {
        // تغيير الاتجاه يعيد إنشاء القوائم (ItemChecked يشتغل وهي تنبني): لا نحفظ أثناءه
        bool wasLoading = _loadingSettings; _loadingSettings = true;
        SuspendLayout();
        RightToLeft = Loc.IsRtl ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = Loc.IsRtl;
        // القوائم ما تنعكس مع النافذة: بدون هذا أول عمود ومربعات الاختيار تبقى يسار بالعربي
        foreach (var lv in AllControls(this).OfType<ListView>()) lv.RightToLeftLayout = Loc.IsRtl;
        _titleLbl.Text = Loc.T("title");
        _btnLang.Text = Loc.T("langBtn"); _lnkUpdate.Text = Loc.T("checkUpdate"); _lblDevBy.Text = Loc.T("developedBy");
        foreach (var s in _sections) s.nav.Text = "  " + Loc.T(s.key);
        _miShow.Text = Loc.T("trayShow"); _miRam.Text = Loc.T("trayRam"); _miExit.Text = Loc.T("trayExit");

        // اللوحة الرئيسية
        SetText(_tpDashboard, "dashHead", Loc.T("title"));
        SetText(_tpDashboard, "cardDisk", Loc.T("diskFree"));
        SetText(_tpDashboard, "cardRam", Loc.T("ramUsed"));
        SetText(_tpDashboard, "cardCpu", "CPU");
        SetText(_tpDashboard, "cardFreed", Loc.T("totalFreed"));
        _btnBoost.Text = _boosted ? Loc.T("restoreBoost") : Loc.T("boost");
        SetBtn(_tpDashboard, "dashRam", Loc.T("freeRam"));
        SetBtn(_tpDashboard, "dashClean", Loc.T("tabClean"));
        RefreshDashboard();

        // تبويب التنظيف
        _btnAnalyze.Text = Loc.T("analyze"); _btnClean.Text = Loc.T("cleanSel"); _btnRam.Text = Loc.T("freeRam");
        _chkAuto.Text = Loc.T("autoRam"); _chkRestore.Text = Loc.T("restore");
        foreach (var c in _cats) _checks[c.Key].Text = c.Name(Loc.Lang);
        _total.Text = _analyzed ? $"{Loc.T("totalClean")}: {Theme.FormatSize(_lastTotal)}" : Loc.T("pressAnalyze");

        ApplyTabsLanguage(); ApplyUninstallLanguage(); ApplyUsersLanguage(); ApplySystemLanguage(); ApplyForceLanguage();
        UpdateHeader();
        ResumeLayout(); Refresh();
        _loadingSettings = wasLoading;
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var d in AllControls(c)) yield return d;
        }
    }

    private static void SetText(Panel p, string name, string text) { var c = p.Controls.Find(name, true); if (c.Length > 0) c[0].Text = text; }
    private static void SetBtn(Panel p, string name, string text) { var c = p.Controls.Find(name, true); if (c.Length > 0) c[0].Text = text; }

    // ===================== إجراءات التنظيف =====================
    // الشغل الثقيل كله بالخلفية (Task.Run): الواجهة تبقى تستجيب بدل ما "تعلگ" لحد ما يخلص.
    private void SetCleanBusy(bool busy)
    {
        _btnAnalyze.Enabled = _btnClean.Enabled = _btnRam.Enabled = !busy;
        _cleanBusy = busy;
        UseWaitCursor = busy;
    }

    private async Task RunAnalyze()
    {
        SetCleanBusy(true);
        try
        {
            _progress.Maximum = _cats.Count; _progress.Value = 0; _progress.Visible = true;
            long total = 0; int i = 0;
            foreach (var c in _cats)
            {
                i++; _status.Text = $"{Loc.T("analyzing")}: {c.Name(Loc.Lang)}...";
                long s = await Task.Run(() => Cleaner.GetSize(c));
                _sizes[c.Key] = s; _sizeLabels[c.Key].Text = Theme.FormatSize(s);
                total += s; _progress.Value = i;
            }
            _analyzed = true; _lastTotal = total;
            int idx = 0; foreach (var c in _cats) { _sizeLabels[c.Key].ForeColor = _sizes[c.Key] > 0 ? Theme.Palette[idx % Theme.Palette.Length] : Theme.Muted; idx++; }
            _total.Text = $"{Loc.T("totalClean")}: {Theme.FormatSize(total)}";
            _status.Text = Loc.T("doneAnalyze"); UpdateHeader(); _chart.Invalidate();
            Logger.Log($"Analyzed. Total: {Theme.FormatSize(total)}");
        }
        finally { _progress.Value = 0; _progress.Visible = false; SetCleanBusy(false); }
    }

    private async Task RunClean()
    {
        var sel = _cats.Where(c => !_catUnchecked.Contains(c.Key)).ToList();
        if (sel.Count == 0) { MessageBox.Show(Loc.T("noSelect"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        string names = string.Join("\n", sel.Select(c => "- " + c.Name(Loc.Lang)));
        if (MessageBox.Show($"{Loc.T("willDelete")}\n\n{names}\n\n{Loc.T("permanent")}", Loc.T("confirmTitle"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        SetCleanBusy(true);
        try
        {
            if (_chkRestore.Checked)
            {
                _status.Text = Loc.T("restoring");
                var rp = await Task.Run(CreateRestorePoint);
                if (rp == RestorePointResult.Failed &&
                    MessageBox.Show(Loc.T("restoreFailed"), Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                { _status.Text = ""; return; }
                if (rp == RestorePointResult.SkippedRecent) _status.Text = Loc.T("restoreRecent");
            }

            double before = SystemInfo.GetFreeGB();
            _progress.Maximum = sel.Count; _progress.Value = 0; _progress.Visible = true; int i = 0;
            foreach (var c in sel)
            {
                i++; _status.Text = $"{Loc.T("cleaning")}: {c.Name(Loc.Lang)}...";
                await Task.Run(() => Cleaner.Clean(c));
                _sizeLabels[c.Key].Text = Theme.FormatSize(0); _sizes[c.Key] = 0; _progress.Value = i;
            }
            double after = SystemInfo.GetFreeGB(); double freed = Math.Round(after - before, 2);
            UpdateHeader(); _chart.Invalidate(); _status.Text = Loc.T("doneClean");
            History.Add(freed, sel.Select(c => c.Key)); _totalFreed = History.TotalFreedGb(); RefreshHistory();
            Logger.Log($"Cleaned [{string.Join(", ", sel.Select(c => c.Key))}]. Freed {freed} GB");
            MessageBox.Show($"{Loc.T("cleanOk")}\n\n{Loc.T("before")}: {before} GB\n{Loc.T("after")}: {after} GB\n{Loc.T("freed")}: {freed} GB", Loc.T("resultTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally { _progress.Value = 0; _progress.Visible = false; SetCleanBusy(false); }
    }

    private async Task RunFreeRam()
    {
        _btnRam.Enabled = false; UseWaitCursor = true;
        try
        {
            var b = SystemInfo.GetRam(); _status.Text = Loc.T("freeingRam");
            await Task.Run(DiskCleaner.Core.NativeMemory.FreeAll);
            await Task.Delay(600);
            var a = SystemInfo.GetRam(); UpdateHeader(); _status.Text = Loc.T("ramDone");
            double freed = Math.Round(a.freeGb - b.freeGb, 2); Logger.Log($"RAM freed: {freed} GB");
            MessageBox.Show($"{Loc.T("ramDone")}\n\n{Loc.T("before")}: {b.freeGb} GB ({b.usedPct}% {Loc.T("used")})\n{Loc.T("after")}: {a.freeGb} GB ({a.usedPct}% {Loc.T("used")})\n{Loc.T("freed")}: {freed} GB", Loc.T("ramTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally { _btnRam.Enabled = true; UseWaitCursor = false; }
    }

    private async Task RunBoost()
    {
        _btnBoost.Enabled = false; UseWaitCursor = true;
        try
        {
            if (!_boosted)
            {
                await Task.Run(() =>
                {
                    _prevScheme = PowerPlan.GetActiveScheme();     // احفظ الخطة الحالية للرجوع
                    PowerPlan.HighPerformance();
                    DiskCleaner.Core.NativeMemory.FreeAll();
                });
                _boosted = true; _btnBoost.Text = Loc.T("restoreBoost");
                UpdateHeader(); RefreshDashboard();
                Logger.Log("Boost applied");
                MessageBox.Show(Loc.T("boostDone"), Loc.T("boost"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                await Task.Run(() => { if (!string.IsNullOrEmpty(_prevScheme)) PowerPlan.RestoreScheme(_prevScheme); else PowerPlan.Balanced(); });
                _boosted = false; _btnBoost.Text = Loc.T("boost");
                Logger.Log("Boost reverted");
                MessageBox.Show(Loc.T("boostRestored"), Loc.T("boost"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        finally { _btnBoost.Enabled = true; UseWaitCursor = false; }
    }

    private void Auto_Changed(object? sender, EventArgs e)
    {
        if (_chkAuto.Checked) { _ramTimer.Start(); _status.Text = Loc.T("autoOn"); } else { _ramTimer.Stop(); _status.Text = Loc.T("autoOff"); }
        SaveSettings();
    }

    private enum RestorePointResult { Created, SkippedRecent, Failed }

    /// <summary>
    /// ينشئ نقطة استعادة ويرجّع النتيجة الحقيقية. ويندوز يتجاهل الطلب بصمت إذا اكو نقطة خلال آخر 24 ساعة،
    /// فنكشف هالحالة (الكود 2) حتى ما نگول "انسوّت" وهي ما انسوّت.
    /// </summary>
    private static RestorePointResult CreateRestorePoint()
    {
        try
        {
            const string script =
                "Enable-ComputerRestore -Drive \"$env:SystemDrive\\\"\n" +
                "Checkpoint-Computer -Description 'DiskCleaner' -RestorePointType 'MODIFY_SETTINGS' -WarningVariable w -ErrorAction Stop\n" +
                "if ($w) { exit 2 } else { exit 0 }";
            // EncodedCommand: بدون مشاكل علامات التنصيص داخل سطر الأوامر
            string b64 = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -EncodedCommand {b64}")
            { UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p == null) return RestorePointResult.Failed;
            if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } Logger.Log("Restore point timed out"); return RestorePointResult.Failed; }
            Logger.Log($"Restore point exit code {p.ExitCode}");
            return p.ExitCode switch { 0 => RestorePointResult.Created, 2 => RestorePointResult.SkippedRecent, _ => RestorePointResult.Failed };
        }
        catch (Exception ex) { Logger.Log($"Restore point failed: {ex.Message}"); return RestorePointResult.Failed; }
    }

    private async Task CheckUpdate(bool announce = true)
    {
        bool accepted = false;   // بعد ما يوافق المستخدم، نعرض الفشل حتى بالفحص التلقائي
        try
        {
            string? latest = await Updater.GetLatestVersionAsync();
            if (latest == null) { if (announce) MessageBox.Show(Loc.T("updFail"), Loc.T("updTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!(Version.TryParse(latest, out var lv) && Version.TryParse(App.Version, out var cv) && lv > cv))
            { if (announce) MessageBox.Show(Loc.T("updLatest"), Loc.T("updTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (MessageBox.Show($"{Loc.T("updAvail")}: {latest}\n\n{Loc.T("updInstall")}", Loc.T("updTitle"), MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            accepted = true;

            string exe = App.ExePath;
            bool canSelf = !string.IsNullOrEmpty(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase);
            if (!canSelf) { Process.Start(new ProcessStartInfo($"https://github.com/{App.RepoOwner}/{App.RepoName}/releases/latest") { UseShellExecute = true }); return; }

            ShowSection(1);
            _lnkUpdate.Enabled = false;
            _progress.Maximum = 100; _progress.Value = 0; _progress.Visible = true; _status.Text = Loc.T("downloading");
            var progress = new Progress<int>(p => { _progress.Value = Math.Clamp(p, 0, 100); _status.Text = $"{Loc.T("downloading")} {p}%"; });
            // ينزّل بجانب الـ exe ويتحقّق من SHA-256 قبل أي تشغيل
            string newExe = await Updater.DownloadVerifiedAsync(progress);
            _status.Text = Loc.T("updReady"); Logger.Log($"Update {App.Version} -> {latest}");
            Updater.ApplyAndRestart(newExe);
            Close();
        }
        catch (Exception ex)
        {
            _lnkUpdate.Enabled = true; _progress.Visible = false; _status.Text = "";
            Logger.Log($"Update failed: {ex.Message}");
            if (announce || accepted)
                MessageBox.Show(ex is InvalidDataException ? Loc.T("updVerifyFail") : Loc.T("updFail"), Loc.T("updTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ApplySettings()
    {
        bool wasLoading = _loadingSettings; _loadingSettings = true;
        _catUnchecked = new HashSet<string>(_settings.Unchecked);
        foreach (var c in _cats) _checks[c.Key].Checked = !_catUnchecked.Contains(c.Key);
        _loadingSettings = wasLoading;
        _chkRestore.Checked = _settings.RestorePoint; _chkAuto.Checked = _settings.AutoRam;
    }
    private void SaveSettings()
    {
        _settings.Lang = Loc.Lang; _settings.AutoRam = _chkAuto.Checked; _settings.RestorePoint = _chkRestore.Checked;
        _settings.Unchecked = _cats.Where(c => _catUnchecked.Contains(c.Key)).Select(c => c.Key).ToList();
        _settings.Save();
    }
}
