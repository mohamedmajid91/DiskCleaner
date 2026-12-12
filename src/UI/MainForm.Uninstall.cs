using System.Diagnostics;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using DiskCleaner.Core;
using DiskCleaner.Services;

namespace DiskCleaner.UI;

/// <summary>
/// إلغاء التثبيت: قائمة البرامج بأيقوناتها، بطاقة تفاصيل البرنامج المحدد، ثم إزالة كاملة:
/// أداة الإزالة الرسمية، بحث تلقائي عن كل ما تركه البرنامج، وحذفه نهائياً بعد تأكيد واضح.
/// </summary>
public partial class MainForm
{
    private CommandBar _uninBar = null!;
    private CommandButton _btnUninstall = null!, _btnScanLeft = null!, _btnOpenApp = null!, _btnRefApps = null!;
    private SearchBox _appSearchBox = null!;
    private TextBox _appSearch = null!;
    private Label _lblUnin = null!;
    private ListView _lvApps = null!, _lvLeft = null!;
    private ColumnHeader _aName = null!, _aPub = null!, _aVer = null!, _aDate = null!, _aSize = null!;
    private ColumnHeader _lItem = null!, _lType = null!, _lSize = null!;
    private Card _appCard = null!;
    private PictureBox _appIcon = null!;
    private Label _detName = null!, _detPub = null!, _detNone = null!;
    private readonly Label[] _detKey = new Label[4], _detVal = new Label[4];
    private LinkLabel _detLoc = null!;
    private Label _leftTitle = null!, _leftSummary = null!, _leftNote = null!;
    private Button _btnRemoveLeft = null!;
    private readonly ToolTip _uninTips = new();

    private readonly ImageList _appIcons = new() { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new(20, 20) };
    private readonly Dictionary<string, Image> _bigIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _folderSize = new(StringComparer.OrdinalIgnoreCase);   // مفتاح الإزالة ← حجم مجلد التثبيت الفعلي
    private List<InstalledApp> _apps = new();
    private InstalledApp? _leftApp;          // البرنامج اللي بقاياه معروضة
    private string _leftNoteKey = "";
    private bool _uninBusy, _fillingLeft, _selPending, _detLocExists;
    private int _detGen;
    private const string GenericIconKey = "*";

    private static string F(string key, params object[] args) => string.Format(Loc.T(key), args);

    /// <summary>اسم أو مسار لاتيني يبقى بترتيبه داخل واجهة عربية (بدونها "Apple Inc." تطلع ".Apple Inc").</summary>
    private static string L(string s) => s.Length > 0 ? Theme.Ltr(s) : s;

