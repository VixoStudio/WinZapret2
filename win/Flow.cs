using System.Diagnostics;

namespace WinZapret2;

// One-button flow: press once -> last working strategy verified in ~1-2s
// (fast probe polling instead of a 6s warmup); if it fails or absent -> the
// whole pool is scanned and the PASSING strategy with the LOWEST ping wins.
// VPN guard: an active VPN tunnel pauses the bypass and resumes it afterwards.
public static class Flow
{
    public static AppState St;
    public static string Phase = "idle";      // idle | connecting | connected | failed
    public static string ActivePreset;
    public static bool Busy;
    public static bool VpnPaused;
    public static string Note = "";
    public static readonly List<string> ProgressLog = new();

    static bool _tickBusy;
    static string _pausedPreset;
    static int _failStreak;
    static int _crashAttempts;
    static DateTime _lastCrashAt = DateTime.MinValue;
    static DateTime _lastWatch = DateTime.MinValue;
    static readonly object _logGate = new();

    public static bool WantDiscord => St?.Targets?.Discord ?? true;
    public static bool WantYouTube => St?.Targets?.YouTube ?? true;

    static void AddLog(string s)
    {
        lock (_logGate)
        {
            ProgressLog.Add(s);
            if (ProgressLog.Count > 24) ProgressLog.RemoveAt(0);
        }
    }

    public static string[] LogSnapshot()
    {
        lock (_logGate) return ProgressLog.ToArray();
    }

    public static async Task DisconnectAsync()
    {
        if (Busy) return;
        Busy = true;
        try
        {
            await Task.Run(() => Engine.Stop(St));
            Phase = "idle";
            ActivePreset = null;
            VpnPaused = false;
            Note = "";
            AddLog("Выключено");
        }
        finally { Busy = false; }
    }

    public static async Task ConnectAsync(string presetOverride, bool forceFull)
    {
        if (Busy) return;
        Busy = true;
        try
        {
            lock (_logGate) ProgressLog.Clear();
            Phase = "connecting";
            AddLog("Подключение…");

            var last = !string.IsNullOrEmpty(presetOverride) ? presetOverride : St.Autopilot.LastWorking;

            // VPN tunnel is up: no need to fight it - sit paused, resume itself later
            var vpns0 = Net.ActiveVpn();
            if (vpns0.Count > 0)
            {
                VpnPaused = true;
                _pausedPreset = last;
                ActivePreset = last;
                Phase = "connected";
                Note = $"VPN активен ({vpns0[0]}) — обход на паузе";
                Log.Write(Note);
                AddLog("VPN активен — жду отключения VPN");
                return;
            }

            await Task.Run(() => Engine.StopForeign());
            var iface = Net.PhysicalIfaceList();

            // ---------- FAST PATH: last working (or chosen) strategy ----------
            if (!forceFull && !string.IsNullOrEmpty(last) && Catalog.Find(last) != null)
            {
                AddLog($"Проверяю «{Catalog.NameOf(last)}»");
                if (Engine.Running)
                {
                    var q = await WaitKeysAsync(900, 1500);
                    if (q.ok) { Success(last, q.score); return; }
                }
                else if (await StartPresetAsync(last, iface))
                {
                    var q = await WaitKeysAsync(900, 2400);
                    if (q.ok) { Success(last, q.score); return; }
                }
                AddLog($"«{Catalog.NameOf(last)}» не прошла — ищу лучшую по пингу");
                await Task.Run(() => Engine.Stop(St, quiet: true));
            }

            // no general internet at all (boot/DHCP not ready, cable unplugged)?
            // scanning the pool for 20+ seconds makes no sense -> fail fast, honestly
            if (!await GeneralInternetAsync())
            {
                await Task.Run(() => Engine.Stop(St, quiet: true));
                Phase = "failed";
                ActivePreset = null;
                AddLog("Нет доступа в интернет — проверьте подключение");
                Log.Write("подключение: общего доступа в интернет нет, автоподбор отменён");
                return;
            }

            // ---------- AUTOPILOT: scan pool, pick the lowest ping ----------
            var passed = new List<(string id, long score)>();
            bool excellent = false;
            foreach (var id in Catalog.Data.AutopilotPool)
            {
                if (Catalog.Find(id) == null) continue;
                AddLog($"Тест: {Catalog.NameOf(id)}");
                if (!await StartPresetAsync(id, iface)) { AddLog($"не запустилась: {Catalog.NameOf(id)}"); continue; }
                var r = await WaitKeysAsync(900, 2300);
                if (r.ok)
                {
                    passed.Add((id, r.score));
                    AddLog($"{Catalog.NameOf(id)}: {r.score} мс");
                    if (r.score <= 40) excellent = true;   // already great - no need to scan the rest
                }
                else AddLog($"не прошла: {Catalog.NameOf(id)}");
                await Task.Run(() => Engine.Stop(St, quiet: true));
                if (excellent) break;
            }

            if (passed.Count > 0)
            {
                var best = passed.OrderBy(p => p.score).First();
                AddLog($"Лучший пинг: {Catalog.NameOf(best.id)} ({best.score} мс) — включаю");
                if (await StartPresetAsync(best.id, iface))
                {
                    var chk = await WaitKeysAsync(900, 2200);
                    if (chk.ok) { Success(best.id, chk.score); return; }
                }
            }

            await Task.Run(() => Engine.Stop(St, quiet: true));
            Phase = "failed";
            ActivePreset = null;
            AddLog("Ни одна стратегия не прошла проверку");
            Log.Write("автоподбор: ни одна стратегия не прошла проверку");
        }
        finally { Busy = false; }
    }

