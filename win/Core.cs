using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace WinZapret2;

public static class AppPaths
{
    public static readonly string Root = AppContext.BaseDirectory.TrimEnd('\\');
    public static string Bin => Path.Combine(Root, "bin");
    public static string ListsDir => Path.Combine(Root, "lists");
    public static string LuaDir => Path.Combine(Root, "lua");
    public static string Data => Path.Combine(Root, "data");
    public static string Logs => Path.Combine(Data, "logs");
    public static string StateFile => Path.Combine(Data, "state.json");
    public static string EngineLogFile => Path.Combine(Logs, "engine.log");
    public static string CatalogFile => Path.Combine(Root, "server", "catalog.json");
    public static string IconFile => Path.Combine(Root, "assets", "icon.ico");
    public const string AppVersion = "38.4.0";
}

public class EngineState
{
    public bool WantRunning { get; set; }
    public string Preset { get; set; }
    public int? Pid { get; set; }
    public long? StartedAt { get; set; }
    public int? ExitCode { get; set; }
}

public class AutopilotState
{
    public bool Enabled { get; set; }
    public string LastWorking { get; set; }
    public long? TestedAt { get; set; }
    public object LastReport { get; set; }
}

public class GameFilterState
{
    public string Tcp { get; set; } = "";
    public string Udp { get; set; } = "";
}

public class TargetsState
{
    public bool Discord { get; set; } = true;
    public bool YouTube { get; set; } = true;
}

public class AppState
{
    public EngineState Engine { get; set; } = new();
    public AutopilotState Autopilot { get; set; } = new();
    public bool Autostart { get; set; }
    public GameFilterState GameFilter { get; set; } = new();
    public TargetsState Targets { get; set; } = new();
}

public static class StateStore
{
    static readonly JsonSerializerOptions Opt = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static AppState Load()
    {
        try
        {
            if (File.Exists(AppPaths.StateFile))
            {
                var s = JsonSerializer.Deserialize<AppState>(File.ReadAllText(AppPaths.StateFile), Opt);
                if (s != null)
                {
                    s.Engine ??= new EngineState();
                    s.Autopilot ??= new AutopilotState();
                    s.GameFilter ??= new GameFilterState();
                    s.Targets ??= new TargetsState();
                    return s;
                }
            }
        }
        catch { }
        return new AppState();
    }

    public static void Save(AppState s)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            var tmp = AppPaths.StateFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Opt), Encoding.UTF8);
            File.Move(tmp, AppPaths.StateFile, true);
        }
        catch { }
    }
}

public static class Log
{
    static readonly object Gate = new();
    public static readonly List<string> Lines = new();

    // persist=false: engine console noise goes to memory only (Journal page),
    // no per-line disk append -> less CPU/disk churn on winws startup.
    public static void Write(string msg, bool persist = true)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}";
        lock (Gate)
        {
            Lines.Add(line);
            if (Lines.Count > 500) Lines.RemoveRange(0, Lines.Count - 400);
            if (!persist) return;
            try
            {
                Directory.CreateDirectory(AppPaths.Logs);
                File.AppendAllText(AppPaths.EngineLogFile, line + "\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    public static void Clear()
    {
        lock (Gate) Lines.Clear();
    }

    public static string[] Snapshot()
    {
        lock (Gate) return Lines.ToArray();
    }
}

public static class AutoStart
{
    const string TaskName = "WinZapret2";

    static int Run(string file, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (!p.WaitForExit(9000)) { try { p.Kill(); } catch { } }
            return p.HasExited ? p.ExitCode : -1;
        }
        catch { return -1; }
    }

    public static bool Ensure()
    {
        try
        {
            var exe = Environment.ProcessPath ?? Path.Combine(AppPaths.Root, "WinZapret2.exe");
            var tr = "\\\"" + exe + "\\\" --hidden";
            var code = Run("schtasks", $"/Create /TN \"{TaskName}\" /TR \"{tr}\" /SC ONLOGON /RL HIGHEST /F");
            return code == 0;
        }
        catch { return false; }
    }

    public static void Remove()
    {
        Run("schtasks", $"/Delete /TN \"{TaskName}\" /F");
    }
}
