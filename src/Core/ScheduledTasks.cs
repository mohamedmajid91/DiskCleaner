using System.Diagnostics;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

/// <summary>حالة المهمة كما يرجّعها Task Scheduler (نفس القيم بأي لغة ويندوز).</summary>
public enum TaskState { Unknown = 0, Disabled = 1, Queued = 2, Ready = 3, Running = 4 }

public sealed record TaskInfo(string Name, TaskState State, DateTime? NextRun);

/// <summary>
/// مدير المهام المجدولة (طرف ثالث): العرض عبر واجهة Task Scheduler (COM) حتى الحالة ما تعتمد على لغة ويندوز،
/// والتفعيل/التعطيل/الحذف عبر schtasks.
/// </summary>
public static class ScheduledTasks
{
    private const int TASK_ENUM_HIDDEN = 1;

    public static List<TaskInfo> List()
    {
        var list = new List<TaskInfo>();
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Task Scheduler not available");
            dynamic svc = Activator.CreateInstance(type)!;
            svc.Connect();
            var folders = new Stack<dynamic>();
            folders.Push(svc.GetFolder("\\"));
            while (folders.Count > 0)
            {
                dynamic folder = folders.Pop();
                string path = folder.Path;
                if (path.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) continue;   // مهام النظام

                dynamic subs = folder.GetFolders(0);
                int ns = subs.Count;
                for (int i = 1; i <= ns; i++) folders.Push(subs[i]);

                dynamic tasks = folder.GetTasks(TASK_ENUM_HIDDEN);
                int nt = tasks.Count;
                for (int i = 1; i <= nt; i++)
                {
                    try
                    {
                        dynamic t = tasks[i];
                        string name = t.Path;
                        var state = (TaskState)(int)t.State;
                        DateTime next = t.NextRunTime;          // 1899-12-30 = ما عندها تشغيل قادم
                        list.Add(new TaskInfo(name, state, next.Year < 1900 ? null : next));
                    }
                    catch (Exception ex) { Logger.Log($"Task read failed: {ex.Message}"); }
                }
            }
        }
        catch (Exception ex) { Logger.Log($"Task list failed: {ex.Message}"); }
        return list.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void Enable(string name, bool enable) { Run($"/change /tn \"{name}\" {(enable ? "/enable" : "/disable")}"); Logger.Log($"Task {name} {(enable ? "enabled" : "disabled")}"); }
    public static void Delete(string name) { Run($"/delete /tn \"{name}\" /f"); Logger.Log($"Task deleted: {name}"); }

    private static void Run(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            p?.WaitForExit(15000);
        }
        catch (Exception ex) { Logger.Log($"schtasks failed: {ex.Message}"); }
    }
}