    static Task<bool> StartPresetAsync(string id, string iface)
    {
        return Task.Run(() =>
        {
            var cmd = Catalog.BuildCommand(id, iface, St.GameFilter.Tcp, St.GameFilter.Udp);
            if (cmd.exe == null) return false;
            return Engine.Start(St, id, cmd.exe, cmd.args);
        });
    }

    static void Success(string id, long score)
    {
        ActivePreset = id;
        St.Autopilot.LastWorking = id;
        St.Autopilot.TestedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        StateStore.Save(St);
        Phase = "connected";
        VpnPaused = false;
        Note = "";
        _failStreak = 0;
        _lastWatch = DateTime.Now;
        if ((DateTime.Now - _lastCrashAt).TotalSeconds > 90) _crashAttempts = 0;
        AddLog($"Подключено: {Catalog.NameOf(id)} · {score} мс");
        Log.Write($"подключено: {id} ({score} мс)");
    }

    // probes ONLY the chosen targets (Discord / YouTube / both).
    // score = worst latency among them (ms).
    public static async Task<(bool ok, long score)> ProbeKeysAsync(int timeoutMs = 0)
    {
        var tasks = new List<Task<ProbeResult>>();
        if (WantDiscord) tasks.Add(Net.HttpGetAsync("https://discord.com/api/v10/gateway", new[] { 200 }, timeoutMs));
        if (WantYouTube) tasks.Add(Net.HttpGetAsync("https://www.youtube.com/generate_204", new[] { 200, 204 }, timeoutMs));
        if (tasks.Count == 0) return (false, 0);
        await Task.WhenAll(tasks);
        bool ok = true;
        long score = 0;
        foreach (var t in tasks)
        {
            var r = t.Result;
            if (!r.Ok) ok = false;
            if (r.Ms > score) score = r.Ms;
        }
        return (ok, score);
    }

    // plain internet availability (no bypass needed for these two endpoints)
    static async Task<bool> GeneralInternetAsync()
    {
        var a = await Net.HttpGetAsync("https://cp.cloudflare.com/generate_204", new[] { 204, 200 }, 1400);
        if (a.Ok) return true;
        var b = await Net.HttpGetAsync("https://connectivitycheck.gstatic.com/generate_204", new[] { 204, 200 }, 1400);
        return b.Ok;
    }

    // probe-until-ready loop: replaces fixed 6s warmup, a working strategy
    // answers in ~0.4-1.2s, a dead one is rejected by maxWaitMs.
    static async Task<(bool ok, long score)> WaitKeysAsync(int perTryTimeoutMs, int maxWaitMs)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            int remain = maxWaitMs - (int)sw.ElapsedMilliseconds;
            if (remain <= 0) return (false, 0);
            var r = await ProbeKeysAsync(Math.Min(perTryTimeoutMs, Math.Max(320, remain)));
            if (r.ok) return r;
            if (sw.ElapsedMilliseconds >= maxWaitMs) return (false, 0);
            await Task.Delay(220);
        }
    }

    // periodic watch: VPN guard + engine crash recovery + self-heal on dead strategy
    public static async Task TickAsync()
    {
        if (Busy || _tickBusy || St == null) return;
        _tickBusy = true;
        try
        {
            var vpns = Net.ActiveVpn();

            if (vpns.Count > 0 && Engine.Running && !VpnPaused)
            {
                _pausedPreset = St.Engine.Preset ?? ActivePreset;
                VpnPaused = true;
                await Task.Run(() => Engine.Stop(St, quiet: true));
                Note = $"VPN активен ({vpns[0]}) — обход на паузе";
                Log.Write(Note);
            }
            else if (vpns.Count == 0 && VpnPaused)
            {
                VpnPaused = false;
                Note = "";
                Log.Write("VPN отключён — возобновляю обход");
                _tickBusy = false;
                await ConnectAsync(_pausedPreset, false);
                return;
            }

            // engine died on its own (killed externally / crashed): restart it a
            // few times with a limit, then surface an error instead of looping
            if (Phase == "connected" && !VpnPaused && !Engine.Running)
            {
                _crashAttempts++;
                _lastCrashAt = DateTime.Now;
                if (_crashAttempts <= 3)
                {
                    Log.Write($"движок неожиданно завершился — переподключаюсь (попытка {_crashAttempts})");
                    _tickBusy = false;
                    await ConnectAsync(ActivePreset, false);
                    return;
                }
                Phase = "failed";
                AddLog("Движок постоянно завершается — смотрите Журнал");
                Log.Write("движок завершается повторно — автоперезапуск остановлен");
                return;
            }

            if (Phase == "connected" && Engine.Running && !VpnPaused && (DateTime.Now - _lastWatch).TotalSeconds >= 30)
            {
                _lastWatch = DateTime.Now;
                var ok = (await ProbeKeysAsync()).ok;
                if (ok) _failStreak = 0;
                else if (++_failStreak >= 3)
                {
                    _failStreak = 0;
                    Log.Write("контрольная проверка не прошла 3 раза — перезапускаю подключение");
                    _tickBusy = false;
                    await ConnectAsync(null, false);
                    return;
                }
            }
        }
        catch { }
        finally { _tickBusy = false; }
    }
}
