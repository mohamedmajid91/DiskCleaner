using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DiskCleaner.Services;

/// <summary>
/// تحديث ذاتي: يقارن الإصدار، ينزّل النسخة الجديدة بجانب الـ exe، يتحقّق من بصمتها SHA-256
/// (من ملف DiskCleaner.exe.sha256 بنفس الإصدار)، ثم يستبدل نفسه ويعيد التشغيل.
/// ما يُستخدم أي مجلد يگدر يكتب بيه مستخدم عادي، فما يصير برنامج ثاني يبدّل الملف قبل ما نشغّله كمدير.
/// </summary>
public static class Updater
{
    private static string VersionUrl => $"https://raw.githubusercontent.com/{App.RepoOwner}/{App.RepoName}/main/version.txt";
    private static string ExeUrl     => $"https://github.com/{App.RepoOwner}/{App.RepoName}/releases/latest/download/DiskCleaner.exe";
    private static string HashUrl    => ExeUrl + ".sha256";

    private static string NewPath => App.ExePath + ".new";
    private static string OldPath => App.ExePath + ".old";

    /// <summary>يرجّع أحدث إصدار من GitHub، أو null عند الفشل.</summary>
    public static async Task<string?> GetLatestVersionAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            return (await http.GetStringAsync(VersionUrl)).Trim();
        }
        catch (Exception ex) { Logger.Log($"Update check failed: {ex.Message}"); return null; }
    }

    /// <summary>
    /// ينزّل النسخة الجديدة إلى "&lt;exe&gt;.new" ويتحقّق من بصمتها. عند أي فشل (ومنه عدم تطابق البصمة)
    /// يحذف الملف ويرمي استثناء. يرجّع مسار الملف المتحقَّق منه.
    /// </summary>
    public static async Task<string> DownloadVerifiedAsync(IProgress<int>? progress, CancellationToken ct = default)
    {
        string dest = NewPath;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        string expected = ParseHash(await http.GetStringAsync(HashUrl, ct));
        try
        {
            using (var resp = await http.GetAsync(ExeUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? -1L;
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[81920];
                long read = 0; int n;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, n), ct);
                    read += n;
                    if (total > 0) progress?.Report((int)(read * 100 / total));
                }
            }

            string actual;
            await using (var vs = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.Read))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(vs, ct));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"SHA-256 mismatch: expected {expected}, got {actual}");

            Logger.Log($"Update downloaded and verified (SHA-256 {actual})");
            return dest;
        }
        catch { TryDelete(dest); throw; }
    }

    /// <summary>أول 64 حرف hex بملف البصمة.</summary>
    private static string ParseHash(string text)
    {
        var m = Regex.Match(text, "[0-9a-fA-F]{64}");
        if (!m.Success) throw new InvalidDataException("Release has no valid SHA-256 checksum");
        return m.Value;
    }

    /// <summary>
    /// يستبدل الملف الشغّال: ويندوز يسمح بإعادة تسمية exe شغّال، فنسمّيه .old ونحط الجديد مكانه،
    /// وإذا فشل نرجّع القديم. بعدها نشغّل النسخة الجديدة (والمستدعي يسكّر البرنامج).
    /// </summary>
    public static void ApplyAndRestart(string newExe)
    {
        string exe = App.ExePath;
        TryDelete(OldPath);
        File.Move(exe, OldPath);
        try { File.Move(newExe, exe); }
        catch { File.Move(OldPath, exe); throw; }
        Logger.Log("Update applied; restarting");
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
    }

    /// <summary>يحذف بقايا تحديث سابق (.old/.new) بالخلفية؛ النسخة القديمة يمكن بعدها تسكّر فنعيد المحاولة.</summary>
    public static void CleanupLeftoversInBackground()
    {
        string exe = App.ExePath;
        if (string.IsNullOrEmpty(exe)) return;
        Task.Run(async () =>
        {
            for (int i = 0; i < 5; i++)
            {
                TryDelete(OldPath); TryDelete(NewPath);
                if (!File.Exists(OldPath) && !File.Exists(NewPath)) return;
                await Task.Delay(2000);
            }
        });
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
