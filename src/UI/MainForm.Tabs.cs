using System.Diagnostics;
using DiskCleaner.Core;
using DiskCleaner.Services;

namespace DiskCleaner.UI;

public partial class MainForm
{
    // ---- الملفات الكبيرة ----
    private ComboBox _cmbLarge = null!;
    private Button _btnScanLarge = null!, _btnDelLarge = null!;
    private Label _lblLarge = null!;
    private ListView _lvLarge = null!;
    private ColumnHeader _lgName = null!, _lgSize = null!, _lgPath = null!;
    private CancellationTokenSource? _largeCts;

    // ---- المكرّرات ----
    private ComboBox _cmbDup = null!;
    private Button _btnScanDup = null!, _btnSelDup = null!, _btnDelDup = null!;
    private Label _lblDup = null!;
    private ListView _lvDup = null!;
    private ColumnHeader _dName = null!, _dSize = null!, _dCopies = null!, _dPath = null!;
    private CancellationTokenSource? _dupCts;

    // ---- بدء التشغيل ----
    private Button _btnRefStartup = null!, _btnEnStartup = null!, _btnDisStartup = null!;
    private ListView _lvStartup = null!;
    private ColumnHeader _sName = null!, _sStatus = null!, _sScope = null!, _sCmd = null!;

    // ---- العمليات ----
    private Button _btnRefProc = null!, _btnKill = null!, _btnSuspend = null!, _btnResume = null!, _btnPrioNormal = null!, _btnPrioBelow = null!, _btnPrioIdle = null!;
    private Button _btnPwrHigh = null!, _btnPwrBal = null!;
    private Label _lblPrio = null!, _lblPowerNow = null!;
    private TextBox _procSearch = null!;
    private CommandBar _procBar = null!;
    private SearchBox _procSearchBox = null!;
    private List<ProcGroup> _procList = new();
    private readonly ProcessSampler _sampler = new();
    private ListView _lvProc = null!;
    private ColumnHeader _pName = null!, _pPub = null!, _pPid = null!, _pCpu = null!, _pMem = null!;

    // ---- الجدولة ----
    private Label _lblSchedStatus = null!, _lblSchedInfo = null!;
    private Button _btnSchedOn = null!, _btnSchedOff = null!;

    // ---- السجل ----
    private Label _lblTotalFreed = null!;
    private Button _btnClearHist = null!;
    private ListView _lvHist = null!;
    private ColumnHeader _hDate = null!, _hFreed = null!, _hCats = null!;

    private static readonly AnchorStyles Fill = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
    private static readonly AnchorStyles TopRight = AnchorStyles.Top | AnchorStyles.Right;

    /// <summary>عرض كل القوائم: من x = 4 لحد 728 (عرض منطقة المحتوى). قبل كانت بعضها 576 وتترك فراغ يمين.</summary>
    private const int ListW = 724;

    private static void StyleList(ListView lv) { lv.View = View.Details; lv.FullRowSelect = true; lv.BackColor = Theme.Panel; lv.ForeColor = Theme.TextCol; lv.Anchor = Fill; }

    private void FillDrives(ComboBox c)
    {
        c.Items.Clear();
        foreach (var d in SystemInfo.FixedDrives()) c.Items.Add(d.Name);
        if (c.Items.Count > 0) c.SelectedIndex = 0;
    }

    private static ComboBox MakeDriveCombo()
    {
        var c = new ComboBox { Location = new(4, 12), Size = new(90, 26), DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Panel, ForeColor = Theme.TextCol, FlatStyle = FlatStyle.Standard };
        Theme.DarkControl(c, "DarkMode_CFD");
        return c;
    }

