using System.Diagnostics;
using System.Security.Principal;

namespace WinZapret2;

static class Program
{
    public const string MutexName = "WinZapret2_Instance_v38";
    public const string ShowEventName = "WinZapret2_Show_v38";
    public const string ExitEventName = "WinZapret2_Exit_v38";
    public const string ToggleEventName = "WinZapret2_Toggle_v38";

    public static bool IsAdmin()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    static bool TrySignalExisting()
    {
        try
        {
            if (!Mutex.TryOpenExisting(MutexName, out var m)) return false;
            m.Dispose();
            try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { }
            return true;
        }
        catch { return false; }
    }

    [STAThread]
    static void Main(string[] args)
    {
        try
        {
            // Windows elevates silently here (ConsentPromptBehaviorAdmin=0)
            if (args.Contains("--exit"))
            {
                try { using var ev = EventWaitHandle.OpenExisting(ExitEventName); ev.Set(); } catch { }
                return;
            }
            if (args.Contains("--toggle"))
            {
                try { using var ev = EventWaitHandle.OpenExisting(ToggleEventName); ev.Set(); } catch { }
                return;
            }

            // another instance is already running -> just show its window
            if (TrySignalExisting()) return;

            // winws requires admin; Windows elevates silently on this setup
            if (!IsAdmin() && Environment.GetEnvironmentVariable("WZ_NO_ELEVATE") != "1")
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Environment.ProcessPath,
                    UseShellExecute = true,
                    Verb = "runas",
                    Arguments = string.Join(" ", args.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a)),
                };
                try { Process.Start(psi); } catch { }
                return;
            }

            using var mutex = new Mutex(true, MutexName, out bool createdNew);
            if (!createdNew) { TrySignalExisting(); return; }

            // capture every unhandled exception (UI thread and background) into fatal.log
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                WriteFatal("AppDomain.UnhandledException", e.ExceptionObject as Exception);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => WriteFatal("Application.ThreadException", e.Exception);

            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm(args));
        }
        catch (Exception ex)
        {
            WriteFatal("Main", ex);
        }
    }

    static void WriteFatal(string where, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Logs);
            var text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}: {ex}\r\n";
            File.AppendAllText(Path.Combine(AppPaths.Logs, "fatal.log"), text, System.Text.Encoding.UTF8);
        }
        catch { }
    }
}