    // ============================ بناء الصفحة ============================
    private void BuildUninstallTab(Panel tp)
    {
        _uninBar = new CommandBar();
        _btnUninstall = new CommandButton(Fluent.IcTrash);
        _btnScanLeft  = new CommandButton(Fluent.IcBroom);
        _btnOpenApp   = new CommandButton(Fluent.IcFolder);
        _btnRefApps   = new CommandButton(Fluent.IcRefresh);
        _uninBar.AddStart(_btnUninstall); _uninBar.AddStart(_btnScanLeft);
        _uninBar.AddSeparator();
        _uninBar.AddStart(_btnOpenApp);
        _uninBar.AddEnd(_btnRefApps);

        _appSearchBox = new SearchBox();
        _appSearch = _appSearchBox.Box;
        _appSearch.TextChanged += (_, _) => PopulateApps();
        _lblUnin = new Label { ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };

        _appIcons.Images.Add(GenericIconKey, GenericAppIcon(20, 11f));
        _lvApps = MakeList(4, 100, ListW, 200);
        _lvApps.MultiSelect = false; _lvApps.HideSelection = false;
        _lvApps.SmallImageList = _appIcons;
        _aName = _lvApps.Columns.Add("Name", 260); _aPub = _lvApps.Columns.Add("Publisher", 150);
        _aVer = _lvApps.Columns.Add("Version", 100); _aDate = _lvApps.Columns.Add("Installed on", 100);
        _aSize = _lvApps.Columns.Add("Size", 85, HorizontalAlignment.Right);
        Theme.EnableSorting(_lvApps);
        _lvApps.Resize += (_, _) => FitFirstColumn(_lvApps);
        _lvApps.SelectedIndexChanged += (_, _) => QueueAppSelected();
        _lvApps.ContextMenuStrip = AppMenu();

        BuildAppCard();

        _leftTitle = new Label { Font = Theme.Semi, ForeColor = Theme.TextCol, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        _leftSummary = new Label { ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true, UseMnemonic = false };
        _lvLeft = MakeList(4, 400, ListW, 150);
        _lvLeft.CheckBoxes = true;
        _lItem = _lvLeft.Columns.Add("Item", 400); _lType = _lvLeft.Columns.Add("Type", 150);
        _lSize = _lvLeft.Columns.Add("Size", 90, HorizontalAlignment.Right);
        Theme.EnableSorting(_lvLeft);
        _lvLeft.Resize += (_, _) => FitFirstColumn(_lvLeft);
        _lvLeft.ItemChecked += (_, _) => { if (!_fillingLeft) UpdateLeftSummary(); };
        _lvLeft.ContextMenuStrip = LeftoverMenu();
        _lvLeft.DoubleClick += (_, _) => OpenLeftover();

        _leftNote = new Label { Font = Theme.Small, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        _btnRemoveLeft = MakeBtn(0, 0, 160, Theme.Danger, Theme.DangerH);

        _btnUninstall.Click  += (_, _) => DoUninstall();
        _btnScanLeft.Click   += (_, _) => DoScanLeftovers();
        _btnOpenApp.Click    += (_, _) => OpenAppFolder(SelApp());
        _btnRefApps.Click    += async (_, _) => await RefreshApps();
        _btnRemoveLeft.Click += async (_, _) => await RemoveChecked();

        tp.Controls.AddRange(new Control[] { _uninBar, _appSearchBox, _lblUnin, _lvApps, _appCard, _leftTitle, _leftSummary, _lvLeft, _leftNote, _btnRemoveLeft });
        tp.Resize += (_, _) => LayoutUninstallTab();
        ShowAppDetails(null);
        ShowLeftoverState();
        LayoutUninstallTab();
    }

    private void BuildAppCard()
    {
        _appCard = new Card();
        _appIcon = new PictureBox { SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Theme.Panel };
        _detName = new Label { Font = Theme.Bold, ForeColor = Theme.TextCol, BackColor = Theme.Panel, AutoEllipsis = true, UseMnemonic = false };
        _detPub = new Label { ForeColor = Theme.Muted, BackColor = Theme.Panel, AutoEllipsis = true, UseMnemonic = false };
        _detLoc = new LinkLabel
        {
            ForeColor = Theme.Muted, BackColor = Theme.Panel, UseMnemonic = false, LinkBehavior = LinkBehavior.HoverUnderline,
            LinkColor = Theme.Link, ActiveLinkColor = Theme.Link, VisitedLinkColor = Theme.Link,
        };
        _detLoc.LinkClicked += (_, _) => OpenAppFolder(SelApp());
        _detNone = new Label { ForeColor = Theme.Muted, BackColor = Theme.Panel, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };
        _appCard.Controls.AddRange(new Control[] { _appIcon, _detName, _detPub, _detLoc, _detNone });
        for (int i = 0; i < 4; i++)
        {
            _detKey[i] = new Label { Font = Theme.Small, ForeColor = Theme.Muted, BackColor = Theme.Panel, AutoEllipsis = true, UseMnemonic = false };
            _detVal[i] = new Label { ForeColor = Theme.TextCol, BackColor = Theme.Panel, AutoEllipsis = true, UseMnemonic = false };
            _appCard.Controls.Add(_detKey[i]); _appCard.Controls.Add(_detVal[i]);
        }
        _appCard.Resize += (_, _) => LayoutAppCard();
    }

    /// <summary>يرتّب الصفحة حسب الحجم، ومعكوسة بالعربي (مثل صفحة العمليات).</summary>
    private void LayoutUninstallTab()
    {
        var tp = _tpUninstall;
        if (_uninBar == null || tp == null || tp.ClientSize.Width < 300) return;
        bool rtl = Loc.IsRtl;
        int cw = tp.ClientSize.Width, W = cw - 12, H = tp.ClientSize.Height;
        Rectangle M(int x, int y, int w, int h) => new(rtl ? cw - x - w : x, y, w, h);

        _uninBar.Bounds = M(4, 4, W, 44);
        _uninBar.Arrange();

        const int y2 = 58, h2 = 32;
        int searchW = Math.Min(280, W / 2 - 40);
        _appSearchBox.Bounds = M(4, y2, searchW, h2);
        _lblUnin.Bounds = M(4 + searchW + 16, y2, W - searchW - 16, h2);

        const int top = 100, cardH = 96, headH = 26, btnH = 34;
        int btnY = H - 12 - btnH;
        int lists = Math.Max(170, btnY - 10 - top - 10 - cardH - 12 - headH - 4);
        int appsH = Math.Max(110, (int)(lists * 0.56));
        int leftH = Math.Max(60, lists - appsH);
        int y = top;
        _lvApps.Bounds = M(4, y, W, appsH); y += appsH + 10;
        _appCard.Bounds = M(4, y, W, cardH); y += cardH + 12;
        int sumW = Math.Min(340, W / 2);
        _leftTitle.Bounds = M(4, y, W - sumW - 8, headH);
        _leftSummary.Bounds = M(4 + W - sumW, y, sumW, headH); y += headH + 4;
        _lvLeft.Bounds = M(4, y, W, leftH);

        int bw = Math.Max(150, TextRenderer.MeasureText(_btnRemoveLeft.Text, Theme.Main).Width + 40);
        _btnRemoveLeft.Bounds = M(4 + W - bw, btnY, bw, btnH);
        _leftNote.Bounds = M(4, btnY, W - bw - 16, btnH);
        LayoutAppCard();
    }

    private void LayoutAppCard()
    {
        if (_appCard == null) return;
        bool rtl = Loc.IsRtl;
        int w = _appCard.ClientSize.Width, h = _appCard.ClientSize.Height;
        if (w < 200) return;
        Rectangle M(int x, int y, int cw, int ch) => new(rtl ? w - x - cw : x, y, cw, ch);

        _detNone.Bounds = new Rectangle(2, 2, w - 4, h - 4);
        _appIcon.Bounds = M(16, 14, 36, 36);
        // حقائق البرنامج (الإصدار، التاريخ، الحجم، النطاق) بعمودين بنهاية البطاقة
        int factW = Math.Clamp((w - 320) / 2, 120, 190);
        int factsX = w - 12 - 2 * factW;
        int infoX = 64, infoW = Math.Max(80, factsX - infoX - 20);
        _detName.Bounds = M(infoX, 12, infoW, 24);
        _detPub.Bounds = M(infoX, 38, infoW, 20);
        _detLoc.Bounds = M(infoX, 62, infoW, 20);
        for (int i = 0; i < 4; i++)
        {
            int x = factsX + (i % 2) * factW, row = i / 2;
            _detKey[i].Bounds = M(x, 12 + row * 40, factW - 12, 17);
            _detVal[i].Bounds = M(x, 29 + row * 40, factW - 12, 20);
        }
        FitLocationText();
    }

    /// <summary>العمود الأول ياخذ العرض الباقي بدل فراغ بآخر القائمة.</summary>
    private static void FitFirstColumn(ListView lv)
    {
        if (lv.Columns.Count == 0) return;
        int rest = 0;
        for (int i = 1; i < lv.Columns.Count; i++) rest += lv.Columns[i].Width;
        lv.Columns[0].Width = Math.Max(160, lv.ClientSize.Width - rest - 4);
    }

    // ============================ قائمة البرامج ============================
    private InstalledApp? SelApp() =>
        _lvApps.SelectedItems.Count > 0 ? _lvApps.SelectedItems[0].Tag as InstalledApp : null;

    /// <summary>قراءة البرامج من الرجستري بالخلفية، بعدين عرضها حسب البحث، والأيقونات تنحمّل بعدها.</summary>
    private async Task RefreshApps()
    {
        _btnRefApps.Enabled = false;
        try
        {
            _apps = await Task.Run(Uninstaller.ListInstalled);
            PopulateApps();
            SetUninStatus(null);
            ShowAppDetails(SelApp());
            await LoadAppIcons();
        }
        catch (Exception ex) { Logger.Log($"App list failed: {ex.Message}"); }
        finally { UpdateUninButtons(); }
    }

    private void PopulateApps()
    {
        string f = _appSearch.Text.Trim();
        string? selKey = SelApp()?.RegKeyPath;
        _lvApps.BeginUpdate();
        _lvApps.Items.Clear();
        foreach (var a in _apps)
        {
            if (f.Length > 0 && !(a.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || a.Publisher.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
            var it = new ListViewItem(L(a.Name)) { Tag = a, ImageKey = _appIcons.Images.ContainsKey(a.RegKeyPath) ? a.RegKeyPath : GenericIconKey };
            it.SubItems.Add(L(a.Publisher));
            it.SubItems.Add(a.Version.Length > 0 ? Theme.Ltr(a.Version) : "");
            it.AddSorted(a.InstallDate is DateTime d ? DateText(d) : "", a.InstallDate ?? DateTime.MinValue);
            long kb = AppSizeKb(a);
            it.AddSorted(kb > 0 ? Theme.FormatSize(kb * 1024) : "", kb);
            _lvApps.Items.Add(it);
            if (a.RegKeyPath == selKey) it.Selected = true;
        }
        _lvApps.EndUpdate();
        if (_lvApps.SelectedItems.Count > 0) _lvApps.SelectedItems[0].EnsureVisible();
        if (_lblUnin.Tag is "count") SetUninStatus(null);
    }

    private static string DateText(DateTime d) => Theme.Ltr(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>الحجم: المقاس فعلياً من مجلد التثبيت إذا انقاس، وإلا تقدير البرنامج نفسه بالرجستري.</summary>
    private long AppSizeKb(InstalledApp a) => _folderSize.TryGetValue(a.RegKeyPath, out var b) && b > 0 ? b / 1024 : a.SizeKb;

    /// <summary>سطر الحالة بجانب البحث: رسالة العملية الجارية، أو (null) عدد البرامج حسب البحث.</summary>
    private void SetUninStatus(string? text)
    {
        _lblUnin.Tag = text == null ? "count" : null;
        if (text == null)
        {
            int shown = _lvApps.Items.Count;
            text = _appSearch.TextLength == 0 ? F("appsCount", _apps.Count)
                 : shown == 0 ? Loc.T("appsNoMatch")
                 : F("appsFiltered", shown, _apps.Count);
        }
        _lblUnin.Text = text;
    }

    private void SetUninBusy(bool busy)
    {
        _uninBusy = busy;
        _tpUninstall.UseWaitCursor = busy;
        UpdateUninButtons();
    }

    private void UpdateUninButtons()
    {
        var app = SelApp();
        _btnUninstall.Enabled = _btnScanLeft.Enabled = !_uninBusy && app != null;
        _btnOpenApp.Enabled = !_uninBusy && app != null && Uninstaller.InstallFolder(app) is string f && Directory.Exists(f);
        _btnRefApps.Enabled = !_uninBusy;
        _btnRemoveLeft.Enabled = !_uninBusy && _lvLeft.CheckedItems.Count > 0;
    }

    /// <summary>تغيير التحديد يطلق حدثين (إلغاء ثم تحديد): نجمعهم بتحديث واحد حتى البطاقة ما ترمش.</summary>
    private void QueueAppSelected()
    {
        if (_selPending) return;
        _selPending = true;
        BeginInvoke(() => { _selPending = false; ShowAppDetails(SelApp()); UpdateUninButtons(); });
    }

    // ============================ بطاقة التفاصيل ============================
    private void ShowAppDetails(InstalledApp? app)
    {
        int gen = ++_detGen;
        bool has = app != null;
        foreach (Control c in _appCard.Controls) c.Visible = has ? c != _detNone : c == _detNone;
        if (app == null) { _detNone.Text = Loc.T("detNone"); return; }

        _detName.Text = L(app.Name);
        _detPub.Text = app.Publisher.Length > 0 ? L(app.Publisher) : Loc.T("notSpecified");
        _detVal[0].Text = app.Version.Length > 0 ? Theme.Ltr(app.Version) : Loc.T("notSpecified");
        _detVal[1].Text = app.InstallDate is DateTime d ? DateText(d) : Loc.T("notSpecified");
        _detVal[3].Text = Loc.T(app.PerUser ? "forUser" : app.Is32Bit ? "forAll32" : "forAll64");

        string? loc = Uninstaller.InstallFolder(app);
        _detLocExists = loc != null && Directory.Exists(loc);
        _detLoc.Tag = loc ?? "";
        _uninTips.SetToolTip(_detLoc, loc ?? "");
        FitLocationText();
        SetSizeText(app);

        _appIcon.Image = _bigIcons.TryGetValue(app.RegKeyPath, out var big) ? big : null;
        if (_appIcon.Image == null) LoadBigIcon(app, gen);
        if (!_folderSize.ContainsKey(app.RegKeyPath) && Uninstaller.OwnFolder(app) is string own) MeasureAppFolder(app, own, gen);
    }

    private void SetSizeText(InstalledApp app)
    {
        long kb = AppSizeKb(app);
        bool measuring = !_folderSize.ContainsKey(app.RegKeyPath) && Uninstaller.OwnFolder(app) != null;
        _detVal[2].Text = kb > 0 ? Theme.FormatSize(kb * 1024) : measuring ? Loc.T("measuring") : Loc.T("notSpecified");
    }

    /// <summary>المسار يبين كامل إذا يكفي، وإلا يختصر من النص ويبقى أوله وآخره (مثل C:\...\App\bin).</summary>
    private void FitLocationText()
    {
        string full = _detLoc.Tag as string ?? "";
        if (full.Length == 0) { _detLoc.Text = Loc.T("noLocation"); _detLoc.LinkArea = new LinkArea(0, 0); return; }
        // مجلد مسجّل بس محذوف: البرنامج انشال بدون ما ينظّف تسجيله، فنكتب ذلك بجانب المسار
        string suffix = _detLocExists ? "" : "  " + Loc.T("folderMissing");
        int room = _detLoc.Width - 6 - (suffix.Length > 0 ? TextRenderer.MeasureText(suffix, _detLoc.Font).Width : 0);
        string path = Theme.Ltr(FitPath(full, _detLoc.Font, room));
        _detLoc.Text = path + suffix;
        _detLoc.LinkArea = _detLocExists ? new LinkArea(0, path.Length) : new LinkArea(0, 0);
    }

    private static string FitPath(string path, Font font, int width)
    {
        const TextFormatFlags f = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        int Measure(string s) => TextRenderer.MeasureText(s, font, Size.Empty, f).Width;
        if (width <= 30 || Measure(path) <= width) return path;
        var parts = path.Split('\\');
        if (parts.Length < 3) return path;
        string head = parts[0] + "\\", tail = "";
        for (int i = parts.Length - 1; i > 0; i--)
        {
            string next = "\\" + parts[i] + tail;
            if (Measure(head + "..." + next) > width) break;
            tail = next;
        }
        return head + "..." + (tail.Length > 0 ? tail : "\\" + parts[^1]);
    }

    private async void MeasureAppFolder(InstalledApp app, string folder, int gen)
    {
        long size = await Task.Run(() => Uninstaller.DirSize(folder));
        _folderSize[app.RegKeyPath] = size;
        if (gen == _detGen) SetSizeText(app);
        if (size <= 0) return;
        var row = _lvApps.Items.Cast<ListViewItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, app));
        if (row != null) { row.SubItems[4].Text = Theme.FormatSize(size); row.SubItems[4].Tag = size / 1024; }
    }

    private async void LoadBigIcon(InstalledApp app, int gen)
    {
        var img = await Task.Run(() => (Image?)LoadAppIcon(app, large: true));
        img ??= GenericAppIcon(36, 18f);
        _bigIcons[app.RegKeyPath] = img;
        if (gen == _detGen) _appIcon.Image = img;
    }

    private void OpenAppFolder(InstalledApp? app)
    {
        if (app == null || Uninstaller.InstallFolder(app) is not string f || !Directory.Exists(f)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{f}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Logger.Log($"Open folder failed: {ex.Message}"); }
    }

    // ============================ أيقونات البرامج ============================
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    /// <summary>أيقونات القائمة بالخلفية: البرامج تبين فوراً بأيقونة عامة، وتتبدّل لما تجهز.</summary>
    private async Task LoadAppIcons()
    {
        var todo = _apps.Where(a => !_appIcons.Images.ContainsKey(a.RegKeyPath)).ToList();
        if (todo.Count == 0) return;
        var loaded = await Task.Run(() => todo.Select(a => (a.RegKeyPath, Img: LoadAppIcon(a, large: false))).ToList());
        foreach (var (key, img) in loaded)
        {
            if (img == null || _appIcons.Images.ContainsKey(key)) { img?.Dispose(); continue; }
            using (img) _appIcons.Images.Add(key, Center(img, 20));
        }
        _lvApps.BeginUpdate();
        foreach (ListViewItem it in _lvApps.Items)
            if (it.Tag is InstalledApp a && _appIcons.Images.ContainsKey(a.RegKeyPath)) it.ImageKey = a.RegKeyPath;
        _lvApps.EndUpdate();
    }

    /// <summary>الأيقونة من DisplayIcon (مثل "C:\App\app.exe",0 أو ملف .ico)، أو null.</summary>
    private static Bitmap? LoadAppIcon(InstalledApp app, bool large)
    {
        var (file, index) = ParseIconPath(app.IconPath);
        if (file == null) return null;
        try
        {
            int s = large ? 32 : 16;
            if (file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) { using var ico = new Icon(file, s, s); return ico.ToBitmap(); }
            var h = new IntPtr[1];
            uint n = large ? ExtractIconEx(file, index, h, null, 1) : ExtractIconEx(file, index, null, h, 1);
            if (n == 0 || h[0] == IntPtr.Zero) return null;
            try { using var ico = Icon.FromHandle(h[0]); return ico.ToBitmap(); }
            finally { DestroyIcon(h[0]); }
        }
        catch { return null; }
    }

    private static (string? File, int Index) ParseIconPath(string raw)
    {
        string s = Environment.ExpandEnvironmentVariables(raw.Trim());
        if (s.Length == 0) return (null, 0);
        int index = 0;
        if (s.StartsWith('"'))
        {
            int q = s.IndexOf('"', 1);
            if (q < 0) return (null, 0);
            string rest = s[(q + 1)..].Trim();
            s = s[1..q];
            if (rest.StartsWith(',')) int.TryParse(rest[1..].Trim(), out index);
        }
        else
        {
            int c = s.LastIndexOf(',');
            if (c > 0 && int.TryParse(s[(c + 1)..].Trim(), out var i)) { index = i; s = s[..c]; }
        }
        s = s.Trim().Trim('"');
        return File.Exists(s) ? (s, index) : (null, 0);
    }

    private static Bitmap Center(Image img, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.DrawImage(img, (size - img.Width) / 2, (size - img.Height) / 2, img.Width, img.Height);
        return bmp;
    }

    /// <summary>أيقونة عامة لبرنامج ما إله أيقونة (رمز التطبيقات بلون خافت، خلفية شفافة).</summary>
    private static Bitmap GenericAppIcon(int size, float glyphPt)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var b = new SolidBrush(Theme.Muted);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(Fluent.IcApps, Fluent.Icons(glyphPt), b, new RectangleF(0, 0, size, size), sf);
        return bmp;
    }

    // ============================ إلغاء التثبيت ============================
    /// <summary>
    /// تأكيد واحد (مع تنبيه النسخ الاحتياطي)، أداة الإزالة الرسمية، بحث تلقائي عن البقايا، ثم عرض
    /// المؤكد منها للحذف مباشرة. إذا ألغى المستخدم، البقايا تبقى بالقائمة للمراجعة.
    /// </summary>
    private async void DoUninstall()
    {
        var app = SelApp();
        if (app == null || _uninBusy) return;
        long kb = AppSizeKb(app);
        if (!FluentDialog.Confirm(F("unConfirmTitle", L(app.Name)), Loc.T("unConfirmText"),
                new[] { new FluentDialog.Item(L(app.Name), kb > 0 ? Theme.FormatSize(kb * 1024) : null) }, null, Loc.T("unWarn"), Loc.T("uUninstall")))
            return;

        var others = _apps.Where(a => !ReferenceEquals(a, app)).ToList();
        SetUninBusy(true);
        ClearLeftovers();
        SetUninStatus(F("uninstalling", L(app.Name)));
        bool still = true;
        var items = new List<Leftover>();
        try
        {
            still = await Task.Run(() => { Uninstaller.RunNativeUninstaller(app); return Uninstaller.IsStillInstalled(app); });
            if (!still)
            {
                SetUninStatus(F("scanningLeft", L(app.Name)));
                items = await Task.Run(() => Uninstaller.ScanLeftovers(app, others));
            }
        }
        catch (Exception ex) { Logger.Log($"Uninstall failed for {app.Name}: {ex.Message}"); }
        finally { SetUninBusy(false); }

        await RefreshApps();
        Activate();   // نافذة أداة الإزالة كانت بالواجهة
        if (still)
        {
            FluentDialog.Show(F("stillInstalled", L(app.Name)), Loc.T("tabUninstall"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        ShowLeftovers(app, items, installed: false);
        var sure = items.Where(i => i.Recommended).ToList();
        if (items.Count == 0)
            FluentDialog.Report(Loc.T("rmDoneTitle"), F("rmDoneAll", L(app.Name)), Array.Empty<FluentDialog.Item>(), null, null);
        else if (sure.Count > 0)
            await ConfirmAndRemove(app, sure);
    }

    private async void DoScanLeftovers()
    {
        var app = SelApp();
        if (app == null || _uninBusy) return;
        var others = _apps.Where(a => !ReferenceEquals(a, app)).ToList();
        SetUninBusy(true);
        ClearLeftovers();
        SetUninStatus(F("scanningLeft", L(app.Name)));
        try
        {
            var (items, installed) = await Task.Run(() => (Uninstaller.ScanLeftovers(app, others), Uninstaller.IsStillInstalled(app)));
            ShowLeftovers(app, items, installed);
        }
        catch (Exception ex) { Logger.Log($"Leftover scan failed for {app.Name}: {ex.Message}"); }
        finally { SetUninBusy(false); SetUninStatus(null); }
    }

    // ============================ البقايا ============================
    private void ClearLeftovers()
    {
        _fillingLeft = true;
        _lvLeft.Items.Clear();
        _fillingLeft = false;
        _leftApp = null; _leftNoteKey = "";
        _leftTitle.Text = Loc.T("leftTitle");
        _leftNote.Text = ""; _leftSummary.Text = "";
        UpdateUninButtons();
    }

    private void ShowLeftovers(InstalledApp app, List<Leftover> items, bool installed)
    {
        _leftApp = app;
        _fillingLeft = true;
        _lvLeft.BeginUpdate();
        _lvLeft.Items.Clear();
        // المؤكد أولاً، والمجلدات قبل الاختصارات والرجستري، والأكبر قبل الأصغر
        foreach (var lo in items.OrderByDescending(i => i.Recommended).ThenBy(i => i.Kind != LeftoverKind.Directory).ThenByDescending(i => i.Size))
        {
            var it = new ListViewItem(L(ItemText(lo))) { Tag = lo, Checked = lo.Recommended };
            it.SubItems.Add(ReasonText(lo.Reason));
            it.AddSorted(SizeText(lo), lo.Size);
            if (!lo.Recommended) it.ForeColor = Theme.Muted;
            _lvLeft.Items.Add(it);
        }
        _lvLeft.EndUpdate();
        _fillingLeft = false;
        _leftNoteKey = items.Count == 0 ? "" : installed ? "leftLive" : items.All(i => i.Recommended) ? "leftAllSure" : "leftReview";
        ShowLeftoverState();
    }

    private void ShowLeftoverState()
    {
        _leftTitle.Text = _leftApp != null ? F("leftOf", L(_leftApp.Name)) : Loc.T("leftTitle");
        _leftNote.Text = _leftApp == null ? Loc.T("leftHint")
            : _lvLeft.Items.Count == 0 ? F("noLeft", L(_leftApp.Name))
            : _leftNoteKey.Length > 0 ? Loc.T(_leftNoteKey) : "";
        UpdateLeftSummary();
    }

    private void UpdateLeftSummary()
    {
        int all = _lvLeft.Items.Count;
        var sel = _lvLeft.CheckedItems.Cast<ListViewItem>().Select(i => (Leftover)i.Tag!).ToList();
        _leftSummary.Text = all == 0 ? "" : F("leftSel", sel.Count, all, Theme.FormatSize(sel.Sum(l => l.Size)));
        UpdateUninButtons();
    }

    private static string ItemText(Leftover l) => l.Kind == LeftoverKind.RegistryValue ? $@"{l.Path}\{l.ValueName}" : l.Path;
    private static string SizeText(Leftover l) => l.Kind is LeftoverKind.Directory or LeftoverKind.File ? Theme.FormatSize(l.Size) : "";
    private static string ReasonText(LeftoverReason r) => Loc.T("left" + r);

    /// <summary>العمود الصغير بنافذة التأكيد: الحجم، أو نوع مختصر للرجستري (الوصف الكامل ما يكفيه المكان).</summary>
    private static string DialogDetail(Leftover l) => l.Kind switch
    {
        LeftoverKind.Directory or LeftoverKind.File => Theme.FormatSize(l.Size),
        LeftoverKind.RegistryValue => Loc.T("dlgStartup"),
        _ => Loc.T("dlgReg"),
    };

    /// <summary>مسار مجلد البيانات بشكل قصير (%APPDATA%\...) حتى ما ينكسر على أكثر من سطر.</summary>
    private static string ShortPath(string path)
    {
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return roaming.Length > 0 && path.StartsWith(roaming, StringComparison.OrdinalIgnoreCase) ? "%APPDATA%" + path[roaming.Length..] : path;
    }

    private async Task RemoveChecked()
    {
        var list = _lvLeft.CheckedItems.Cast<ListViewItem>().Select(i => (Leftover)i.Tag!).ToList();
        if (list.Count == 0 || _uninBusy) return;
        await ConfirmAndRemove(_leftApp, list);
    }

    /// <summary>
    /// تأكيد بقائمة ما راح ينحذف وحجمه، مع تنبيه النسخ الاحتياطي، ثم حذف نهائي. اللي انحذف ينشال من
    /// القائمة، واللي بقى (مقفول أو فشل) يبقى ظاهر، والنتيجة تبين المساحة المحررة وأي شي يحتاج انتباه.
    /// </summary>
    private async Task ConfirmAndRemove(InstalledApp? app, List<Leftover> items)
    {
        var rows = items.Select(l => new FluentDialog.Item(ItemText(l), DialogDetail(l))).ToList();
        string title = app != null ? F("rmTitle", L(app.Name)) : Loc.T("rmTitleAny");
        string total = F("rmTotal", items.Count, Theme.FormatSize(items.Sum(l => l.Size)));
        if (!FluentDialog.Confirm(title, Loc.T("rmText"), rows, total, Loc.T("unWarn"), Loc.T("rmOk"))) return;

        SetUninBusy(true);
        SetUninStatus(Loc.T("removingLeft"));
        var progress = new Progress<Leftover>(l => { if (_uninBusy) SetUninStatus(F("removingItem", L(ShortName(l)))); });
        RemoveResult r;
        HashSet<Leftover> gone;
        try
        {
            r = await Task.Run(() => Uninstaller.RemoveLeftovers(items, progress));
            gone = await Task.Run(() => items.Where(l => !Uninstaller.Exists(l)).ToHashSet());
        }
        catch (Exception ex)
        {
            Logger.Log($"Leftover removal failed: {ex.Message}");
            SetUninBusy(false); SetUninStatus(null);
            return;
        }
        SetUninBusy(false);
        SetUninStatus(null);

        _fillingLeft = true;
        foreach (var it in _lvLeft.Items.Cast<ListViewItem>().Where(i => gone.Contains((Leftover)i.Tag!)).ToList()) _lvLeft.Items.Remove(it);
        _fillingLeft = false;
        ShowLeftoverState();
        UpdateHeader();
        if (gone.Any(l => l.Reason == LeftoverReason.UninstallEntry)) await RefreshApps();

        bool complete = app != null && r.Failed == 0 && r.AtRestart == 0 && _lvLeft.Items.Count == 0;
        string text = complete ? F("rmDoneAll", L(app!.Name)) : F("rmDoneCount", r.Removed);
        if (r.RegistryBackup.Length > 0) text += "\n\n" + F("rmRegBackup", Theme.Ltr(ShortPath(r.RegistryBackup)));
        var notes = new List<string>();
        if (r.AtRestart > 0) notes.Add(F("rmRestart", r.AtRestart));
        if (r.Failed > 0) notes.Add(F("rmFailed", r.Failed));
        if (r.ClosedPrograms > 0) notes.Add(F("rmClosed", r.ClosedPrograms));
        FluentDialog.Report(Loc.T("rmDoneTitle"), text, Array.Empty<FluentDialog.Item>(),
            F("rmFreed", Theme.FormatSize(r.FreedBytes)), notes.Count > 0 ? string.Join("\n", notes) : null);
    }

    private static string ShortName(Leftover l) => l.Kind == LeftoverKind.RegistryValue ? l.ValueName
        : Path.GetFileName(l.Path.TrimEnd('\\')) is { Length: > 0 } n ? n : l.Path;

    private void OpenLeftover()
    {
        if (_lvLeft.SelectedItems.Count == 0 || _lvLeft.SelectedItems[0].Tag is not Leftover l) return;
        if (l.Kind == LeftoverKind.Directory && Directory.Exists(l.Path))
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{l.Path}\"") { UseShellExecute = true }); } catch { }
        else if (l.Kind == LeftoverKind.File && File.Exists(l.Path)) OpenLocation(l.Path);
    }

    private void CheckAllLeftovers(bool on)
    {
        _fillingLeft = true;
        foreach (ListViewItem it in _lvLeft.Items) it.Checked = on;
        _fillingLeft = false;
        UpdateLeftSummary();
    }

    // ============================ القوائم المنبثقة ============================
    private ContextMenuStrip AppMenu()
    {
        var unin = new ToolStripMenuItem(); var scan = new ToolStripMenuItem(); var open = new ToolStripMenuItem();
        unin.Click += (_, _) => DoUninstall();
        scan.Click += (_, _) => DoScanLeftovers();
        open.Click += (_, _) => OpenAppFolder(SelApp());
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[] { unin, scan, new ToolStripSeparator(), open });
        menu.Opening += (_, e) =>
        {
            unin.Text = Loc.T("uUninstall"); scan.Text = Loc.T("uScanLeft"); open.Text = Loc.T("uOpenLoc");
            unin.Enabled = _btnUninstall.Enabled; scan.Enabled = _btnScanLeft.Enabled; open.Enabled = _btnOpenApp.Enabled;
            e.Cancel = SelApp() == null;
        };
        return menu;
    }

    private ContextMenuStrip LeftoverMenu()
    {
        var open = new ToolStripMenuItem(); var copy = new ToolStripMenuItem();
        var all = new ToolStripMenuItem(); var none = new ToolStripMenuItem();
        all.Click += (_, _) => CheckAllLeftovers(true);
        none.Click += (_, _) => CheckAllLeftovers(false);
        open.Click += (_, _) => OpenLeftover();
        copy.Click += (_, _) =>
        {
            var text = _lvLeft.SelectedItems.Cast<ListViewItem>().Select(i => ItemText((Leftover)i.Tag!)).ToList();
            if (text.Count > 0) try { Clipboard.SetText(string.Join(Environment.NewLine, text)); } catch { }
        };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[] { open, copy, new ToolStripSeparator(), all, none });
        menu.Opening += (_, e) =>
        {
            open.Text = Loc.T("openLocation"); copy.Text = Loc.T("copyPath");
            all.Text = Loc.T("checkAll"); none.Text = Loc.T("checkNone");
            var l = _lvLeft.SelectedItems.Count > 0 ? _lvLeft.SelectedItems[0].Tag as Leftover : null;
            open.Enabled = l?.Kind is LeftoverKind.Directory or LeftoverKind.File;
            copy.Enabled = l != null;
            all.Enabled = none.Enabled = !_uninBusy;
            e.Cancel = _lvLeft.Items.Count == 0;
        };
        return menu;
    }