    /// <summary>قائمة ملفات: كليك يمين (فتح المكان / نسخ المسار) ودبل كليك يفتح المكان.</summary>
    private void AttachFileMenu(ListView lv, int pathCol)
    {
        var open = new ToolStripMenuItem();
        var copy = new ToolStripMenuItem();
        open.Click += (_, _) => { if (lv.SelectedItems.Count > 0) OpenLocation(lv.SelectedItems[0].SubItems[pathCol].Text); };
        copy.Click += (_, _) =>
        {
            var paths = lv.SelectedItems.Cast<ListViewItem>().Select(i => i.SubItems[pathCol].Text).ToList();
            if (paths.Count > 0) try { Clipboard.SetText(string.Join(Environment.NewLine, paths)); } catch { }
        };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[] { open, copy });
        menu.Opening += (_, e) => { open.Text = Loc.T("openLocation"); copy.Text = Loc.T("copyPath"); e.Cancel = lv.SelectedItems.Count == 0; };
        lv.ContextMenuStrip = menu;
        lv.DoubleClick += (_, _) => { if (lv.SelectedItems.Count > 0) OpenLocation(lv.SelectedItems[0].SubItems[pathCol].Text); };
    }

    private static void OpenLocation(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Logger.Log($"Open location failed: {ex.Message}"); }
    }

    /// <summary>سطر الحالة تحت الأزرار بعرض القائمة كامل، حتى ما ينقص النص.</summary>
    private static Label MakeStatusLabel() => new()
    {
        ForeColor = Theme.Muted, Location = new(4, 44), Size = new(ListW, 20), AutoEllipsis = true,
        Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
    };

    private readonly Dictionary<int, long> _dupSize = new();   // رقم المجموعة ← حجم الملف

    // ============================ الملفات الكبيرة ============================
    private void BuildLargeTab(Panel tp)
    {
        _cmbLarge = MakeDriveCombo();
        FillDrives(_cmbLarge);
        _btnScanLarge = MakeBtn(102, 8, 110, Theme.Accent, Theme.AccentH); _btnScanLarge.Size = new(110, 30);
        _btnDelLarge  = MakeBtn(220, 8, 150, Theme.Gray, Theme.GrayH);    _btnDelLarge.Size = new(150, 30);
        _lblLarge = MakeStatusLabel();
        _lvLarge = MakeList(4, 68, ListW, 534); StyleList(_lvLarge);
        _lgName = _lvLarge.Columns.Add("Name", 240); _lgSize = _lvLarge.Columns.Add("Size", 90); _lgPath = _lvLarge.Columns.Add("Path", 380);
        Theme.FillLastColumn(_lvLarge);
        Theme.EnableSorting(_lvLarge);
        AttachFileMenu(_lvLarge, 2);
        _btnScanLarge.Click += async (_, _) => await ScanLarge();
        _btnDelLarge.Click  += (_, _) => DeleteFromList(_lvLarge, 2);
        tp.Controls.AddRange(new Control[] { _cmbLarge, _btnScanLarge, _btnDelLarge, _lblLarge, _lvLarge });
    }

    private async Task ScanLarge()
    {
        if (_largeCts != null) { _largeCts.Cancel(); return; }   // الزر صار "إيقاف"
        if (_cmbLarge.SelectedItem is not string drive) return;

        _lvLarge.Items.Clear(); _lblLarge.Text = Loc.T("scanning");
        var cts = _largeCts = new CancellationTokenSource();
        _btnScanLarge.Text = Loc.T("stop"); _btnDelLarge.Enabled = _cmbLarge.Enabled = false;
        var prog = new Progress<long>(n => { if (_largeCts == cts) _lblLarge.Text = string.Format(Loc.T("scannedFiles"), n.ToString("N0")); });

        List<FileEntry>? res = null; bool stopped = false;
        try { res = await Task.Run(() => LargeFilesFinder.Find(drive, 200, cts.Token, prog), cts.Token); }
        catch (OperationCanceledException) { stopped = true; }
        catch (Exception ex) { Logger.Log($"Large files scan failed: {ex}"); }
        finally { _largeCts = null; cts.Dispose(); _btnScanLarge.Text = Loc.T("scan"); _btnDelLarge.Enabled = _cmbLarge.Enabled = true; }

        if (stopped) { _lblLarge.Text = Loc.T("scanStopped"); return; }
        if (res == null) { _lblLarge.Text = Loc.T("scanFailed"); return; }
        _lvLarge.BeginUpdate();
        foreach (var f in res)
        {
            var it = new ListViewItem(Path.GetFileName(f.Path));
            it.AddSorted(Theme.FormatSize(f.Size), f.Size); it.SubItems.Add(f.Path);
            _lvLarge.Items.Add(it);
        }
        _lvLarge.EndUpdate();
        _lblLarge.Text = res.Count == 0 ? Loc.T("noItems") : Loc.T("scanDone");
    }

    // ============================ المكرّرات ============================
    private void BuildDuplicatesTab(Panel tp)
    {
        _cmbDup = MakeDriveCombo();
        FillDrives(_cmbDup);
        _btnScanDup = MakeBtn(102, 8, 110, Theme.Accent, Theme.AccentH); _btnScanDup.Size = new(110, 30);
        _btnSelDup  = MakeBtn(220, 8, 170, Theme.Gray, Theme.GrayH);    _btnSelDup.Size = new(170, 30);
        _btnDelDup  = MakeBtn(398, 8, 130, Theme.Gray, Theme.GrayH);    _btnDelDup.Size = new(130, 30);
        _lblDup = MakeStatusLabel();
        _lvDup = MakeList(4, 68, ListW, 534); StyleList(_lvDup);
        _dName = _lvDup.Columns.Add("Name", 240); _dSize = _lvDup.Columns.Add("Size", 80); _dCopies = _lvDup.Columns.Add("Copies", 60); _dPath = _lvDup.Columns.Add("Path", 320);
        _dCopies.TextAlign = HorizontalAlignment.Center;
        Theme.FillLastColumn(_lvDup);
        AttachFileMenu(_lvDup, 3);   // بدون ترتيب: القائمة مرتّبة كمجموعات
        _btnScanDup.Click += async (_, _) => await ScanDup();
        _btnSelDup.Click  += (_, _) => SelectExtraCopies();
        _btnDelDup.Click  += async (_, _) => await DeleteDuplicates();
        tp.Controls.AddRange(new Control[] { _cmbDup, _btnScanDup, _btnSelDup, _btnDelDup, _lblDup, _lvDup });
    }

    private async Task ScanDup()
    {
        if (_dupCts != null) { _dupCts.Cancel(); return; }
        if (_cmbDup.SelectedItem is not string drive) return;

        _lvDup.Items.Clear(); _dupSize.Clear(); _lblDup.Text = Loc.T("scanning");
        var cts = _dupCts = new CancellationTokenSource();
        _btnScanDup.Text = Loc.T("stop"); _btnSelDup.Enabled = _btnDelDup.Enabled = _cmbDup.Enabled = false;
        var prog = new Progress<(DupStage stage, long count)>(p =>
        {
            if (_dupCts != cts) return;
            _lblDup.Text = string.Format(Loc.T(p.stage == DupStage.Listing ? "scannedFiles" : "comparedFiles"), p.count.ToString("N0"));
        });

        List<DuplicateGroup>? res = null; bool stopped = false;
        try { res = await Task.Run(() => DuplicateFinder.Find(drive, 1_048_576, cts.Token, prog), cts.Token); }
        catch (OperationCanceledException) { stopped = true; }
        catch (Exception ex) { Logger.Log($"Duplicate scan failed: {ex}"); }
        finally { _dupCts = null; cts.Dispose(); _btnScanDup.Text = Loc.T("scan"); _btnSelDup.Enabled = _btnDelDup.Enabled = _cmbDup.Enabled = true; }

        if (stopped) { _lblDup.Text = Loc.T("scanStopped"); return; }
        if (res == null) { _lblDup.Text = Loc.T("scanFailed"); return; }
        _lvDup.BeginUpdate();
        int groupId = 0;
        foreach (var g in res)
        {
            groupId++;
            _dupSize[groupId] = g.Size;
            foreach (var f in g.Files)
            {
                // Tag = رقم المجموعة: حتى الحذف يبقي نسخة وحدة على الأقل من كل مجموعة
                var it = new ListViewItem(Path.GetFileName(f)) { Tag = groupId };
                it.SubItems.Add(Theme.FormatSize(g.Size)); it.SubItems.Add(g.Files.Count.ToString()); it.SubItems.Add(f);
                _lvDup.Items.Add(it);
            }
        }
        _lvDup.EndUpdate();
        TidyDupList();
    }

    /// <summary>
    /// يرتّب القائمة: يشيل المجموعات اللي بقت بيها نسخة وحدة (ما عادت مكرّرة)، يحدّث عدد النسخ،
    /// يعيد تلوين المجموعات بالتناوب، ويحدّث الملخّص.
    /// </summary>
    private void TidyDupList()
    {
        _lvDup.BeginUpdate();
        var groups = _lvDup.Items.Cast<ListViewItem>().Where(i => i.Tag is int).GroupBy(i => (int)i.Tag!).ToList();
        int shown = 0; long wasted = 0;
        foreach (var g in groups)
        {
            var items = g.ToList();
            if (items.Count < 2) { foreach (var it in items) it.Remove(); continue; }
            shown++;
            wasted += _dupSize.GetValueOrDefault(g.Key) * (items.Count - 1);
            var back = shown % 2 == 0 ? Theme.Stripe : Theme.Panel;   // تمييز المجموعات بالتناوب
            foreach (var it in items) { it.SubItems[2].Text = items.Count.ToString(); it.BackColor = back; }
        }
        _lvDup.EndUpdate();
        _lblDup.Text = shown == 0 ? Loc.T("noItems") : string.Format(Loc.T("dupSummary"), shown, Theme.FormatSize(wasted));
    }

    /// <summary>يحدد كل النسخ الزائدة ويخلّي نسخة وحدة من كل مجموعة (المختارة بـ PickKeeper).</summary>
    private void SelectExtraCopies()
    {
        _lvDup.BeginUpdate();
        foreach (ListViewItem it in _lvDup.Items) it.Selected = false;
        foreach (var grp in _lvDup.Items.Cast<ListViewItem>().Where(i => i.Tag is int).GroupBy(i => (int)i.Tag!))
        {
            string keep = DuplicateFinder.PickKeeper(grp.Select(i => i.SubItems[3].Text));
            foreach (var it in grp)
            {
                bool isKeep = it.SubItems[3].Text == keep;
                it.Selected = !isKeep;
                it.ForeColor = isKeep ? Theme.Keep : Theme.TextCol;
            }
        }
        _lvDup.EndUpdate();
        long extra = _lvDup.SelectedItems.Cast<ListViewItem>().Sum(i => _dupSize.GetValueOrDefault((int)i.Tag!));
        _lblDup.Text = string.Format(Loc.T("extrasSelected"), _lvDup.SelectedItems.Count, Theme.FormatSize(extra));
        _lvDup.Focus();
        if (_lvDup.SelectedItems.Count > 0) _lvDup.SelectedItems[0].EnsureVisible();
    }

    /// <summary>
    /// حذف المكرّرات بأمان: كل ملف محدد يتقارن بايت ببايت (الآن، مو من نتيجة الفحص) مع نسخة
    /// غير محددة من نفس المجموعة. إذا ما تطابق حرفياً أو النسخة الباقية اختفت، ما ينحذف.
    /// والحذف يروح لسلة المحذوفات حتى ينرجع إذا احتاجه.
    /// </summary>
    private async Task DeleteDuplicates()
    {
        if (_lvDup.SelectedItems.Count == 0) return;
        var all = _lvDup.Items.Cast<ListViewItem>().Where(i => i.Tag is int).ToList();
        var selected = _lvDup.SelectedItems.Cast<ListViewItem>().Where(i => i.Tag is int).ToList();

        // إذا تحدّدت كل نسخ مجموعة، نبقي وحدة منها
        int kept = 0;
        foreach (var grp in selected.GroupBy(i => (int)i.Tag!).ToList())
            if (grp.Count() >= all.Count(i => (int)i.Tag! == grp.Key))
            {
                string keep = DuplicateFinder.PickKeeper(grp.Select(i => i.SubItems[3].Text));
                selected.Remove(grp.First(i => i.SubItems[3].Text == keep)); kept++;
            }
        int blocked = selected.RemoveAll(i => SafePaths.IsProtected(i.SubItems[3].Text));

        // نسخ المرجع لكل مجموعة = النسخ غير المحددة
        var keepers = all.Except(selected).GroupBy(i => (int)i.Tag!)
                         .ToDictionary(g => g.Key, g => g.Select(i => i.SubItems[3].Text).ToList());
        var jobs = selected.Select(i => (item: i, path: i.SubItems[3].Text,
                                         refs: keepers.GetValueOrDefault((int)i.Tag!) ?? new List<string>())).ToList();

        _btnScanDup.Enabled = _btnSelDup.Enabled = _btnDelDup.Enabled = false;
        var prog = new Progress<int>(n => _lblDup.Text = string.Format(Loc.T("verifying"), n, jobs.Count));
        List<(ListViewItem item, string path, string keeper)> verified;
        try
        {
            verified = await Task.Run(() =>
            {
                var ok = new List<(ListViewItem, string, string)>();
                int n = 0;
                foreach (var j in jobs)
                {
                    ((IProgress<int>)prog).Report(++n);
                    var match = j.refs.FirstOrDefault(r => DuplicateFinder.SameContent(j.path, r));
                    if (match != null) ok.Add((j.item, j.path, match));
                }
                return ok;
            });
        }
        finally { _btnScanDup.Enabled = _btnSelDup.Enabled = _btnDelDup.Enabled = true; }

        int unverified = jobs.Count - verified.Count;
        long bytes = verified.Sum(v => { try { return new FileInfo(v.path).Length; } catch { return 0L; } });
        _lblDup.Text = string.Format(Loc.T("verifiedCount"), verified.Count, jobs.Count);

        string notes = (kept > 0 ? "\n\n" + string.Format(Loc.T("keptOne"), kept) : "")
                     + (blocked > 0 ? "\n\n" + string.Format(Loc.T("blockedSys"), blocked) : "")
                     + (unverified > 0 ? "\n\n" + string.Format(Loc.T("dupNotVerified"), unverified) : "");
        if (verified.Count == 0)
        {
            FluentDialog.Show(Loc.T("nothingToDelete") + notes, Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (FluentDialog.Show(string.Format(Loc.T("confirmDupDelete"), verified.Count, Theme.FormatSize(bytes)) + notes,
                Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

        int failed = 0;
        foreach (var (it, path, keeper) in verified)
        {
            try
            {
                // تأكيد أخير لحظة الحذف: النسخة الباقية لازم تكون بعدها موجودة
                if (!File.Exists(keeper)) { failed++; continue; }
                File.SetAttributes(path, FileAttributes.Normal);
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                Logger.Log($"Duplicate recycled: {path} (identical to {keeper})");
                it.Remove();
            }
            catch (Exception ex) { failed++; Logger.Log($"Delete {path} failed: {ex.Message}"); }
        }
        TidyDupList();
        UpdateHeader();
        if (failed > 0)
            FluentDialog.Show(string.Format(Loc.T("deleteSomeFailed"), failed), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // حذف الملفات المحددة (عمود المسار = pathCol)
    private void DeleteFromList(ListView lv, int pathCol)
    {
        if (lv.SelectedItems.Count == 0) return;
        var selected = lv.SelectedItems.Cast<ListViewItem>().ToList();

        // ملفات النظام (Windows، Program Files...) ما تنحذف من هنا أبداً
        int blocked = selected.RemoveAll(i => SafePaths.IsProtected(i.SubItems[pathCol].Text));

        string notes = blocked > 0 ? "\n\n" + string.Format(Loc.T("blockedSys"), blocked) : "";
        if (selected.Count == 0)
        {
            FluentDialog.Show(Loc.T("nothingToDelete") + notes, Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (FluentDialog.Show(Loc.T("confirmDelete") + notes, Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        int failed = 0;
        foreach (ListViewItem it in selected)
        {
            try { File.SetAttributes(it.SubItems[pathCol].Text, FileAttributes.Normal); File.Delete(it.SubItems[pathCol].Text); it.Remove(); }
            catch (Exception ex) { failed++; Logger.Log($"Delete {it.SubItems[pathCol].Text} failed: {ex.Message}"); }
        }
        UpdateHeader();
        if (failed > 0)
            FluentDialog.Show(string.Format(Loc.T("deleteSomeFailed"), failed), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // ============================ بدء التشغيل ============================
    private void BuildStartupTab(Panel tp)
    {
        _btnRefStartup = MakeBtn(4, 8, 110, Theme.Accent, Theme.AccentH);   _btnRefStartup.Size = new(110, 30);
        _btnEnStartup  = MakeBtn(122, 8, 110, Theme.Gray, Theme.GrayH);     _btnEnStartup.Size = new(110, 30);
        _btnDisStartup = MakeBtn(240, 8, 110, Theme.Gray, Theme.GrayH);     _btnDisStartup.Size = new(110, 30);
        _lvStartup = MakeList(4, 46, ListW, 556); StyleList(_lvStartup);
        _sName = _lvStartup.Columns.Add("Name", 180); _sStatus = _lvStartup.Columns.Add("Status", 130); _sScope = _lvStartup.Columns.Add("Scope", 70); _sCmd = _lvStartup.Columns.Add("Command", 320);
        Theme.EnableSorting(_lvStartup);
        _btnRefStartup.Click += (_, _) => RefreshStartup();
        _btnEnStartup.Click  += (_, _) => ToggleStartup(true);
        _btnDisStartup.Click += (_, _) => ToggleStartup(false);
        tp.Controls.AddRange(new Control[] { _btnRefStartup, _btnEnStartup, _btnDisStartup, _lvStartup });
    }

    private void RefreshStartup()
    {
        _lvStartup.BeginUpdate();
        _lvStartup.Items.Clear();
        foreach (var s in StartupManager.List())
        {
            // Tag = العنصر كامل (الاسم + النطاق) حتى التفعيل/التعطيل يكتب بالـ hive الصحيح
            var it = new ListViewItem(s.Name) { Tag = s };
            string state = s.Enabled ? Loc.T("enabled") : Loc.T("disabled");
            it.SubItems.Add(s.Suspicious ? $"{state} ({Loc.T("suspicious")})" : state);
            it.SubItems.Add(s.Scope); it.SubItems.Add(s.Command);
            it.ForeColor = s.Suspicious ? Theme.Caution : (s.Enabled ? Theme.TextCol : Theme.Muted);
            _lvStartup.Items.Add(it);
        }
        _lvStartup.EndUpdate();
    }

    private void ToggleStartup(bool enable)
    {
        foreach (ListViewItem it in _lvStartup.SelectedItems)
            if (it.Tag is StartupItem s) StartupManager.SetEnabled(s, enable);
        RefreshStartup();
    }

    // ============================ العمليات ============================
    private void BuildProcessTab(Panel tp)
    {
        // شريط أوامر مثل مدير المهام: إجراءات العملية المحددة، ثم الأولوية، والتحديث بنهاية الشريط
        _procBar = new CommandBar();
        _btnKill    = new CommandButton(Fluent.IcEnd);
        _btnSuspend = new CommandButton(Fluent.IcPause);
        _btnResume  = new CommandButton(Fluent.IcPlay);
        _lblPrio = new Label { ForeColor = Theme.Muted, BackColor = Theme.Panel, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };
        _btnPrioNormal = new CommandButton();
        _btnPrioBelow  = new CommandButton();
        _btnPrioIdle   = new CommandButton();
        _btnRefProc = new CommandButton(Fluent.IcRefresh);
        _procBar.AddStart(_btnKill); _procBar.AddStart(_btnSuspend); _procBar.AddStart(_btnResume);
        _procBar.AddSeparator();
        _procBar.AddStart(_lblPrio); _procBar.AddStart(_btnPrioNormal); _procBar.AddStart(_btnPrioBelow); _procBar.AddStart(_btnPrioIdle);
        _procBar.AddEnd(_btnRefProc);

        // الصف الثاني: بحث بالبداية، وخطة الطاقة بالنهاية
        _procSearchBox = new SearchBox();
        _procSearch = _procSearchBox.Box;
        _procSearch.TextChanged += (_, _) => PopulateProc(_procSearch.Text);
        _lblPowerNow = new Label { ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true, UseMnemonic = false };
        _btnPwrHigh = MakeBtn(0, 0, 140, Theme.Gray, Theme.GrayH);
        _btnPwrBal  = MakeBtn(0, 0, 110, Theme.Gray, Theme.GrayH);

        _btnSuspend.Click += (_, _) => SuspendProc(true);
        _btnResume.Click  += (_, _) => SuspendProc(false);

        _lvProc = MakeList(4, 102, ListW, 500); StyleList(_lvProc);
        _lvProc.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        _pName = _lvProc.Columns.Add("Name", 240); _pPub = _lvProc.Columns.Add("Publisher", 170); _pPid = _lvProc.Columns.Add("Count", 84);
        _pCpu = _lvProc.Columns.Add("CPU", 90); _pMem = _lvProc.Columns.Add("Memory", 120);
        Theme.EnableSorting(_lvProc);
        // عمود الاسم ياخذ العرض الباقي بدل فراغ بآخر القائمة
        _lvProc.Resize += (_, _) => FitProcColumns();

        _btnRefProc.Click    += (_, _) => RefreshProc();
        _btnKill.Click       += (_, _) => KillProc();
        _btnPrioNormal.Click += (_, _) => SetProcPriority(ProcessPriorityClass.Normal);
        _btnPrioBelow.Click  += (_, _) => SetProcPriority(ProcessPriorityClass.BelowNormal);
        _btnPrioIdle.Click   += (_, _) => SetProcPriority(ProcessPriorityClass.Idle);
        _btnPwrHigh.Click    += async (_, _) => { await Task.Run(PowerPlan.HighPerformance); RefreshPowerName(); };
        _btnPwrBal.Click     += async (_, _) => { await Task.Run(PowerPlan.Balanced); RefreshPowerName(); };

        tp.Controls.AddRange(new Control[] { _procBar, _procSearchBox, _lblPowerNow, _btnPwrHigh, _btnPwrBal, _lvProc });
        tp.Resize += (_, _) => LayoutProcTab();
        LayoutProcTab();
    }

    /// <summary>يرتّب تبويب العمليات حسب العرض، ومعكوس بالعربي (البحث يبدأ من اليمين).</summary>
    private void LayoutProcTab()
    {
        var tp = _tpProc;
        if (_procBar == null || tp.ClientSize.Width < 300) return;
        bool rtl = Loc.IsRtl;
        int cw = tp.ClientSize.Width, W = cw - 12, H = tp.ClientSize.Height;
        Rectangle M(int x, int y, int w, int h) => new(rtl ? cw - x - w : x, y, w, h);

        _procBar.Bounds = M(4, 4, W, 44);
        _procBar.Arrange();

        const int y2 = 58, h2 = 32;
        int searchW = Math.Min(260, W / 2 - 60);
        _procSearchBox.Bounds = M(4, y2, searchW, h2);
        int bw2 = TextRenderer.MeasureText(_btnPwrBal.Text, Theme.Main).Width + 28;
        int bw1 = TextRenderer.MeasureText(_btnPwrHigh.Text, Theme.Main).Width + 28;
        int x = 4 + W - bw2;
        _btnPwrBal.Bounds = M(x, y2, bw2, h2);
        x -= 8 + bw1;
        _btnPwrHigh.Bounds = M(x, y2, bw1, h2);
        int lx = 4 + searchW + 16;
        _lblPowerNow.Bounds = M(lx, y2, Math.Max(40, x - 12 - lx), h2);

        _lvProc.Bounds = M(4, 102, W, Math.Max(100, H - 102 - 12));
    }

    /// <summary>يعرض خطة الطاقة الفعّالة حالياً (قبل ما كان أي تأكيد إنها تغيّرت).</summary>
    private async void RefreshPowerName()
    {
        string? name = await Task.Run(PowerPlan.GetActiveSchemeName);
        _lblPowerNow.Text = name == null ? "" : $"{Loc.T("powerNow")} {name}";
    }

    private void SuspendProc(bool suspend)
    {
        if (_lvProc.SelectedItems.Count == 0 || _lvProc.SelectedItems[0].Tag is not ProcGroup g) return;
        if (suspend && g.Items.Any(i => ProcessMonitor.IsProtected(i.Pid, i.Name, forSuspend: true))) { ShowProcProtected(g.Display); return; }
        foreach (var i in g.Items) ProcessMonitor.Suspend(i.Pid, suspend);
        RefreshProc();
    }

    private static void ShowProcProtected(string name) =>
        FluentDialog.Show(string.Format(Loc.T("procProtected"), name), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private async void RefreshProc()
    {
        _btnRefProc.Enabled = false;
        try { _procList = await Task.Run(() => ProcessSampler.Group(_sampler.Sample())); PopulateProc(_procSearch.Text); }
        catch (Exception ex) { Logger.Log($"Process list failed: {ex.Message}"); }
        finally { _btnRefProc.Enabled = true; }
    }

    private void PopulateProc(string? filter)
    {
        _lvProc.BeginUpdate();
        _lvProc.Items.Clear();
        string f = (filter ?? "").Trim();
        // برنامج وحد بكل عملياته (مثل Chrome)، الأكثر استهلاكاً بالأول
        foreach (var g in _procList.OrderByDescending(g => g.Cpu).ThenByDescending(g => g.Memory))
        {
            if (f.Length > 0 && !g.Display.Contains(f, StringComparison.OrdinalIgnoreCase)
                             && !g.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
                             && !g.Facts.Publisher.Contains(f, StringComparison.OrdinalIgnoreCase)) continue;
            string name = g.Display;
            if (g.Hung) name += $" ({Loc.T("notResponding")})";
            else if (g.Suspended) name += $" ({Loc.T("suspended")})";
            var it = new ListViewItem(name) { Tag = g, ToolTipText = g.Facts.Path };
            it.SubItems.Add(g.Facts.Publisher);
            it.AddSorted(g.Items.Count.ToString(), g.Items.Count);
            it.AddSorted($"{g.Cpu}%", g.Cpu);
            it.AddSorted(Theme.FormatSize(g.Memory), g.Memory);
            // مشبوه: يشتغل من Temp/التنزيلات، أو توقيعه تالف (الملف تعدّل بعد التوقيع)
            // (البرنامج نفسه مستثنى: كثير ناس يشغّلونه من التنزيلات)
            if (!g.IsSelf && (g.Facts.RunsFromTemp || g.Facts.Sign == SignState.Invalid)) it.ForeColor = Theme.Caution;
            else if (g.Hung) it.ForeColor = Theme.Caution;
            else if (g.Kind == ProcKind.Windows || g.Suspended) it.ForeColor = Theme.Muted;
            _lvProc.Items.Add(it);
        }
        _lvProc.EndUpdate();
        FitProcColumns();   // شريط التمرير ممكن ظهر أو اختفى
    }

    private void FitProcColumns() =>
        _pName.Width = Math.Max(160, _lvProc.ClientSize.Width - _pPub.Width - _pPid.Width - _pCpu.Width - _pMem.Width - 4);

    private void SetProcPriority(ProcessPriorityClass cls)
    {
        if (_lvProc.SelectedItems.Count == 0 || _lvProc.SelectedItems[0].Tag is not ProcGroup g) return;
        if (g.IsProtected) { ShowProcProtected(g.Display); return; }
        foreach (var i in g.Items) ProcessMonitor.SetPriority(i.Pid, cls);
    }

    private void KillProc()
    {
        if (_lvProc.SelectedItems.Count == 0) return;
        var targets = new List<(int pid, string name)>();
        var blocked = new List<string>();
        var groups = _lvProc.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<ProcGroup>().ToList();
        foreach (var g in groups)
        {
            if (g.IsProtected) blocked.Add(g.Display);
            else targets.AddRange(g.Items.Select(i => (i.Pid, g.Display)));
        }
        if (blocked.Count > 0) ShowProcProtected(string.Join(", ", blocked.Distinct()));
        if (targets.Count == 0) return;
        string names = string.Join("\n", targets.GroupBy(t => t.name).Select(t => t.Count() > 1 ? $"- {t.Key} ({t.Count()})" : $"- {t.Key}"));
        if (FluentDialog.Show($"{Loc.T("confirmKill")}\n\n{names}", Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        foreach (var (pid, _) in targets) ProcessMonitor.Kill(pid);
        RefreshProc();
    }

    // ============================ الجدولة ============================
    private void BuildScheduleTab(Panel tp)
    {
        _lblSchedStatus = new Label { Font = Theme.Bold, ForeColor = Theme.Accent, Location = new(16, 24), Size = new(700, 26) };
        _lblSchedInfo = new Label { ForeColor = Theme.Muted, Location = new(16, 56), Size = new(700, 40) };
        _btnSchedOn  = MakeBtn(16, 110, 260, Theme.Accent, Theme.AccentH);
        _btnSchedOff = MakeBtn(288, 110, 260, Theme.Gray, Theme.GrayH);
        _btnSchedOn.Click  += (_, _) =>
        {
            if (!Scheduler.Enable(App.ExePath)) FluentDialog.Show(Loc.T("schedFail"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshSched();
        };
        _btnSchedOff.Click += (_, _) =>
        {
            if (Scheduler.Exists() && !Scheduler.Disable()) FluentDialog.Show(Loc.T("schedFail"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshSched();
        };
        tp.Controls.AddRange(new Control[] { _lblSchedStatus, _lblSchedInfo, _btnSchedOn, _btnSchedOff });
    }

    private void RefreshSched()
    {
        bool on = Scheduler.Exists();
        _lblSchedStatus.Text = on ? Loc.T("schedOn") : Loc.T("schedOff");
        _lblSchedStatus.ForeColor = on ? Theme.Accent : Theme.Muted;
        _btnSchedOn.Enabled = !on; _btnSchedOff.Enabled = on;
    }

    // ============================ السجل ============================
    private void BuildHistoryTab(Panel tp)
    {
        _lblTotalFreed = new Label { Font = Theme.Bold, ForeColor = Theme.Accent, Location = new(4, 12), Size = new(500, 26) };
        _btnClearHist = MakeBtn(570, 8, 158, Theme.Gray, Theme.GrayH); _btnClearHist.Size = new(158, 30); _btnClearHist.Anchor = TopRight;
        _lvHist = MakeList(4, 46, ListW, 556); StyleList(_lvHist);
        _hDate = _lvHist.Columns.Add("Date", 160); _hFreed = _lvHist.Columns.Add("Freed", 100); _hCats = _lvHist.Columns.Add("Items", 440);
        Theme.EnableSorting(_lvHist);
        _btnClearHist.Click += (_, _) =>
        {
            if (_lvHist.Items.Count == 0) return;
            if (FluentDialog.Show(Loc.T("confirmClearHist"), Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { if (File.Exists(App.HistoryFile)) File.Delete(App.HistoryFile); } catch { }
            _totalFreed = 0; RefreshHistory();
        };
        tp.Controls.AddRange(new Control[] { _lblTotalFreed, _btnClearHist, _lvHist });
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        if (_lvHist == null) return;
        _lvHist.BeginUpdate();
        _lvHist.Items.Clear();
        double total = 0;
        foreach (var r in History.Load())
        {
            total += r.FreedGb;
            var it = new ListViewItem(r.Date.ToString("yyyy-MM-dd HH:mm")) { Tag = r };
            it.SubItems[0].Tag = r.Date;
            it.AddSorted(Theme.Gb(r.FreedGb), r.FreedGb); it.SubItems.Add(r.Categories);
            _lvHist.Items.Add(it);
        }
        _lvHist.EndUpdate();
        _lblTotalFreed.Text = $"{Loc.T("totalFreed")}: {Theme.Gb(total, "N2")}";
    }

    // ============================ اللغة للتبويبات ============================
    private void ApplyTabsLanguage()
    {
        _btnScanLarge.Text = Loc.T(_largeCts != null ? "stop" : "scan"); _btnDelLarge.Text = Loc.T("deleteSel");
        _lgName.Text = Loc.T("colName"); _lgSize.Text = Loc.T("colSize"); _lgPath.Text = Loc.T("colPath");

        _btnScanDup.Text = Loc.T(_dupCts != null ? "stop" : "scan"); _btnSelDup.Text = Loc.T("selectExtras"); _btnDelDup.Text = Loc.T("deleteSel");
        _dName.Text = Loc.T("colName"); _dSize.Text = Loc.T("colSize"); _dCopies.Text = Loc.T("colCount"); _dPath.Text = Loc.T("colPath");

        _btnRefStartup.Text = Loc.T("refresh"); _btnEnStartup.Text = Loc.T("enableItem"); _btnDisStartup.Text = Loc.T("disableItem");
        _sName.Text = Loc.T("colName"); _sStatus.Text = Loc.T("colStatus"); _sScope.Text = Loc.T("colScope"); _sCmd.Text = Loc.T("colCommand");

        _btnRefProc.Text = Loc.T("refresh"); _btnKill.Text = Loc.T("kill");
        _btnSuspend.Text = Loc.T("suspend"); _btnResume.Text = Loc.T("resume");
        _lblPrio.Text = Loc.T("prioLabel");
        _btnPrioNormal.Text = Loc.T("prioNormalShort"); _btnPrioBelow.Text = Loc.T("prioBelowShort"); _btnPrioIdle.Text = Loc.T("prioIdleShort");
        _btnPwrHigh.Text = Loc.T("powerHigh"); _btnPwrBal.Text = Loc.T("powerBalanced");
        _procSearch.PlaceholderText = Loc.T("searchProc");
        LayoutProcTab();
        if (_loaded.Contains(_tpProc)) RefreshPowerName();   // نص الخطة الحالية يتبع اللغة
        _pName.Text = Loc.T("colName"); _pPub.Text = Loc.T("colPublisher"); _pPid.Text = Loc.T("colProcs"); _pCpu.Text = Loc.T("colCpu"); _pMem.Text = Loc.T("colMem");

        _lblSchedInfo.Text = Loc.T("schedInfo"); _btnSchedOn.Text = Loc.T("enableWeekly"); _btnSchedOff.Text = Loc.T("disableWeekly");
        RefreshSched();

        _btnClearHist.Text = Loc.T("clearHistory");
        _hDate.Text = Loc.T("colDate"); _hFreed.Text = Loc.T("colFreed"); _hCats.Text = Loc.T("colCats");
        RefreshHistory();
    }
}
