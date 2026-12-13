using DiskCleaner.Core;
using DiskCleaner.Services;

namespace DiskCleaner.UI;

public partial class MainForm
{
    // ---- الخدمات ----
    private Button _btnRefSvc = null!, _btnSvcStart = null!, _btnSvcStop = null!, _btnSvcRestart = null!, _btnSvcAuto = null!, _btnSvcManual = null!, _btnSvcDisable = null!;
    private TextBox _svcSearch = null!;
    private CommandBar _svcBar = null!;
    private SearchBox _svcSearchBox = null!;
    private Label _lblSvcStartup = null!, _lblSvcSummary = null!;
    private ListView _lvSvc = null!;
    private ColumnHeader _svcDisp = null!, _svcName = null!, _svcStatus = null!, _svcStart = null!;
    private List<ServiceEntry> _svcList = new();

    // ---- المهام المجدولة ----
    private Button _btnRefTask = null!, _btnTaskEn = null!, _btnTaskDis = null!, _btnTaskDel = null!;
    private ListView _lvTask = null!;
    private ColumnHeader _tkName = null!, _tkStatus = null!, _tkNext = null!;

    // ============================ الخدمات ============================
    private void BuildServicesTab(Panel tp)
    {
        // نفس شريط صفحة العمليات: إجراءات الخدمة، ثم نوع البدء، والتحديث بنهاية الشريط
        _svcBar = new CommandBar();
        _btnSvcStart   = new CommandButton(Fluent.IcPlay);
        _btnSvcStop    = new CommandButton(Fluent.IcStop);
        _btnSvcRestart = new CommandButton(Fluent.IcRestart);
        _lblSvcStartup = new Label { ForeColor = Theme.Muted, BackColor = Theme.Panel, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };
        _btnSvcAuto    = new CommandButton();
        _btnSvcManual  = new CommandButton();
        _btnSvcDisable = new CommandButton();
        _btnRefSvc     = new CommandButton(Fluent.IcRefresh);
        _svcBar.AddStart(_btnSvcStart); _svcBar.AddStart(_btnSvcStop); _svcBar.AddStart(_btnSvcRestart);
        _svcBar.AddSeparator();
        _svcBar.AddStart(_lblSvcStartup); _svcBar.AddStart(_btnSvcAuto); _svcBar.AddStart(_btnSvcManual); _svcBar.AddStart(_btnSvcDisable);
        _svcBar.AddEnd(_btnRefSvc);

        // الصف الثاني: بحث بالبداية، وملخص (كم خدمة، كم شغّالة، كم متوقفة بخطأ) بالنهاية
        _svcSearchBox = new SearchBox();
        _svcSearch = _svcSearchBox.Box;
        _svcSearch.TextChanged += (_, _) => PopulateSvc(_svcSearch.Text);
        _lblSvcSummary = new Label { ForeColor = Theme.Muted, AutoEllipsis = true, UseMnemonic = false };

        _lvSvc = MakeList(4, 102, ListW, 500); StyleList(_lvSvc);
        _lvSvc.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        _svcDisp = _lvSvc.Columns.Add("Service", 270); _svcName = _lvSvc.Columns.Add("Name", 140);
        _svcStatus = _lvSvc.Columns.Add("Status", 110); _svcStart = _lvSvc.Columns.Add("Startup", 180);
        Theme.EnableSorting(_lvSvc);

        _btnRefSvc.Click     += (_, _) => RefreshSvc();
        _lvSvc.ShowItemToolTips = true;   // الوصف والملف عند المرور
        _btnSvcStart.Click   += (_, _) => SvcAction(n => ServiceManager.Start(n), risky: false);
        _btnSvcStop.Click    += (_, _) => SvcAction(n => ServiceManager.Stop(n), risky: true);
        _btnSvcRestart.Click += (_, _) => SvcAction(n => ServiceManager.Restart(n), risky: true);
        _btnSvcAuto.Click    += (_, _) => SvcAction(n => ServiceManager.SetStartup(n, "auto"), risky: false);
        _btnSvcManual.Click  += (_, _) => SvcAction(n => ServiceManager.SetStartup(n, "demand"), risky: true);
        _btnSvcDisable.Click += (_, _) => SvcAction(n => ServiceManager.SetStartup(n, "disabled"), risky: true);

        tp.Controls.AddRange(new Control[] { _svcBar, _svcSearchBox, _lblSvcSummary, _lvSvc });
        tp.Resize += (_, _) => LayoutSvcTab();
        LayoutSvcTab();
    }

