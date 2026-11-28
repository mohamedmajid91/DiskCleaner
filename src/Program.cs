using DiskCleaner.Services;
using DiskCleaner.UI;

namespace DiskCleaner;

internal static class Program
{
    private const string MutexName = @"Local\DiskCleaner.SingleInstance";

    /// <summary>النسخة الشغّالة تنتظر هذا الحدث حتى تظهر نفسها لما المستخدم يفتح البرنامج مرة ثانية.</summary>
    public const string ShowEventName = @"Local\DiskCleaner.Show";

    [STAThread]
    private static int Main(string[] args)
    {
        // حذف بقايا تحديث سابق (<exe>.old / <exe>.new) بالخلفية
        Updater.CleanupLeftoversInBackground();

        // وضع صامت من سطر الأوامر (للتنظيف المجدول)
        if (Cli.WantsSilentClean(args))
            return Cli.RunSilentClean(args);

        // نسخة وحدة بس: إذا البرنامج شغّال (حتى لو مخفي بالـ tray) نظهره بدل ما نفتح نسخة ثانية.
        // ننتظر 3 ثواني أول: بعد التحديث الذاتي النسخة القديمة تكون بعدها تتسكّر.
        using var mutex = new Mutex(false, MutexName);
        if (!Acquire(mutex))
        {
            try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { }
            return 0;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Logger.Log($"FATAL (background): {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => { Logger.Log($"Background task error: {e.Exception}"); e.SetObserved(); };

        ApplicationConfiguration.Initialize();
        try
        {
            Logger.Log($"=== Started v{App.Version} ===");
            Application.Run(new MainForm());
            return 0;
        }
        catch (Exception ex)
        {
            Logger.Log($"FATAL: {ex}");
            MessageBox.Show(ex.Message, "Disk & RAM Cleaner", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally { try { mutex.ReleaseMutex(); } catch { } }
    }

    private static bool Acquire(Mutex m)
    {
        try { return m.WaitOne(3000); }
        catch (AbandonedMutexException) { return true; }   // النسخة السابقة طاحت بدون ما تسكّر صح
    }

    /// <summary>خطأ بالواجهة: نسجّله ونبلّغ المستخدم، والبرنامج يكمل بدل ما يطيح.</summary>
    private static void ReportError(Exception ex)
    {
        Logger.Log($"UI error: {ex}");
        try { MessageBox.Show($"{Loc.T("unexpectedError")}\n{App.LogFile}\n\n{ex.Message}", "Disk & RAM Cleaner", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch { }
    }
}
