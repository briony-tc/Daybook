using Microsoft.Win32;

namespace Daybook;

/// <summary>Whether Windows opens Daybook when you sign in.</summary>
public static class OpenAtStartup
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // Where Windows Settings and Task Manager record "turned off" for a startup app.
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    // Scratch runs get their own entry, so they can't disturb the real one.
    private static readonly string Name =
        Environment.GetEnvironmentVariable("DAYBOOK_DATA") is null ? "Daybook" : "Daybook (scratch)";

    public static bool IsOn
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(Run);
            if (run?.GetValue(Name) is null) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(Approved);
            var turnedOff = approved?.GetValue(Name) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
            return !turnedOff;
        }
    }

    public static void Set(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(Run);
        if (on) run.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else run.DeleteValue(Name, throwOnMissingValue: false);
        using var approved = Registry.CurrentUser.OpenSubKey(Approved, writable: true);
        approved?.DeleteValue(Name, throwOnMissingValue: false);
    }
}
