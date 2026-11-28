using System.Diagnostics;
using System.Text;
using DiskCleaner.Core;
using DiskCleaner.Services;

namespace DiskCleaner.UI;

public partial class MainForm
{
    // ---- الحذف بالقوة ----
    private Label _lblFdInfo = null!, _lblFdStatus = null!;
    private TextBox _fdPath = null!;
    private Button _btnFdFile = null!, _btnFdFolder = null!, _btnFdScan = null!, _btnFdDelete = null!;
    private ListView _lvFdLocks = null!;
    private ColumnHeader _fdName = null!, _fdPid = null!, _fdType = null!, _fdAction = null!;

    private void BuildForceDeleteTab(Panel tp)
    {
        var topLR = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _lblFdInfo = new Label { ForeColor = Theme.Muted, Location = new(4, 4), Size = new(724, 44), Anchor = topLR };

        _fdPath = new TextBox { Location = new(4, 54), Size = new(466, 26), BackColor = Theme.Panel, ForeColor = Theme.TextCol,
            BorderStyle = BorderStyle.FixedSingle, Anchor = topLR };
        _btnFdFile   = MakeMini(476, 52, 124); _btnFdFile.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _btnFdFolder = MakeMini(606, 52, 122); _btnFdFolder.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        _btnFdScan   = MakeBtn(4, 90, 210, Theme.Gray, Theme.GrayH);                                    _btnFdScan.Size = new(210, 34);
        _btnFdDelete = MakeBtn(222, 90, 230, Color.FromArgb(176, 62, 62), Color.FromArgb(200, 76, 76)); _btnFdDelete.Size = new(230, 34);

        _lblFdStatus = new Label { ForeColor = Theme.Muted, Location = new(4, 132), Size = new(724, 22), Anchor = topLR };

        _lvFdLocks = MakeList(4, 158, 724, 440); StyleList(_lvFdLocks);
        _fdName = _lvFdLocks.Columns.Add("Name", 260); _fdPid = _lvFdLocks.Columns.Add("PID", 70);
        _fdType = _lvFdLocks.Columns.Add("Type", 130); _fdAction = _lvFdLocks.Columns.Add("Action", 240);

        _btnFdFile.Click   += (_, _) => BrowseFdFile();
        _btnFdFolder.Click += (_, _) => BrowseFdFolder();
        _btnFdScan.Click   += async (_, _) => await ScanFdLocks();
        _btnFdDelete.Click += async (_, _) => await DoForceDelete();

        tp.Controls.AddRange(new Control[] { _lblFdInfo, _fdPath, _btnFdFile, _btnFdFolder, _btnFdScan, _btnFdDelete, _lblFdStatus, _lvFdLocks });
    }

    private void BrowseFdFile()
    {
        using var d = new OpenFileDialog { CheckFileExists = true, Multiselect = false, Title = Loc.T("fdBrowseFile") };
        if (d.ShowDialog(this) == DialogResult.OK) { _fdPath.Text = d.FileName; _lvFdLocks.Items.Clear(); _lblFdStatus.Text = ""; }
    }

    private void BrowseFdFolder()
    {
        using var d = new FolderBrowserDialog { ShowNewFolderButton = false, Description = Loc.T("fdBrowseFolder"), UseDescriptionForTitle = true };
        if (d.ShowDialog(this) == DialogResult.OK) { _fdPath.Text = d.SelectedPath; _lvFdLocks.Items.Clear(); _lblFdStatus.Text = ""; }
    }