    // ============================ اللغة ============================
    private void ApplyUninstallLanguage()
    {
        _btnUninstall.Text = Loc.T("uUninstall"); _btnScanLeft.Text = Loc.T("uScanLeft");
        _btnOpenApp.Text = Loc.T("uOpenLoc"); _btnRefApps.Text = Loc.T("uRefresh");
        _btnRemoveLeft.Text = Loc.T("uRemoveLeft");
        _aName.Text = Loc.T("colName"); _aPub.Text = Loc.T("colPublisher"); _aVer.Text = Loc.T("colVersion");
        _aDate.Text = Loc.T("colInstalled"); _aSize.Text = Loc.T("colSize");
        _lItem.Text = Loc.T("colItem"); _lType.Text = Loc.T("colType"); _lSize.Text = Loc.T("colSize");
        _appSearch.PlaceholderText = Loc.T("searchApp");
        _detKey[0].Text = Loc.T("colVersion"); _detKey[1].Text = Loc.T("colInstalled");
        _detKey[2].Text = Loc.T("detSize"); _detKey[3].Text = Loc.T("detFor");
        foreach (ListViewItem it in _lvLeft.Items)
            if (it.Tag is Leftover l) { it.Text = L(ItemText(l)); it.SubItems[1].Text = ReasonText(l.Reason); it.SubItems[2].Text = SizeText(l); }
        PopulateApps();   // التاريخ والحجم يتبعون اتجاه اللغة
        if (!_uninBusy) SetUninStatus(null);
        ShowAppDetails(SelApp());
        if (!_uninBusy) ShowLeftoverState();
        LayoutUninstallTab();
    }
}