    /// <summary>يرتّب صفحة الخدمات حسب العرض، ومعكوس بالعربي (مثل صفحة العمليات).</summary>
    private void LayoutSvcTab()
    {
        var tp = _tpServices;
        if (_svcBar == null || tp.ClientSize.Width < 300) return;
        bool rtl = Loc.IsRtl;
        int cw = tp.ClientSize.Width, W = cw - 12, H = tp.ClientSize.Height;
        Rectangle M(int x, int y, int w, int h) => new(rtl ? cw - x - w : x, y, w, h);

        _svcBar.Bounds = M(4, 4, W, 44);
        _svcBar.Arrange();

        const int y2 = 58, h2 = 32;
        int searchW = Math.Min(260, W / 2 - 60);
        _svcSearchBox.Bounds = M(4, y2, searchW, h2);
        int lx = 4 + searchW + 16;
        _lblSvcSummary.Bounds = M(lx, y2, Math.Max(40, W - lx + 4), h2);
        _lblSvcSummary.TextAlign = rtl ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleRight;

        _lvSvc.Bounds = M(4, 102, W, Math.Max(100, H - 102 - 12));
    }

    private void UpdateSvcSummary() =>
        _lblSvcSummary.Text = _svcList.Count == 0 ? "" :
            string.Format(Loc.T("svcSummary"), _svcList.Count, _svcList.Count(s => s.Running), _svcList.Count(s => s.Failed));

    private void RefreshSvc()
    {
        _btnRefSvc.Enabled = false;
        Task.Run(() => ServiceManager.List()).ContinueWith(t =>
            BeginInvoke((MethodInvoker)(() => { _svcList = t.Result; UpdateSvcSummary(); PopulateSvc(_svcSearch.Text); _btnRefSvc.Enabled = true; })));
    }