    /// <summary>المسار المكتوب بعد التحقق (موجود ومو محمي)، أو null مع رسالة.</summary>
    private string? ValidFdPath()
    {
        string p = _fdPath.Text.Trim().Trim('"').Trim();
        if (p.Length == 0) { MessageBox.Show(Loc.T("fdNoPath"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return null; }
        try { p = Path.GetFullPath(p); } catch { MessageBox.Show(Loc.T("fdNotFound"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return null; }
        bool exists;
        try { File.GetAttributes(p); exists = true; } catch (FileNotFoundException) { exists = false; } catch (DirectoryNotFoundException) { exists = false; } catch { exists = true; }
        if (!exists) { MessageBox.Show(Loc.T("fdNotFound"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return null; }
        if (SafePaths.IsForceDeleteBlocked(p)) { MessageBox.Show(Loc.T("fdBlocked"), Loc.T("warn"), MessageBoxButtons.OK, MessageBoxIcon.Stop); return null; }
        return p;
    }

    private void SetFdBusy(bool busy)
    {
        _btnFdScan.Enabled = _btnFdDelete.Enabled = _btnFdFile.Enabled = _btnFdFolder.Enabled = !busy;
        _fdPath.ReadOnly = busy;   // Enabled = false يخلي المربع أبيض
        UseWaitCursor = busy;
    }

    private async Task<LockScan?> RunFdScan(string path)
    {
        _lblFdStatus.Text = Loc.T("fdScanning");
        try
        {
            var scan = await Task.Run(() => ForceDeleter.FindLockers(path));
            PopulateFdLocks(scan);
            return scan;
        }
        catch (Exception ex) { Logger.Log($"Lock scan failed: {ex}"); _lblFdStatus.Text = ""; ShowErr(ex); return null; }
    }

    private async Task ScanFdLocks()
    {
        var path = ValidFdPath(); if (path == null) return;
        SetFdBusy(true);
        try { await RunFdScan(path); }
        finally { SetFdBusy(false); }
    }

    private void PopulateFdLocks(LockScan scan)
    {
        _lvFdLocks.Items.Clear();
        foreach (var l in scan.Lockers)
        {
            var it = new ListViewItem(LockerLabel(l)) { Tag = l };
            it.SubItems.Add(l.Pid.ToString());
            it.SubItems.Add(LockerTypeText(l.Kind));
            it.SubItems.Add(l.CanClose ? Loc.T("fdActClose") : l.Kind == LockerKind.Explorer ? Loc.T("fdActExplorer") : Loc.T("fdActKeep"));
            it.ForeColor = l.CanClose ? Theme.TextCol : Color.FromArgb(230, 160, 90);
            _lvFdLocks.Items.Add(it);
        }
        string s = scan.Lockers.Count == 0 ? Loc.T("fdNoLocks") : string.Format(Loc.T("fdLocks"), scan.Lockers.Count);
        if (scan.Truncated) s += string.Format(Loc.T("fdTruncated"), ForceDeleter.MaxFilesToCheck);
        _lblFdStatus.Text = s;
    }

    private static string LockerLabel(Locker l) =>
        l.Kind == LockerKind.Service && l.ServiceName.Length > 0 ? $"{l.Name} ({l.ServiceName})" : l.Name;

    private static string LockerTypeText(LockerKind k) => k switch
    {
        LockerKind.Service  => Loc.T("fdTypeService"),
        LockerKind.Explorer => Loc.T("fdTypeExplorer"),
        LockerKind.System   => Loc.T("fdTypeSystem"),
        _ => Loc.T("fdTypeApp"),
    };

    private async Task DoForceDelete()
    {
        var path = ValidFdPath(); if (path == null) return;
        SetFdBusy(true);
        try
        {
            // فحص جديد قبل التأكيد، حتى القائمة اللي يشوفها المستخدم هي نفسها اللي راح تتسكّر
            var scan = await RunFdScan(path);
            if (scan == null) return;
            var closable = scan.Lockers.Where(l => l.CanClose).ToList();
            var kept = scan.Lockers.Where(l => !l.CanClose).ToList();

            var msg = new StringBuilder();
            msg.AppendLine(Loc.T("fdConfirm")).AppendLine().AppendLine(path);
            if (closable.Count > 0)
            {
                msg.AppendLine().AppendLine(Loc.T("fdWillClose"));
                foreach (var l in closable.Take(12)) msg.AppendLine("- " + LockerLabel(l));
                if (closable.Count > 12) msg.AppendLine($"- ... (+{closable.Count - 12})");
            }
            if (kept.Count > 0)
            {
                msg.AppendLine().AppendLine(Loc.T("fdCantClose"));
                foreach (var l in kept.Take(8)) msg.AppendLine("- " + LockerLabel(l));
                if (kept.Count > 8) msg.AppendLine($"- ... (+{kept.Count - 8})");
            }
            msg.AppendLine().Append(Loc.T("fdPermanent"));
            if (MessageBox.Show(msg.ToString(), Loc.T("fdDelete"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            { _lblFdStatus.Text = ""; return; }

            _lblFdStatus.Text = Loc.T("fdWorking");
            ForceDeleteResult res;
            try
            {
                res = await Task.Run(() =>
                {
                    int closed = ForceDeleter.CloseLockers(closable);
                    return ForceDeleter.ForceDelete(path) with { ClosedProcesses = closed };
                });
            }
            catch (Exception ex) { Logger.Log($"Force delete failed: {ex}"); _lblFdStatus.Text = ""; ShowErr(ex); return; }

            _lvFdLocks.Items.Clear();
            string report = string.Format(Loc.T("fdResult"), res.Deleted, res.ClosedProcesses, res.ScheduledForReboot, res.Failed);
            _lblFdStatus.Text = report;
            UpdateHeader();

            string details = res.Errors.Count == 0 ? "" : "\n\n" + string.Join("\n", res.Errors.Take(5)) + (res.Errors.Count > 5 ? "\n..." : "");
            if (res.ScheduledForReboot > 0)
            {
                if (MessageBox.Show(report + details + "\n\n" + Loc.T("fdRebootAsk"), Loc.T("fdDelete"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    Logger.Log("Force delete: restarting to finish pending deletes");
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 5") { UseShellExecute = false, CreateNoWindow = true });
                }
            }
            else
                MessageBox.Show(report + details, Loc.T("fdDelete"), MessageBoxButtons.OK, res.Failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
        finally { SetFdBusy(false); }
    }

    private void ApplyForceLanguage()
    {
        _lblFdInfo.Text = Loc.T("fdInfo");
        _fdPath.PlaceholderText = Loc.T("fdPathHint");
        _btnFdFile.Text = Loc.T("fdBrowseFile"); _btnFdFolder.Text = Loc.T("fdBrowseFolder");
        _btnFdScan.Text = Loc.T("fdScan"); _btnFdDelete.Text = Loc.T("fdDelete");
        _fdName.Text = Loc.T("colName"); _fdPid.Text = Loc.T("colPid"); _fdType.Text = Loc.T("colType"); _fdAction.Text = Loc.T("colAction");
        foreach (ListViewItem it in _lvFdLocks.Items)
            if (it.Tag is Locker l)
            {
                it.SubItems[2].Text = LockerTypeText(l.Kind);
                it.SubItems[3].Text = l.CanClose ? Loc.T("fdActClose") : l.Kind == LockerKind.Explorer ? Loc.T("fdActExplorer") : Loc.T("fdActKeep");
            }
    }
}
