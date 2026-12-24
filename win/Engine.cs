using System.Diagnostics;

namespace WinZapret2;

public static class Engine
{
    static Process _proc;
    static int? _adoptedPid;

    public static bool Running => (_proc != null && !_proc.HasExited) || (_adoptedPid != null && IsAlive(_adoptedPid.Value));
    public static int? Pid => _proc != null && !_proc.HasExited ? _proc.Id : _adoptedPid;
    public static string ExeSource => _proc != null ? "process" : _adoptedPid != null ? "adopted" : "none";

    public static bool IsAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }

    // adopt the engine left from a previous app run (state.json)
    public static void AdoptFromState(AppState st, bool allowStart)
    {
        if (st.Engine.Pid != null && IsAlive(st.Engine.Pid.Value) && allowStart)
        {
            _adoptedPid = st.Engine.Pid;
            Log.Write($"движок уже работает (pid {_adoptedPid}) — принят под управление");
        }
        else
        {
            if (st.Engine.Pid != null && st.Engine.WantRunning)
                Log.Write($"движок из прошлого запуска (pid {st.Engine.Pid}) не найден");
            st.Engine.WantRunning = false;
            st.Engine.Pid = null;
            st.Engine.Preset = null;
            st.Engine.StartedAt = null;
            StateStore.Save(st);
        }
    }

    // kill orphans (winws from THIS folder) when we are starting fresh
    public static void CleanupOrphans(AppState st)
    {
        string rootLower = AppPaths.Root.ToLowerInvariant();
        int? keep = st.Engine.Pid;
        foreach (var name in new[] { "winws", "winws2" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    string path = p.MainModule?.FileName ?? "";
                    if (!path.ToLowerInvariant().StartsWith(rootLower)) continue;   // foreign - don't touch
                    if (keep != null && p.Id == keep.Value) continue;
                    p.Kill(true);
                    Log.Write($"остановлен осиротевший {name} pid={p.Id}");
                }
                catch { }
            }
        }
    }

    // stop foreign engines (other zapret installs) - two engines corrupt traffic
    public static void StopForeign()
    {
        int? mine = Pid;
        string rootLower = AppPaths.Root.ToLowerInvariant();
        foreach (var name in new[] { "winws", "winws2" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (mine != null && p.Id == mine.Value) continue;
                    string path = p.MainModule?.FileName ?? "";
                    if (path.ToLowerInvariant().StartsWith(rootLower)) continue;
                    p.Kill(true);
                    Log.Write($"остановлен чужой движок {name} pid={p.Id}");
                }
                catch { }
            }
        }
    }

    public static bool Start(AppState st, string presetId, string exeName, List<string> args)
    {
        Stop(st, quiet: true);
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(AppPaths.Bin, exeName),
            WorkingDirectory = AppPaths.Bin,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Log.Write("winws: " + e.Data, persist: false); };
            p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Log.Write("winws: " + e.Data, persist: false); };
            p.Exited += (s, e) =>
            {
                try { Log.Write($"движок завершился (код {p.ExitCode})"); } catch { }
            };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _proc = p;
            _adoptedPid = null;
            st.Engine.WantRunning = true;
            st.Engine.Preset = presetId;
            st.Engine.Pid = p.Id;
            st.Engine.StartedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            StateStore.Save(st);
            Log.Write($"запущен {exeName} pid={p.Id} пресет={presetId} (аргументов: {args.Count})");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"не удалось запустить {exeName}: {ex.Message}");
            return false;
        }
    }

    public static bool Stop(AppState st, bool quiet = false)
    {
        int? pid = Pid;
        if (_proc != null)
        {
            try { if (!_proc.HasExited) { _proc.Kill(true); _proc.WaitForExit(3000); } } catch { }
            _proc = null;
        }
        _adoptedPid = null;
        if (pid != null && IsAlive(pid.Value))
        {
            try { using var p = Process.GetProcessById(pid.Value); p.Kill(true); } catch { }
            try { using var p = Process.GetProcessById(pid.Value); p.WaitForExit(3000); } catch { }
        }
        if (st != null)
        {
            st.Engine.WantRunning = false;
            st.Engine.Pid = null;
            st.Engine.Preset = null;
            st.Engine.StartedAt = null;
            StateStore.Save(st);
        }
        if (!quiet) Log.Write("движок остановлен");
        return true;
    }
}
