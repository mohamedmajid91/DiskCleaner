using System.Diagnostics;
using System.ServiceProcess;
using DiskCleaner.Services;

namespace DiskCleaner.Core;

public sealed record ServiceInfo(string Name, string Display, string Status, string StartType);

/// <summary>إدارة خدمات ويندوز: عرض، تشغيل/إيقاف، وتغيير نوع البدء.</summary>
public static class ServiceManager
{
    // خدمات أساسية: إيقافها أو تعطيلها يكسر ويندوز (الإقلاع، الشبكة، الأمان، أو رفع الصلاحيات UAC)
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "Appinfo", "Winmgmt", "EventLog", "PlugPlay", "Power",
        "BFE", "mpssvc", "WinDefend", "SecurityHealthService", "CryptSvc", "KeyIso", "ProfSvc", "Schedule",
        "LSM", "SamSs", "nsi", "gpsvc", "BrokerInfrastructure", "CoreMessagingRegistrar", "SystemEventsBroker",
        "StateRepository", "UserManager", "EventSystem", "Dhcp", "Dnscache", "AudioSrv", "AudioEndpointBuilder",
        "Wcmsvc", "VaultSvc"
    };

    /// <summary>خدمة حرجة: ممنوع إيقافها أو جعلها يدوية/معطّلة.</summary>
    public static bool IsCritical(string name) => Critical.Contains(name);

    public static List<ServiceInfo> List()
    {
        var list = new List<ServiceInfo>();
        foreach (var s in ServiceController.GetServices())
        {
            try { list.Add(new ServiceInfo(s.ServiceName, string.IsNullOrEmpty(s.DisplayName) ? s.ServiceName : s.DisplayName, s.Status.ToString(), s.StartType.ToString())); }
            catch { }
            finally { s.Dispose(); }
        }
        return list.OrderBy(x => x.Display, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void Start(string name)
    {
        try { using var s = new ServiceController(name); if (s.Status != ServiceControllerStatus.Running) { s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10)); } Logger.Log($"Service start: {name}"); }
        catch (Exception ex) { Logger.Log($"Service start {name} failed: {ex.Message}"); }
    }

    public static void Stop(string name)
    {
        if (IsCritical(name)) { Logger.Log($"Service stop blocked (critical): {name}"); return; }
        try { using var s = new ServiceController(name); if (s.CanStop && s.Status != ServiceControllerStatus.Stopped) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); } Logger.Log($"Service stop: {name}"); }
        catch (Exception ex) { Logger.Log($"Service stop {name} failed: {ex.Message}"); }
    }

    /// <summary>mode: auto | demand | disabled</summary>
    public static void SetStartup(string name, string mode)
    {
        if (IsCritical(name) && mode != "auto") { Logger.Log($"Service config blocked (critical): {name} -> {mode}"); return; }
        try
        {
            Process.Start(new ProcessStartInfo("sc.exe", $"config \"{name}\" start= {mode}") { UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(8000);
            Logger.Log($"Service {name} startup = {mode}");
        }
        catch (Exception ex) { Logger.Log($"Service config {name} failed: {ex.Message}"); }
    }
}
