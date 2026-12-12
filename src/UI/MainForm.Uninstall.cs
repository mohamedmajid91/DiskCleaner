using DiskCleaner.Core;
using DiskCleaner.Services;

namespace DiskCleaner.UI;

public partial class MainForm
{
    private Button _btnRefApps = null!, _btnUninstall = null!, _btnScanLeft = null!, _btnRemoveLeft = null!;
    private Label _lblUnin = null!;
    private TextBox _appSearch = null!;
    private ListView _lvApps = null!, _lvLeft = null!;
    private ColumnHeader _aName = null!, _aPub = null!, _aVer = null!, _aSize = null!;
    private ColumnHeader _lType = null!, _lSize = null!, _lPath = null!;
    private List<InstalledApp> _apps = new();

    private void BuildUninstallTab(Panel tp)
    {
        _btnRefApps   = MakeBtn(4, 8, 120, Theme.Accent, Theme.AccentH);  _btnRefApps.Size = new(120, 30);
        _btnUninstall = MakeBtn(132, 8, 120, Theme.Gray, Theme.GrayH);    _btnUninstall.Size = new(120, 30);
        _btnScanLeft  = MakeBtn(260, 8, 130, Theme.Gray, Theme.GrayH);    _btnScanLeft.Size = new(130, 30);
        _appSearch = new TextBox { Location = new(528, 10), Size = new(200, 26), BackColor = Theme.Panel, ForeColor = Theme.TextCol,
            BorderStyle = BorderStyle.FixedSingle, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _appSearch.TextChanged += (_, _) => PopulateApps();
        _lblUnin = new Label { ForeColor = Theme.Muted, Location = new(4, 42), Size = new(724, 20), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };

        _lvApps = MakeList(4, 66, ListW, 232);
        _lvApps.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _aName = _lvApps.Columns.Add("Name", 300); _aPub = _lvApps.Columns.Add("Publisher", 200);
        _aVer = _lvApps.Columns.Add("Version", 110); _aSize = _lvApps.Columns.Add("Size", 90);
        Theme.EnableSorting(_lvApps);

        _lvLeft = MakeList(4, 306, ListW, 246);
        _lvLeft.CheckBoxes = true;
        _lvLeft.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _lType = _lvLeft.Columns.Add("Type", 90); _lSize = _lvLeft.Columns.Add("Size", 90); _lPath = _lvLeft.Columns.Add("Path", 520);

        _btnRemoveLeft = MakeBtn(4, 560, ListW, Theme.Accent, Theme.AccentH); _btnRemoveLeft.Size = new(ListW, 40);
        _btnRemoveLeft.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        _btnRefApps.Click    += async (_, _) => await RefreshApps();
        _btnUninstall.Click  += (_, _) => DoUninstall();
        _btnScanLeft.Click   += (_, _) => DoScanLeftovers();
        _btnRemoveLeft.Click += async (_, _) => await DoRemoveLeftovers();

        tp.Controls.AddRange(new Control[] { _btnRefApps, _btnUninstall, _btnScanLeft, _appSearch, _lblUnin, _lvApps, _lvLeft, _btnRemoveLeft });
    }

    private InstalledApp? SelApp() =>
        _lvApps.SelectedItems.Count > 0 ? _lvApps.SelectedItems[0].Tag as InstalledApp : null;

    /// <summary>قراءة البرامج من الرجستري بالخلفية، بعدين عرضها حسب البحث.</summary>
    private async Task RefreshApps()
    {
        _btnRefApps.Enabled = false;
        try { _apps = await Task.Run(Uninstaller.ListInstalled); PopulateApps(); }
        catch (Exception ex) { Logger.Log($"App list failed: {ex.Message}"); }
        finally { _btnRefApps.Enabled = true; }
    }

    private void PopulateApps()
    {
        string f = _appSearch.Text.Trim();
        _lvApps.BeginUpdate();
        _lvApps.Items.Clear();
        foreach (var a in _apps)
        {
            if (f.Length > 0 && !(a.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || a.Publisher.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
            var it = new ListViewItem(a.Name) { Tag = a };
            it.SubItems.Add(a.Publisher);
            it.SubItems.Add(a.Version);
            it.AddSorted(a.SizeKb > 0 ? Theme.FormatSize(a.SizeKb * 1024) : "-", a.SizeKb);
            _lvApps.Items.Add(it);
        }
        _lvApps.EndUpdate();
        if (_lblUnin.Text.Length == 0 || _lblUnin.Tag is "count")
        { _lblUnin.Text = string.Format(Loc.T("appsCount"), _lvApps.Items.Count); _lblUnin.Tag = "count"; }
    }

    private void DoUninstall()
    {
        var app = SelApp();
        if (app == null) { FluentDialog.Show(Loc.T("selectAppFirst"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (FluentDialog.Show($"{Loc.T("confirmUninstall")}\n\n{app.Name}", Loc.T("tabUninstall"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        _lblUnin.Text = Loc.T("uninstalling"); _lblUnin.Tag = null; SetUninBusy(true); _lvLeft.Items.Clear();
        // إذا البرنامج بعده مثبّت بعد ما طلعت أداة الإزالة (ألغاها المستخدم، أو نسخت نفسها لـ Temp وبعدها شغّالة)
        // ما نفحص؛ وإلا راح نعرض البرنامج كله كبقايا.
        Task.Run(() => { Uninstaller.RunNativeUninstaller(app); return Uninstaller.IsStillInstalled(app) ? null : Uninstaller.ScanLeftovers(app); })
            .ContinueWith(t => BeginInvoke((MethodInvoker)(() =>
            {
                SetUninBusy(false);
                if (t.Result == null)
                {
                    _lblUnin.Text = Loc.T("stillInstShort");
                    FluentDialog.Show(Loc.T("stillInstalled"), Loc.T("tabUninstall"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else PopulateLeftovers(t.Result, stillInstalled: false);
            })));
    }

    private void DoScanLeftovers()
    {
        var app = SelApp();
        if (app == null) { FluentDialog.Show(Loc.T("selectAppFirst"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        _lblUnin.Text = Loc.T("scanningLeft"); _lblUnin.Tag = null; SetUninBusy(true);
        Task.Run(() => (items: Uninstaller.ScanLeftovers(app), installed: Uninstaller.IsStillInstalled(app)))
            .ContinueWith(t => BeginInvoke((MethodInvoker)(() => { SetUninBusy(false); PopulateLeftovers(t.Result.items, t.Result.installed); })));
    }

    private void PopulateLeftovers(List<Leftover> items, bool stillInstalled)
    {
        _lvLeft.Items.Clear();
        foreach (var lo in items)
        {
            // نحدّد مسبقاً فقط العناصر الآمنة؛ الباقي يراجعه المستخدم ويختار بنفسه
            var it = new ListViewItem(KindText(lo.Kind)) { Tag = lo, Checked = lo.Recommended };
            it.SubItems.Add(lo.Kind == LeftoverKind.Registry ? "-" : Theme.FormatSize(lo.Size));
            it.SubItems.Add(lo.Path);
            if (!lo.Recommended) it.ForeColor = Theme.Muted;
            _lvLeft.Items.Add(it);
        }
        _lblUnin.Text = items.Count == 0 ? Loc.T("noLeft") : stillInstalled ? Loc.T("leftLive") : Loc.T("leftFound");
    }

    private async Task DoRemoveLeftovers()
    {
        var list = _lvLeft.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (Leftover)i.Tag!).ToList();
        if (list.Count == 0) return;
        if (FluentDialog.Show(Loc.T("confirmRemoveLeft"), Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        SetUninBusy(true); _lblUnin.Text = Loc.T("removingLeft"); _lblUnin.Tag = null;
        (int removed, int skipped, string backup) r;
        try { r = await Task.Run(() => Uninstaller.RemoveLeftovers(list)); }
        finally { SetUninBusy(false); }
        var (removed, skipped, backup) = r;
        _lvLeft.Items.Clear(); _lblUnin.Text = "";
        await RefreshApps(); UpdateHeader();
        FluentDialog.Show($"{string.Format(Loc.T("removedLeft"), removed, skipped)}\n{backup}", Loc.T("tabUninstall"), MessageBoxButtons.OK,
            skipped > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private void SetUninBusy(bool busy)
    { _btnUninstall.Enabled = _btnScanLeft.Enabled = _btnRefApps.Enabled = _btnRemoveLeft.Enabled = !busy; }

    private static string KindText(LeftoverKind k) => k switch
    {
        LeftoverKind.File => Loc.T("kindFile"),
        LeftoverKind.Directory => Loc.T("kindDir"),
        _ => Loc.T("kindReg"),
    };

    private void ApplyUninstallLanguage()
    {
        _btnRefApps.Text = Loc.T("uRefresh"); _btnUninstall.Text = Loc.T("uUninstall");
        _btnScanLeft.Text = Loc.T("uScanLeft"); _btnRemoveLeft.Text = Loc.T("uRemoveLeft");
        _aName.Text = Loc.T("colName"); _aPub.Text = Loc.T("colPublisher"); _aVer.Text = Loc.T("colVersion"); _aSize.Text = Loc.T("colSize");
        _lType.Text = Loc.T("colType"); _lSize.Text = Loc.T("colSize"); _lPath.Text = Loc.T("colPath");
        _appSearch.PlaceholderText = Loc.T("searchApp");
        if (_lblUnin.Tag is "count") _lblUnin.Text = string.Format(Loc.T("appsCount"), _lvApps.Items.Count);
    }
}