    private void PopulateSvc(string? filter)
    {
        _lvSvc.BeginUpdate();
        _lvSvc.Items.Clear();
        string f = (filter ?? "").Trim();
        foreach (var s in _svcList)
        {
            if (f.Length > 0 && !(s.Display.Contains(f, StringComparison.OrdinalIgnoreCase) || s.Name.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
            var it = new ListViewItem(s.Display) { Tag = s };
            it.ToolTipText = string.Join("\n", new[] { s.Description, s.Exe }.Where(x => x.Length > 0));
            it.SubItems.Add(s.Name);
            string state = SvcStateText(s.State);
            // توقفت بخطأ: نعرض السبب بلغة ويندوز (مثل 1067)
            if (s.Failed) state = $"{state} ({(ServiceManager.ErrorText(s.ExitCode) is { Length: > 0 } e ? e : s.ExitCode.ToString())})";
            it.AddSorted(state, (int)s.State);
            it.AddSorted(SvcStartText(s), (int)s.Start * 2 + (s.Delayed ? 1 : 0));
            it.ForeColor = s.Failed ? Theme.Caution : s.Running ? Theme.TextCol : Theme.Muted;
            _lvSvc.Items.Add(it);
        }
        _lvSvc.EndUpdate();
    }

    private static string SvcStateText(SvcState s) => s switch
    {
        SvcState.Running  => Loc.T("svcStRunning"),
        SvcState.Stopped  => Loc.T("svcStStopped"),
        SvcState.Starting => Loc.T("svcStStarting"),
        SvcState.Stopping => Loc.T("svcStStopping"),
        SvcState.Paused   => Loc.T("svcStPaused"),
        _ => "-",
    };

    private static string SvcStartText(ServiceEntry s) => s.Start switch
    {
        SvcStart.Automatic => Loc.T(s.Delayed ? "svcStartDelayed" : "svcStartAuto") + (s.Trigger ? $" ({Loc.T("svcTrigger")})" : ""),
        SvcStart.Manual    => Loc.T("svcStartManual") + (s.Trigger ? $" ({Loc.T("svcTrigger")})" : ""),
        SvcStart.Disabled  => Loc.T("disabled"),
        _ => Loc.T("svcStartBoot"),
    };

    /// <param name="risky">إيقاف/يدوي/تعطيل: ممنوع للخدمات الحرجة ويحتاج تأكيد لغيرها.</param>
    private async void SvcAction(Func<string, string?> act, bool risky)
    {
        if (_lvSvc.SelectedItems.Count == 0) return;
        var item = _lvSvc.SelectedItems[0];
        string name = item.SubItems[1].Text;
        if (risky)
        {
            if (ServiceManager.IsCritical(name))
            { FluentDialog.Show(string.Format(Loc.T("svcCritical"), item.Text), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (FluentDialog.Show(string.Format(Loc.T("confirmSvc"), item.Text), Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        }
        // تشغيل/إيقاف خدمة ممكن ياخذ لحد 10 ثواني: بالخلفية حتى الواجهة ما تعلگ
        _lvSvc.Enabled = false; UseWaitCursor = true;
        string? err = null;
        try { err = await Task.Run(() => act(name)); }
        catch (Exception ex) { ShowErr(ex); }
        finally { _lvSvc.Enabled = true; UseWaitCursor = false; }
        // قبل كان الفشل يمر بصمت: هسه تطلع رسالة ويندوز نفسها
        if (err == "critical")
            FluentDialog.Show(string.Format(Loc.T("svcCritical"), item.Text), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else if (!string.IsNullOrEmpty(err))
            FluentDialog.Show($"{item.Text}\n\n{err}", Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        RefreshSvc();
    }

    // ============================ المهام المجدولة ============================
    private void BuildTasksTab(Panel tp)
    {
        _btnRefTask = MakeMini(4, 6, 90); _btnTaskEn = MakeMini(100, 6, 90); _btnTaskDis = MakeMini(196, 6, 90); _btnTaskDel = MakeMini(292, 6, 90);
        _lvTask = MakeList(4, 44, ListW, 558); StyleList(_lvTask);
        _tkName = _lvTask.Columns.Add("Task", 420); _tkStatus = _lvTask.Columns.Add("Status", 120); _tkNext = _lvTask.Columns.Add("Next run", 160);
        Theme.EnableSorting(_lvTask);

        _btnRefTask.Click += (_, _) => RefreshTasks();
        _btnTaskEn.Click  += (_, _) => TaskAction(n => ScheduledTasks.Enable(n, true));
        _btnTaskDis.Click += (_, _) => TaskAction(n => ScheduledTasks.Enable(n, false));
        _btnTaskDel.Click += (_, _) =>
        {
            if (_lvTask.SelectedItems.Count == 0) return;
            if (FluentDialog.Show(Loc.T("confirmDelTask"), Loc.T("warn"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            TaskAction(ScheduledTasks.Delete);
        };
        tp.Controls.AddRange(new Control[] { _btnRefTask, _btnTaskEn, _btnTaskDis, _btnTaskDel, _lvTask });
    }

    private async void RefreshTasks()
    {
        _btnRefTask.Enabled = false;
        try
        {
            var tasks = await Task.Run(ScheduledTasks.List);
            _lvTask.BeginUpdate();
            _lvTask.Items.Clear();
            foreach (var tk in tasks)
            {
                var it = new ListViewItem(tk.Name) { Tag = tk };
                it.AddSorted(TaskStateText(tk.State), (int)tk.State);
                it.AddSorted(tk.NextRun?.ToString("yyyy-MM-dd HH:mm") ?? "-", tk.NextRun ?? DateTime.MaxValue);
                if (tk.State == TaskState.Disabled) it.ForeColor = Theme.Muted;
                _lvTask.Items.Add(it);
            }
            _lvTask.EndUpdate();
        }
        catch (Exception ex) { Logger.Log($"Task list failed: {ex.Message}"); }
        finally { _btnRefTask.Enabled = true; }
    }

    private static string TaskStateText(TaskState s) => s switch
    {
        TaskState.Ready    => Loc.T("taskReady"),
        TaskState.Running  => Loc.T("taskRunning"),
        TaskState.Disabled => Loc.T("disabled"),
        TaskState.Queued   => Loc.T("taskQueued"),
        _ => "-",
    };

    private void TaskAction(Action<string> act)
    {
        if (_lvTask.SelectedItems.Count == 0) return;
        try { act(_lvTask.SelectedItems[0].Text); } catch (Exception ex) { ShowErr(ex); }
        RefreshTasks();
    }

    // ============================ اللغة ============================
    private void ApplySystemLanguage()
    {
        _btnRefSvc.Text = Loc.T("refresh"); _btnSvcStart.Text = Loc.T("svcStart"); _btnSvcStop.Text = Loc.T("svcStop");
        _btnSvcRestart.Text = Loc.T("svcRestart"); _lblSvcStartup.Text = Loc.T("svcStartupLabel");
        _btnSvcAuto.Text = Loc.T("svcAuto"); _btnSvcManual.Text = Loc.T("svcManual"); _btnSvcDisable.Text = Loc.T("svcDisable");
        _svcSearch.PlaceholderText = Loc.T("searchSvc");
        UpdateSvcSummary();
        LayoutSvcTab();
        _svcDisp.Text = Loc.T("colDisplay"); _svcName.Text = Loc.T("colName"); _svcStatus.Text = Loc.T("colStatus"); _svcStart.Text = Loc.T("colStartType");

        _btnRefTask.Text = Loc.T("refresh"); _btnTaskEn.Text = Loc.T("taskEnable"); _btnTaskDis.Text = Loc.T("taskDisable"); _btnTaskDel.Text = Loc.T("taskDelete");
        _tkName.Text = Loc.T("colTask"); _tkStatus.Text = Loc.T("colStatus"); _tkNext.Text = Loc.T("colNextRun");
    }
}
