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
    private readonly Dictionary<string, long> _files = new();
    private readonly Dictionary<string, bool> _found = new();
    private readonly Dictionary<string, ListViewItem.ListViewSubItem> _noteLabels = new();
    private HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);   // العمليات الشغّالة بآخر فحص
    private DateTime _analyzedAt = DateTime.MinValue;

    // الهيكل الجديد
    private Panel _titleBar = null!, _sidebar = null!, _content = null!;
    private Label _titleLbl = null!, _credit = null!, _lblDevBy = null!;
    private CaptionButton _btnMin = null!, _btnMax = null!, _btnClose = null!;
    private Button _btnLang = null!;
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
    private Label _dashTitle = null!, _cpuInfoLbl = null!, _lblMemTitle = null!, _lblMemSub = null!,
                  _lblJunkTitle = null!, _lblJunkVal = null!, _lblJunkSub = null!, _lblTools = null!;
    private Card _hero = null!, _cpuCard = null!, _drivesCard = null!;
    private RingGauge _ramRing = null!;
    private IconBadge _junkBadge = null!;
    private Button _btnBoost = null!, _btnDashRam = null!, _btnScan = null!, _btnDashClean = null!;
    private readonly List<(ToolTile tile, string titleKey, string descKey)> _tools = new();
    private int _heroSplit, _scanIndex, _scanCount;
    private bool _scanning;
    private readonly double _ramTotalGb = SystemInfo.TotalRamGb();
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
        // الأحجام تنحسب وحدها أول ما تفتح النافذة، فالرئيسية والتنظيف يبينون الأرقام بدون ما يضغط (تحليل)
        Shown += async (_, _) => { ApplyLanguage(); _loadingSettings = false; ShowSection(0); await RunAnalyze(); await CheckUpdate(announce: false); };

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
        // إطار ويندوز الحقيقي (حواف تغيير الحجم، التثبيت على جانب الشاشة، التكبير بالسحب للأعلى)،
        // بس بدون شريط العنوان مالته: WM_NCCALCSIZE يخلي منطقة البرنامج تبدأ من أعلى النافذة.
        FormBorderStyle = FormBorderStyle.Sizable;
        SizeGripStyle = SizeGripStyle.Hide;
        ClientSize = new Size(920, 660);
        MinimumSize = new Size(880, 680);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Dark; ForeColor = Theme.TextCol; Font = Theme.Main;
        try { Icon = Icon.ExtractAssociatedIcon(App.ExePath); } catch { }

        // ---- شريط العنوان المخصّص ----
        // اللوحة والنص يمرّرون الماوس للنافذة (CaptionPanel)، فالسحب والنقرتين يشتغلون مثل أي برنامج بويندوز
        _titleBar = new CaptionPanel { Location = new(0, 0), Size = new(920, 46), Dock = DockStyle.Top, BackColor = Theme.TitleBar };
        Controls.Add(_titleBar);

        // UseMnemonic = false: بدونها علامة & تختفي ("Disk  RAM Cleaner")
        _titleLbl = new CaptionLabel { Text = "Disk & RAM Cleaner", Font = new Font("Segoe UI", 9.5F), UseMnemonic = false,
            ForeColor = Theme.TextCol, BackColor = Theme.TitleBar, Location = new(16, 13), AutoSize = true };
        _titleBar.Controls.Add(_titleLbl);

        _btnClose = new CaptionButton(Fluent.IcClose, isClose: true);
        _btnMax   = new CaptionButton(Fluent.IcMax, isClose: false);
        _btnMin   = new CaptionButton(Fluent.IcMin, isClose: false);
        foreach (var b in new[] { _btnClose, _btnMax, _btnMin }) b.Size = new(46, 46);
        _btnClose.Click += (_, _) => Close();
        _btnMax.Click   += (_, _) => ToggleMaximize();
        _btnMin.Click   += (_, _) => WindowState = FormWindowState.Minimized;
        _titleBar.Controls.AddRange(new Control[] { _btnMin, _btnMax, _btnClose });
        LayoutWinButtons();
        _titleBar.Resize += (_, _) => { LayoutWinButtons(); _titleBar.Invalidate(); };
        SizeChanged += (_, _) => _btnMax.Glyph = WindowState == FormWindowState.Maximized ? Fluent.IcRestore : Fluent.IcMax;

        // ---- القائمة الجانبية ----
        _sidebar = new Panel { Location = new(0, 46), Size = new(180, 614), Dock = DockStyle.Left, BackColor = Theme.Sidebar };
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
        AddNav("tabDashboard", _tpDashboard, Fluent.IcHome);
        AddNav("tabClean",     _tpClean,     Fluent.IcBroom);
        AddNav("tabLarge",     _tpLarge,     Fluent.IcBigFile);
        AddNav("tabDup",       _tpDup,       Fluent.IcCopy);
        AddNav("tabForce",     _tpForce,     Fluent.IcTrash);
        AddNav("tabUninstall", _tpUninstall, Fluent.IcApps);
        AddNav("tabStartup",   _tpStartup,   Fluent.IcGauge);
        AddNav("tabProc",      _tpProc,      Fluent.IcPulse);
        AddNav("tabServices",  _tpServices,  Fluent.IcGears);
        AddNav("tabTasks",     _tpTasks,     Fluent.IcCalendar);
        AddNav("tabUsers",     _tpUsers,     Fluent.IcPeople);
        AddNav("tabSchedule",  _tpSched,     Fluent.IcClock);
        AddNav("tabHistory",   _tpHistory,   Fluent.IcHistory);

        // أسفل القائمة: اللغة + التحديث + الإصدار (مواقعها تنحسب بـ LayoutSidebar حسب ارتفاع النافذة)
        _btnLang = new FluentButton { Size = new(150, 30), BackColor = Theme.Gray, ForeColor = Theme.TextCol };
        _btnLang.MouseEnter += (_, _) => _btnLang.BackColor = Theme.GrayH;
        _btnLang.MouseLeave += (_, _) => _btnLang.BackColor = Theme.Gray;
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
            if (_tpDashboard.Visible) { _cpuCard.Invalidate(); RefreshDashboard(); }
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

    private void AddNav(string key, Panel panel, string glyph)
    {
        int idx = _sections.Count;
        var b = new NavButton { Size = new(180, 33), BackColor = Theme.Sidebar, ForeColor = Theme.TextCol, Glyph = glyph };
        int captured = idx;
        b.Click += async (_, _) => { ShowSection(captured); await RefreshSizesIfStale(captured); };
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

    /// <summary>Ctrl+F ينقل للبحث بالصفحة المفتوحة (إلغاء التثبيت أو العمليات) ويحدد النص.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.F))
        {
            TextBox? box = _tpUninstall.Visible ? _appSearch : _tpProc.Visible ? _procSearch : null;
            if (box != null) { box.Focus(); box.SelectAll(); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ShowSection(int index)
    {
        for (int i = 0; i < _sections.Count; i++)
        {
            bool on = i == index;
            _sections[i].panel.Visible = on;
            if (_sections[i].nav is NavButton nb) nb.Selected = on;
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

    private void LayoutWinButtons()
    {
        int w = _titleBar.ClientSize.Width;
        _btnClose.Location = new(w - 46, 0);
        _btnMax.Location = new(w - 92, 0);
        _btnMin.Location = new(w - 138, 0);
    }
    private void ToggleMaximize() =>
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;

    // ===================== إطار النافذة =====================
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct NCCALCSIZE_PARAMS { public RECT r0, r1, r2; public IntPtr pos; }
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsZoomed(IntPtr hWnd);
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(IntPtr hWnd);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetricsForDpi(int index, uint dpi);
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);

    /// <summary>سُمك حافة تغيير الحجم (تتغيّر حسب تكبير الشاشة).</summary>
    private int ResizeBorder()
    {
        try { uint dpi = GetDpiForWindow(Handle); return GetSystemMetricsForDpi(33, dpi) + GetSystemMetricsForDpi(92, dpi); } // SM_CYSIZEFRAME + SM_CXPADDEDBORDER
        catch { return 8; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // ويندوز 11: حد النافذة غامق وزوايا مدوّرة مثل باقي البرامج (ويندوز 10 يتجاهلها)
        try
        {
            int on = 1, round = 2;
            DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));     // DWMWA_USE_IMMERSIVE_DARK_MODE
            DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));  // DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
        }
        catch { }
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84;
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            // ويندوز يحسب الحواف (اليمين واليسار والأسفل تبقى حواف تغيير حجم غير مرئية)،
            // ونرجّع الأعلى مثل ما كان حتى يختفي شريط عنوان ويندوز. بالتكبير الكامل النافذة تطلع
            // برة الشاشة بسُمك الحافة، فننزّل الأعلى بنفس المقدار حتى ما ينقص شريطنا.
            var p = Marshal.PtrToStructure<NCCALCSIZE_PARAMS>(m.LParam);
            int top = p.r0.Top;
            base.WndProc(ref m);
            p = Marshal.PtrToStructure<NCCALCSIZE_PARAMS>(m.LParam);
            p.r0.Top = top + (IsZoomed(Handle) ? ResizeBorder() : 0);
            Marshal.StructureToPtr(p, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WM_NCHITTEST)
        {
            base.WndProc(ref m);
            const int HTCLIENT = 1, HTCAPTION = 2, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
            var pt = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            if (pt.Y < 0 || pt.X < 0 || pt.X >= ClientSize.Width || pt.Y >= ClientSize.Height) return;   // الحواف الخارجية: جواب ويندوز نفسه
            int edge = IsZoomed(Handle) ? 0 : ResizeBorder();
            if (pt.Y < edge)
                m.Result = (IntPtr)(pt.X < edge * 2 ? HTTOPLEFT : pt.X >= ClientSize.Width - edge * 2 ? HTTOPRIGHT : HTTOP);
            else if (pt.Y < _titleBar.Height)
                m.Result = (IntPtr)HTCAPTION;
            else
                m.Result = (IntPtr)HTCLIENT;
            return;
        }
        base.WndProc(ref m);
    }

    // ===================== اللوحة الرئيسية =====================
    // مستوحاة من فكرة "PC Manager": بطاقة رئيسية بيها حالة الذاكرة والملفات غير الضرورية مع أزرارها،
    // تحتها المعالج والأقراص، وبالأسفل الأدوات كبطاقات تفتح أقسامها.
    private void BuildDashboard(Panel tp)
    {
        _dashTitle = new Label { Font = Theme.PageTitle, ForeColor = Theme.TextCol, UseMnemonic = false };
        _cpuInfoLbl = new Label { ForeColor = Theme.Muted, Font = Theme.Small, AutoEllipsis = true, UseMnemonic = false };
        tp.Controls.AddRange(new Control[] { _dashTitle, _cpuInfoLbl });

        _hero = new Card();
        _hero.Paint += (_, e) => { using var pen = new Pen(Theme.Stroke); e.Graphics.DrawLine(pen, _heroSplit, 22, _heroSplit, _hero.Height - 22); };
        _ramRing = new RingGauge();
        _lblMemTitle = HeroLabel(Theme.Bold, Theme.TextCol);
        _lblMemSub = HeroLabel(Theme.Main, Theme.Muted);
        _btnBoost = MakeBtn(0, 0, 120, Theme.Accent, Theme.AccentH);
        _btnBoost.Click += async (_, _) => await RunBoost();
        _btnDashRam = MakeBtn(0, 0, 136, Theme.Gray, Theme.GrayH);
        _btnDashRam.Click += async (_, _) => await RunFreeRam();
        _junkBadge = new IconBadge(Fluent.IcBroom);
        _lblJunkTitle = HeroLabel(Theme.Bold, Theme.TextCol);
        _lblJunkVal = HeroLabel(new Font("Segoe UI Semibold", 16F), Theme.TextCol);
        _lblJunkSub = HeroLabel(Theme.Small, Theme.Muted);
        _btnScan = MakeBtn(0, 0, 100, Theme.Gray, Theme.GrayH);
        _btnScan.Click += async (_, _) => await RunAnalyze();
        _btnDashClean = MakeBtn(0, 0, 110, Theme.Accent, Theme.AccentH);
        _btnDashClean.Click += async (_, _) => await RunClean();
        _hero.Controls.AddRange(new Control[] { _ramRing, _lblMemTitle, _lblMemSub, _btnBoost, _btnDashRam,
                                                _junkBadge, _lblJunkTitle, _lblJunkVal, _lblJunkSub, _btnScan, _btnDashClean });
        tp.Controls.Add(_hero);

        _cpuCard = new Card();
        _cpuCard.Paint += CpuCard_Paint;
        _drivesCard = new Card();
        _drivesCard.Paint += DrivesCard_Paint;
        _lblTools = new Label { Font = Theme.Bold, ForeColor = Theme.TextCol };
        tp.Controls.AddRange(new Control[] { _cpuCard, _drivesCard, _lblTools });

        AddTool(tp, Fluent.IcBigFile, "tabLarge", "descLarge", _tpLarge);
        AddTool(tp, Fluent.IcCopy, "tabDup", "descDup", _tpDup);
        AddTool(tp, Fluent.IcGauge, "tabStartup", "descStartup", _tpStartup);
        AddTool(tp, Fluent.IcApps, "tabUninstall", "descUninstall", _tpUninstall);
        AddTool(tp, Fluent.IcPulse, "tabProc", "descProc", _tpProc);
        AddTool(tp, Fluent.IcTrash, "tabForce", "descForce", _tpForce);

        tp.Resize += (_, _) => LayoutDashboard();
        LayoutDashboard();
    }

    private static Label HeroLabel(Font font, Color color) =>
        new() { Font = font, ForeColor = color, BackColor = Theme.Panel, AutoEllipsis = true, UseMnemonic = false };

    private void AddTool(Panel tp, string glyph, string titleKey, string descKey, Panel target)
    {
        var tile = new ToolTile(glyph);
        tile.Click += (_, _) => ShowSection(_sections.FindIndex(s => s.panel == target));
        tp.Controls.Add(tile);
        _tools.Add((tile, titleKey, descKey));
    }

    /// <summary>
    /// يرتّب اللوحة الرئيسية حسب حجمها. العناصر داخل الأقسام ما تنعكس تلقائياً بالعربي،
    /// فنعكس مواقعها هنا (M) حتى تبدأ من اليمين.
    /// </summary>
    private void LayoutDashboard()
    {
        var tp = _tpDashboard;
        if (_hero == null || tp.ClientSize.Width < 300) return;
        bool rtl = Loc.IsRtl;
        // بالشاشات العريضة ما نمدّ البطاقات للآخر (مثل إعدادات ويندوز): عرض أقصى للمحتوى
        int cw = tp.ClientSize.Width, W = Math.Min(cw - 12, 1180), H = tp.ClientSize.Height;
        Rectangle M(int x, int y, int w, int h, int width) => new(rtl ? width - x - w : x, y, w, h);

        _dashTitle.Bounds = M(4, 0, W, 38, cw);
        _cpuInfoLbl.Bounds = M(4, 38, W, 20, cw);

        // البطاقة الرئيسية
        const int heroH = 164;
        _hero.Bounds = M(4, 70, W, heroH, cw);
        _heroSplit = (int)(W * 0.6);
        int ring = 108, ry = (heroH - ring) / 2, tx = 20 + ring + 22, sideW = _heroSplit - tx - 16;
        _ramRing.Bounds     = M(20, ry, ring, ring, W);
        _lblMemTitle.Bounds = M(tx, 30, sideW, 24, W);
        _lblMemSub.Bounds   = M(tx, 56, sideW, 22, W);
        int bw1 = Math.Min(120, (sideW - 8) / 2), bw2 = Math.Min(140, sideW - bw1 - 8);
        _btnBoost.Bounds    = M(tx, 102, bw1, 34, W);
        _btnDashRam.Bounds  = M(tx + bw1 + 8, 102, bw2, 34, W);
        if (rtl) _heroSplit = W - _heroSplit;

        int jx = (int)(W * 0.6) + 22, jw = W - jx - 18, badge = 44, jt = jx + badge + 14;
        _junkBadge.Bounds    = M(jx, 28, badge, badge, W);
        _lblJunkTitle.Bounds = M(jt, 24, jw - badge - 14, 22, W);
        _lblJunkVal.Bounds   = M(jt, 46, jw - badge - 14, 32, W);
        _lblJunkSub.Bounds   = M(jx, 80, jw, 18, W);
        int sw = Math.Min(100, (jw - 8) / 2), cwBtn = Math.Min(120, jw - sw - 8);
        _btnScan.Bounds      = M(jx, 102, sw, 34, W);
        _btnDashClean.Bounds = M(jx + sw + 8, 102, cwBtn, 34, W);

        // المعالج والأقراص: ياخذون المساحة الزايدة إذا النافذة أطول
        int toolsH = 24 + 6 + 2 * 62 + 10;
        int rowY = 70 + heroH + 12, rowH = Math.Clamp(H - 10 - rowY - 18 - toolsH, 120, 280);
        int half = (W - 12) / 2;
        _cpuCard.Bounds    = M(4, rowY, half, rowH, cw);
        _drivesCard.Bounds = M(4 + half + 12, rowY, W - half - 12, rowH, cw);

        int ty = rowY + rowH + 18;
        _lblTools.Bounds = M(4, ty, W, 24, cw);
        int tileW = (W - 20) / 3;
        for (int i = 0; i < _tools.Count; i++)
        {
            int col = i % 3, row = i / 3;
            int x = 4 + col * (tileW + 10), w = col == 2 ? W - 2 * (tileW + 10) : tileW;
            _tools[i].tile.Bounds = M(x, ty + 30 + row * 72, w, 62, cw);
        }
        _hero.Invalidate(); _cpuCard.Invalidate(); _drivesCard.Invalidate();
    }

    private void CpuCard_Paint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics; int w = _cpuCard.Width, h = _cpuCard.Height;
        if (w <= 40 || h <= 60) return;
        bool rtl = Loc.IsRtl;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        Rectangle R(int x, int y, int rw, int rh) => new(rtl ? w - x - rw : x, y, rw, rh);
        TextRenderer.DrawText(g, Loc.T("cpuHistory"), Theme.Semi, R(16, 12, w - 120, 24), Theme.TextCol, Fluent.Start(flags));
        using (var big = new Font("Segoe UI Semibold", 14F))
            TextRenderer.DrawText(g, Theme.Ltr($"{_cpuPct}%"), big, R(w - 100, 8, 84, 30), RingGauge.LevelColor(_cpuPct), Fluent.End(flags));

        var area = new Rectangle(16, 46, w - 32, h - 60);
        using (var grid = new Pen(Theme.Track) { DashStyle = DashStyle.Dot })
            for (int i = 0; i <= 2; i++) { int gy = area.Top + area.Height * i / 2; g.DrawLine(grid, area.Left, gy, area.Right, gy); }

        // آخر 60 قراءة (دقيقة ونص). بالعربي الأحدث على اليسار مثل باقي الأشرطة المعكوسة
        const int N = 60;
        int n = Math.Min(N, _cpuHistory.Count);
        if (n < 2) return;
        var pts = new PointF[n];
        float step = (float)area.Width / (N - 1);
        for (int i = 0; i < n; i++)
        {
            int v = _cpuHistory[_cpuHistory.Count - n + i];
            float fromEnd = (n - 1 - i) * step;
            float x = rtl ? area.Left + fromEnd : area.Right - fromEnd;
            pts[i] = new PointF(x, area.Bottom - v / 100f * area.Height);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = new GraphicsPath())
        {
            path.AddLines(pts);
            path.AddLine(pts[^1].X, pts[^1].Y, pts[^1].X, area.Bottom);
            path.AddLine(pts[^1].X, area.Bottom, pts[0].X, area.Bottom);
            path.CloseFigure();
            using var fill = new LinearGradientBrush(new Rectangle(area.Left, area.Top - 1, area.Width, area.Height + 2),
                Color.FromArgb(90, Theme.Accent), Color.FromArgb(0, Theme.Accent), LinearGradientMode.Vertical);
            g.FillPath(fill, path);
        }
        using var pen = new Pen(Theme.Accent, 2f) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, pts);
    }

    private void DrivesCard_Paint(object? sender, PaintEventArgs e)
    {
        // الرسم داخل البطاقة ما ينعكس تلقائياً بالعربي، فنعكسه هنا: الاسم يمين، المعلومات يسار، والشريط يتعبّى من اليمين
        var g = e.Graphics; int w = _drivesCard.Width, h = _drivesCard.Height;
        if (w <= 40) return;
        bool rtl = Loc.IsRtl;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        Rectangle R(int x, int y, int rw, int rh) => new(rtl ? w - x - rw : x, y, rw, rh);
        TextRenderer.DrawText(g, Loc.T("drives"), Theme.Semi, R(16, 12, w / 2 - 16, 24), Theme.TextCol, Fluent.Start(flags));
        string freed = string.Format(Loc.T("freedSoFar"), Theme.Gb(_totalFreed, "N1"));
        TextRenderer.DrawText(g, freed, Theme.Small, R(w / 2, 12, w / 2 - 16, 24), Theme.Muted, Fluent.End(flags));

        int y = 48;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var d in _drives)
        {
            if (y + 30 > h - 6) break;
            long total, free; string label;
            try { total = d.TotalSize; free = d.AvailableFreeSpace; label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.Name : $"{d.Name}  {d.VolumeLabel}"; }
            catch { continue; }
            if (total <= 0) continue;
            double used = 1.0 - (double)free / total;
            string info = string.Format(Loc.T("freeOf"), Theme.FormatSize(free), Theme.FormatSize(total));
            int nameW = Math.Min(110, (w - 32) / 3);
            var nameRect = R(16, y, nameW, 18);
            var infoRect = R(16 + nameW + 8, y, w - 32 - nameW - 8, 18);
            TextRenderer.DrawText(g, Theme.Ltr(label), Theme.Small, nameRect, Theme.TextCol, Fluent.Start(flags));
            TextRenderer.DrawText(g, info, Theme.Small, infoRect, Theme.Muted, Fluent.End(flags));
            var bar = new RectangleF(16, y + 22, w - 32, 6);
            using (var bg = new SolidBrush(Theme.Track)) using (var tp = Fluent.Round(bar, 3)) g.FillPath(bg, tp);
            float fw = (float)(bar.Width * used);
            if (fw >= 6)
            {
                var col = used < 0.75 ? Theme.Accent : used < 0.9 ? Theme.Caution : Theme.Danger;
                using var fb = new SolidBrush(col);
                using var fp = Fluent.Round(new RectangleF(rtl ? bar.Right - fw : bar.Left, bar.Top, fw, bar.Height), 3);
                g.FillPath(fb, fp);
            }
            y += 40;
        }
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
        var (pct, freeGb) = SystemInfo.GetRam();
        _ramRing.Value = pct;
        _lblMemSub.Text = string.Format(Loc.T("memOf"), Theme.Gb(Math.Max(0, _ramTotalGb - freeGb), "0.#"), Theme.Gb(_ramTotalGb, "0.#"));
        var up = SystemInfo.Uptime();
        string upText = up.TotalDays >= 1 ? $"{(int)up.TotalDays}{Loc.T("dayShort")} {up.Hours}{Loc.T("hourShort")}" : $"{up.Hours}{Loc.T("hourShort")} {up.Minutes}{Loc.T("minShort")}";
        // الأجزاء الإنجليزية محمية باتجاه يسار-يمين حتى ما تتلخبط الجملة بالعربي
        _cpuInfoLbl.Text = $"{Theme.Ltr(_cpuName)}  ·  {Theme.Rtl($"{Environment.ProcessorCount} {Loc.T("cores")}")}  ·  {Theme.Ltr(_winName)}  ·  {Theme.Rtl($"{Loc.T("uptime")} {upText}")}";
        UpdateJunkCard();

        // الأقراص كل 30 ثانية بس (قراءتها أبطأ من الرام/المعالج)
        if ((DateTime.Now - _drivesAt).TotalSeconds >= 30)
        {
            _drivesAt = DateTime.Now;
            _drives = SystemInfo.FixedDrives().ToList();
            _drivesCard.Invalidate();
        }
    }

    /// <summary>قسم الملفات غير الضرورية بالبطاقة الرئيسية: يعرض نتيجة آخر تحليل (نفس تبويب التنظيف).</summary>
    private void UpdateJunkCard()
    {
        if (_lblJunkVal == null) return;
        if (_scanning)
        {
            _lblJunkVal.Text = Theme.FormatSize(_cats.Where(c => !_catUnchecked.Contains(c.Key)).Sum(c => _sizes.GetValueOrDefault(c.Key)));
            _lblJunkSub.Text = string.Format(Loc.T("junkScanning"), _scanIndex, _scanCount);
        }
        else if (_analyzed)
        {
            long sel = _cats.Where(c => !_catUnchecked.Contains(c.Key)).Sum(c => _sizes.GetValueOrDefault(c.Key));
            _lblJunkVal.Text = Theme.FormatSize(sel);
            _lblJunkSub.Text = sel > 0 ? Loc.T("junkReady") : Loc.T("junkNone");
        }
        else
        {
            _lblJunkVal.Text = Loc.T("junkNotScanned");
            _lblJunkSub.Text = Loc.T("junkHint");
        }
        _btnScan.Enabled = _btnDashClean.Enabled = !_cleanBusy;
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
        // الاسم، ملاحظة (عدد الملفات أو البرنامج مفتوح)، والحجم
        var colName = _catList.Columns.Add("", 300);
        var colNote = _catList.Columns.Add("", 240);
        var colSize = _catList.Columns.Add("", 110, HorizontalAlignment.Right);
        _catList.Resize += (_, _) => colName.Width = Math.Max(160, _catList.ClientSize.Width - colNote.Width - colSize.Width - 4);
        tp.Controls.Add(_catList);
        foreach (var c in _cats)
        {
            var it = new ListViewItem(c.Name(Loc.Lang)) { Checked = true, UseItemStyleForSubItems = false, Tag = c.Key };
            var note = it.SubItems.Add(""); note.ForeColor = Theme.Muted;
            var size = it.SubItems.Add("--"); size.ForeColor = Theme.Muted;
            _catList.Items.Add(it);
            _checks[c.Key] = it; _sizeLabels[c.Key] = size; _noteLabels[c.Key] = note;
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
            if (changed) UpdateTotal();
        };

        _total = new Label { Font = Theme.Bold, ForeColor = Theme.Accent, Location = new(4, 296), Size = new(724, 22),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        tp.Controls.Add(_total);

        _chart = new Panel { Location = new(4, 322), Size = new(724, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        _chart.Paint += Chart_Paint; _chart.Resize += (_, _) => _chart.Invalidate();
        // المرور على قطعة من الشريط يبين اسم الفئة وحجمها
        var chartTip = new ToolTip(); string? tipFor = null;
        _chart.MouseMove += (_, e) =>
        {
            var c = ChartSegmentAt(e.X);
            string? t = c == null ? null : $"{c.Name(Loc.Lang)}: {Theme.FormatSize(_sizes.GetValueOrDefault(c.Key))}";
            if (t == tipFor) return;
            tipFor = t;
            if (t == null) chartTip.Hide(_chart); else chartTip.Show(t, _chart, e.X + 12, -26);
        };
        _chart.MouseLeave += (_, _) => { tipFor = null; chartTip.Hide(_chart); };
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
        var b = new FluentButton { Size = new(w, 42), Location = new(x, y), BackColor = baseCol, ForeColor = Theme.TextCol };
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
    private void RamBar_Paint(object? sender, PaintEventArgs e) => DrawBar(e, _ramBar, _ramPct, "RAM", _ramPct < 70 ? Theme.Accent : _ramPct < 88 ? Theme.Caution : Theme.Danger);
    private void CpuBar_Paint(object? sender, PaintEventArgs e) => DrawBar(e, _cpuBar, _cpuPct, "CPU", _cpuPct < 60 ? Theme.Accent : _cpuPct < 85 ? Theme.Caution : Theme.Danger);
    /// <summary>شريط نسبة مدوّر (الرام/المعالج بتبويب التنظيف). بالعربي يتعبّى من اليمين.</summary>
    private static void DrawBar(PaintEventArgs e, Panel bar, int pct, string label, Color col)
    {
        int w = bar.ClientSize.Width, h = bar.ClientSize.Height; if (w <= 0 || h <= 0) return;
        var g = e.Graphics;
        bool rtl = Loc.IsRtl;
        g.Clear(bar.Parent?.BackColor ?? Theme.Dark);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0, 1, w - 1, h - 2);
        using (var bg = new SolidBrush(Theme.Track)) using (var p = Fluent.Round(r, 4)) g.FillPath(bg, p);
        float fw = r.Width * Math.Clamp(pct, 0, 100) / 100f;
        if (fw >= 8)
            using (var fb = new SolidBrush(col)) using (var p = Fluent.Round(new RectangleF(rtl ? r.Right - fw : r.Left, r.Top, fw, r.Height), 4)) g.FillPath(fb, p);
        // النص بلونين: غامق فوق الجزء المعبّى وأبيض فوق الباقي، حتى يبقى مقروء بأي نسبة
        using var f = new Font("Segoe UI Semibold", 8F);
        string txt = Theme.Ltr($"{label}  {pct}%");
        var tr = new Rectangle(8, 0, w - 16, h);
        var flags = Fluent.Start(TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        var filled = new RectangleF(rtl ? r.Right - fw : r.Left, 0, fw, h);
        using (var rest = new Region(new RectangleF(0, 0, w, h)))
        {
            rest.Exclude(filled);
            g.SetClip(rest, CombineMode.Replace);
            TextRenderer.DrawText(g, txt, f, tr, Theme.TextCol, flags);
        }
        g.SetClip(filled, CombineMode.Replace);
        TextRenderer.DrawText(g, txt, f, tr, Theme.OnAccent(col), flags);
        g.ResetClip();
    }

    /// <summary>الفئة اللي قطعتها بالشريط تحت هذا الموضع (نفس حساب الرسم).</summary>
    private CleanCategory? ChartSegmentAt(int px)
    {
        float width = _chart.ClientSize.Width - 1;
        if (_lastTotal <= 0 || width <= 0) return null;
        double pos = Loc.IsRtl ? width - px : px, x = 0;
        foreach (var c in _cats)
        {
            long sz = _sizes.GetValueOrDefault(c.Key);
            if (sz <= 0) continue;
            x += width * (double)sz / _lastTotal;
            if (pos < x) return c;
        }
        return null;
    }

    /// <summary>شريط واحد مقسّم حسب حجم كل فئة: المحدد بلونه وغير المحدد باهت. بالعربي يبدأ من اليمين.</summary>
    private void Chart_Paint(object? sender, PaintEventArgs e)
    {
        int w = _chart.ClientSize.Width, h = _chart.ClientSize.Height; if (w <= 0 || h <= 0) return;
        var g = e.Graphics;
        bool rtl = Loc.IsRtl;
        g.Clear(_chart.Parent?.BackColor ?? Theme.Dark);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0, 3, w - 1, h - 6);
        using var track = Fluent.Round(r, 4);
        using (var bg = new SolidBrush(Theme.Track)) g.FillPath(bg, track);
        if (_lastTotal <= 0) return;
        g.SetClip(track);
        g.SmoothingMode = SmoothingMode.None;
        double x = 0; int idx = 0;
        foreach (var c in _cats)
        {
            long sz = _sizes.GetValueOrDefault(c.Key);
            if (sz > 0)
            {
                double seg = r.Width * (double)sz / _lastTotal;
                Color col = Theme.Palette[idx % Theme.Palette.Length];
                if (_catUnchecked.Contains(c.Key)) col = Theme.Blend(col, Theme.Track, 0.25);
                float sx = (float)(rtl ? r.Right - x - seg : r.Left + x);
                using var b = new SolidBrush(col);
                g.FillRectangle(b, sx, r.Top, (float)Math.Max(1, seg), r.Height);
                x += seg;
            }
            idx++;
        }
        g.ResetClip();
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
        foreach (var s in _sections) s.nav.Text = Loc.T(s.key);
        _miShow.Text = Loc.T("trayShow"); _miRam.Text = Loc.T("trayRam"); _miExit.Text = Loc.T("trayExit");

        // اللوحة الرئيسية
        _dashTitle.Text = Loc.T("tabDashboard");
        _lblMemTitle.Text = Loc.T("dashMemory");
        _lblJunkTitle.Text = Loc.T("dashJunk");
        _btnBoost.Text = _boosted ? Loc.T("restoreBoost") : Loc.T("boostBtn");
        _btnDashRam.Text = Loc.T("freeRam");
        _btnScan.Text = Loc.T("scan");
        _btnDashClean.Text = Loc.T("cleanNow");
        _lblTools.Text = Loc.T("tools");
        foreach (var t in _tools) { t.tile.Text = Loc.T(t.titleKey); t.tile.Description = Loc.T(t.descKey); t.tile.Invalidate(); }
        LayoutDashboard();
        RefreshDashboard();

        // تبويب التنظيف
        _btnAnalyze.Text = Loc.T("analyze"); _btnClean.Text = Loc.T("cleanSel"); _btnRam.Text = Loc.T("freeRam");
        _chkAuto.Text = Loc.T("autoRam"); _chkRestore.Text = Loc.T("restore");
        foreach (var c in _cats) { _checks[c.Key].Text = c.Name(Loc.Lang); RefreshRow(c); }
        UpdateTotal();
        if (Loc.KeyOf(_status.Text) is string statusKey) _status.Text = Loc.T(statusKey);   // سطر الحالة كان يبقى باللغة القديمة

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
    private void SetCleanBusy(bool busy, bool wait = true)
    {
        _btnAnalyze.Enabled = _btnClean.Enabled = _btnRam.Enabled = !busy;
        _cleanBusy = busy;
        UseWaitCursor = busy && wait;
        UpdateJunkCard();
    }

    private async Task RunAnalyze()
    {
        if (_cleanBusy) return;
        SetCleanBusy(true, wait: false);   // الفحص يبين بالشريط وبالقائمة، فما نحتاج مؤشر الانتظار
        try
        {
            _scanning = true; _scanCount = _cats.Count; _scanIndex = 0;
            _sizes.Clear(); _files.Clear(); _found.Clear();
            _progress.Maximum = _cats.Count; _progress.Value = 0; _progress.Visible = true;
            _status.Text = $"{Loc.T("analyzing")}...";
            _running = await Task.Run(Cleaner.RunningProcessNames);
            foreach (var c in _cats)
            {
                _sizeLabels[c.Key].Text = Loc.T("checking"); _sizeLabels[c.Key].ForeColor = Theme.Muted;
                _noteLabels[c.Key].Text = "";
            }
            _catList.Invalidate(); UpdateTotal();

            // كل الفئات سوية (أربعة بالمرة حتى ما يتعب القرص الميكانيكي)، وكل صف يتحدّث أول ما يخلص
            using var gate = new SemaphoreSlim(4);
            var pending = _cats.Select(c => MeasureAsync(c, gate)).ToList();
            while (pending.Count > 0)
            {
                var done = await Task.WhenAny(pending);
                pending.Remove(done);
                var (c, info) = await done;
                SetMeasured(c, info);
                _scanIndex++; _progress.Value = _scanIndex;
                _status.Text = $"{Loc.T("analyzing")}: {_scanIndex}/{_scanCount}";
                UpdateTotal();
            }
            _analyzed = true; _analyzedAt = DateTime.Now;
            _scanning = false; UpdateTotal();
            _status.Text = Loc.T("doneAnalyze"); UpdateHeader();
            Logger.Log($"Analyzed. Total: {Theme.FormatSize(_lastTotal)}");
        }
        finally { _scanning = false; _progress.Value = 0; _progress.Visible = false; SetCleanBusy(false); }
    }

    private static async Task<(CleanCategory c, Cleaner.SizeInfo info)> MeasureAsync(CleanCategory c, SemaphoreSlim gate)
    {
        await gate.WaitAsync();
        try { return (c, await Task.Run(() => Cleaner.Measure(c))); }
        finally { gate.Release(); }
    }

    private void SetMeasured(CleanCategory c, Cleaner.SizeInfo info)
    {
        _sizes[c.Key] = info.Bytes; _files[c.Key] = info.Files; _found[c.Key] = info.Found;
        RefreshRow(c);
    }

    /// <summary>صف الفئة: الحجم بلونها، وملاحظة صغيرة (عدد الملفات، أو إن البرنامج مفتوح، أو إنه مو موجود).</summary>
    private void RefreshRow(CleanCategory c)
    {
        if (!_sizeLabels.TryGetValue(c.Key, out var size) || !_sizes.TryGetValue(c.Key, out long bytes)) return;
        bool found = _found.GetValueOrDefault(c.Key, true);
        size.Text = Theme.FormatSize(bytes);
        size.ForeColor = bytes > 0 ? Theme.TextCol : Theme.Muted;   // الألوان بالشريط بس: الأحمر بالقائمة يبين كأنه خطأ
        _checks[c.Key].ForeColor = found ? Theme.TextCol : Theme.Muted;   // برنامج مو مثبّت: اسمه باهت
        var note = _noteLabels[c.Key];
        long files = _files.GetValueOrDefault(c.Key);
        note.ForeColor = Theme.Muted;
        if (bytes > 0 && Cleaner.IsAppOpen(c, _running))
        { note.Text = string.Format(Loc.T("appOpen"), c.AppName); note.ForeColor = Theme.Caution; }
        else if (!found) note.Text = Loc.T("notFound");
        else if (files > 0)
            note.Text = string.Format(Loc.T(c.MinAgeHours > 0 ? "filesOld" : "filesCount"), files.ToString("N0", System.Globalization.CultureInfo.InvariantCulture));
        else note.Text = "";
    }

    /// <summary>المجموع يتبع الاختيار: المحدد للتنظيف من أصل كل اللي انلگى. الرئيسية والشريط الملوّن يتحدّثون وياه.</summary>
    private void UpdateTotal()
    {
        if (_total == null) return;
        long all = _sizes.Values.Sum();
        long sel = _cats.Where(c => !_catUnchecked.Contains(c.Key)).Sum(c => _sizes.GetValueOrDefault(c.Key));
        _lastTotal = all;
        if (!_analyzed && !_scanning) _total.Text = Loc.T("pressAnalyze");
        else _total.Text = $"{Loc.T("selClean")}: {Theme.FormatSize(sel)}" + (sel != all ? $"  {string.Format(Loc.T("ofFound"), Theme.FormatSize(all))}" : "");
        _chart?.Invalidate();
        UpdateJunkCard();
    }

    /// <summary>إذا رجع المستخدم للرئيسية أو التنظيف وصار على آخر فحص أكثر من 5 دقائق، الأحجام تتحدّث وحدها.</summary>
    private async Task RefreshSizesIfStale(int index)
    {
        var panel = _sections[index].panel;
        if (panel != _tpClean && panel != _tpDashboard) return;
        if (_cleanBusy || (DateTime.Now - _analyzedAt).TotalMinutes < 5) return;
        await RunAnalyze();
    }

    private async Task RunClean()
    {
        if (_cleanBusy) return;
        var sel = _cats.Where(c => !_catUnchecked.Contains(c.Key)).ToList();
        if (sel.Count == 0) { FluentDialog.Show(Loc.T("noSelect"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        // البرامج المفتوحة الآن: الملفات اللي تستخدمها راح تبقى، فننبّه قبل التنظيف بدل ما يتفاجأ بالنتيجة
        _running = await Task.Run(Cleaner.RunningProcessNames);
        var open = sel.Where(c => Cleaner.IsAppOpen(c, _running) && _sizes.GetValueOrDefault(c.Key) > 0).Select(c => c.AppName).Distinct().ToList();
        // قائمة مرتبة بدل نص طويل: كل فئة مع حجمها (إذا انحلّلت)، والمجموع، وتنبيه الحذف النهائي
        var items = sel.Select(c => new FluentDialog.Item(c.Name(Loc.Lang),
            _analyzed && _sizes.TryGetValue(c.Key, out var v) ? Theme.FormatSize(v) : null)).ToList();
        string? sum = _analyzed ? $"{Loc.T("totalClean")}: {Theme.FormatSize(sel.Sum(c => _sizes.GetValueOrDefault(c.Key)))}" : null;
        string warn = sel.Any(c => c.Key == "recyclebin") ? Loc.T("cleanPermanentBin") : Loc.T("cleanPermanent");
        if (open.Count > 0) warn += "\n" + string.Format(Loc.T("appsOpenWarn"), string.Join(", ", open));
        if (!FluentDialog.Confirm(Loc.T("confirmTitle"), Loc.T("cleanIntro"), items, sum, warn, Loc.T("cleanNow"))) return;

        SetCleanBusy(true);
        try
        {
            if (_chkRestore.Checked)
            {
                _status.Text = Loc.T("restoring");
                var rp = await Task.Run(CreateRestorePoint);
                if (rp == RestorePointResult.Failed &&
                    FluentDialog.Show(Loc.T("restoreFailed"), Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                { _status.Text = ""; return; }
                if (rp == RestorePointResult.SkippedRecent) _status.Text = Loc.T("restoreRecent");
            }

            _progress.Maximum = sel.Count; _progress.Value = 0; _progress.Visible = true; int i = 0;
            long freedAll = 0, leftAll = 0;
            var report = new List<FluentDialog.Item>();
            foreach (var c in sel)
            {
                i++; _status.Text = $"{Loc.T("cleaning")}: {c.Name(Loc.Lang)}...";
                _sizeLabels[c.Key].Text = Loc.T("cleaningRow"); _sizeLabels[c.Key].ForeColor = Theme.Muted;
                // المحرَّر ينحسب من الفئة نفسها قبل وبعد (مو من فرق مساحة القرص اللي يتأثر بأي برنامج ثاني)،
                // واللي بقى (ملفات مستخدمة) يبين بالقائمة بدل ما نكتب صفر
                var (before, after) = await Task.Run(() => { var b = Cleaner.Measure(c); Cleaner.Clean(c); return (b, Cleaner.Measure(c)); });
                long freed = Math.Max(0, before.Bytes - after.Bytes);
                freedAll += freed; leftAll += after.Bytes;
                SetMeasured(c, after);
                if (freed > 0) report.Add(new(c.Name(Loc.Lang), Theme.FormatSize(freed)));
                _progress.Value = i;
            }
            UpdateTotal(); UpdateHeader();
            _status.Text = Loc.T("doneClean");
            double freedGb = Math.Round(freedAll / 1073741824.0, 2);
            History.Add(freedGb, sel.Select(c => c.Key)); _totalFreed = History.TotalFreedGb(); RefreshHistory();
            Logger.Log($"Cleaned [{string.Join(", ", sel.Select(c => c.Key))}]. Freed {Theme.FormatSize(freedAll)}, left in use {Theme.FormatSize(leftAll)}");
            string? left = leftAll > 0 ? string.Format(Loc.T("leftInUse"), Theme.FormatSize(leftAll)) : null;
            FluentDialog.Report(Loc.T("resultTitle"), $"{Loc.T("cleanOk")}\n{Loc.T("diskFree")} {Theme.Gb(SystemInfo.GetFreeGB())}",
                report, $"{Loc.T("freed")}: {Theme.FormatSize(freedAll)}", left);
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
            FluentDialog.Show($"{Loc.T("ramDone")}\n\n{Loc.T("before")}: {b.freeGb} GB ({b.usedPct}% {Loc.T("used")})\n{Loc.T("after")}: {a.freeGb} GB ({a.usedPct}% {Loc.T("used")})\n{Loc.T("freed")}: {freed} GB", Loc.T("ramTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                FluentDialog.Show(Loc.T("boostDone"), Loc.T("boost"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                await Task.Run(() => { if (!string.IsNullOrEmpty(_prevScheme)) PowerPlan.RestoreScheme(_prevScheme); else PowerPlan.Balanced(); });
                _boosted = false; _btnBoost.Text = Loc.T("boostBtn");
                Logger.Log("Boost reverted");
                FluentDialog.Show(Loc.T("boostRestored"), Loc.T("boost"), MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            var (ok, release) = await Updater.CheckAsync();
            if (!ok) { if (announce) FluentDialog.Show(Loc.T("updFail"), Loc.T("updTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (release == null)
            { if (announce) FluentDialog.Show(Loc.T("updLatest"), Loc.T("updTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (FluentDialog.Show($"{Loc.T("updAvail")}: {release.Version}\n\n{Loc.T("updInstall")}", Loc.T("updTitle"), MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            accepted = true;

            string exe = App.ExePath;
            bool canSelf = !string.IsNullOrEmpty(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase);
            if (!canSelf) { Process.Start(new ProcessStartInfo($"https://github.com/{App.RepoOwner}/{App.RepoName}/releases/latest") { UseShellExecute = true }); return; }

            ShowSection(1);
            _lnkUpdate.Enabled = false;
            _progress.Maximum = 100; _progress.Value = 0; _progress.Visible = true; _status.Text = Loc.T("downloading");
            var progress = new Progress<int>(p => { _progress.Value = Math.Clamp(p, 0, 100); _status.Text = $"{Loc.T("downloading")} {p}%"; });
            // ينزّل بجانب الـ exe ويتحقّق من SHA-256 قبل أي تشغيل
            string newExe = await Updater.DownloadVerifiedAsync(release, progress);
            _status.Text = Loc.T("updReady"); Logger.Log($"Update {App.Version} -> {release.Version}");
            Updater.ApplyAndRestart(newExe);
            Close();
        }
        catch (Exception ex)
        {
            _lnkUpdate.Enabled = true; _progress.Visible = false; _status.Text = "";
            Logger.Log($"Update failed: {ex.Message}");
            if (announce || accepted)
                FluentDialog.Show(ex is InvalidDataException ? Loc.T("updVerifyFail") : Loc.T("updFail"), Loc.T("updTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
