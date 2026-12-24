using System.Text.Json;

namespace WinZapret2;

public class Preset
{
    public string Id = "", Name = "", Engine = "classic", Desc = "", Origin = "";
    public bool DiscordBuiltIn;
    public List<string> LuaInit = new();
    public List<string> PreArgs = new();
    public List<List<string>> Segments = new();
    public string WfTcp = "", WfUdp = "";
    public bool WfOut;
}

public class EditableList
{
    public string File = "", Title = "";
}

public class ProbeTarget
{
    public string Id = "", Title = "", Url = "";
    public int[] Expect = Array.Empty<int>();
    public bool Extra;
}

public class CatalogData
{
    public List<Preset> Presets = new();
    public List<string> AutopilotPool = new();
    public string AlwaysTcpAdd = "", AlwaysUdpAdd = "";
    public Dictionary<string, List<List<string>>> Always = new();
    public List<EditableList> EditableLists = new();
    public List<ProbeTarget> Targets = new();
    public string VerBolvan = "", VerFlowseal = "";
}

public static class Catalog
{
    static CatalogData _data;
    public static CatalogData Data => _data ??= Load();

    static string Str(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    static CatalogData Load()
    {
        var c = new CatalogData();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.CatalogFile));
            var r = doc.RootElement;

            if (r.TryGetProperty("versions", out var ver))
            {
                c.VerBolvan = Str(ver, "core");
                c.VerFlowseal = Str(ver, "flowseal");
            }

            if (r.TryGetProperty("always", out var always))
            {
                c.AlwaysTcpAdd = Str(always, "wfTcpAdd");
                c.AlwaysUdpAdd = Str(always, "wfUdpAdd");
                foreach (var eng in new[] { "classic", "lua" })
                {
                    if (always.TryGetProperty(eng, out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        var segs = new List<List<string>>();
                        foreach (var seg in arr.EnumerateArray())
                        {
                            var l = new List<string>();
                            foreach (var t in seg.EnumerateArray()) l.Add(t.GetString() ?? "");
                            segs.Add(l);
                        }
                        c.Always[eng] = segs;
                    }
                }
            }

            foreach (var p in r.GetProperty("presets").EnumerateArray())
            {
                var pr = new Preset
                {
                    Id = Str(p, "id"),
                    Name = Str(p, "name"),
                    Engine = Str(p, "engine"),
                    Desc = Str(p, "desc"),
                    Origin = Str(p, "origin"),
                    DiscordBuiltIn = p.TryGetProperty("discordBuiltIn", out var db) && db.ValueKind == JsonValueKind.True,
                };
                if (p.TryGetProperty("luaInit", out var li) && li.ValueKind == JsonValueKind.Array)
                    foreach (var t in li.EnumerateArray()) pr.LuaInit.Add(t.GetString() ?? "");
                if (p.TryGetProperty("preArgs", out var pa) && pa.ValueKind == JsonValueKind.Array)
                    foreach (var t in pa.EnumerateArray()) pr.PreArgs.Add(t.GetString() ?? "");
                if (p.TryGetProperty("wf", out var wf) && wf.ValueKind == JsonValueKind.Object)
                {
                    if (wf.TryGetProperty("tcpOut", out var to) && to.ValueKind == JsonValueKind.String) { pr.WfTcp = to.GetString() ?? ""; pr.WfOut = true; }
                    else if (wf.TryGetProperty("tcp", out var tc) && tc.ValueKind == JsonValueKind.String) pr.WfTcp = tc.GetString() ?? "";
                    if (wf.TryGetProperty("udpOut", out var uo) && uo.ValueKind == JsonValueKind.String) pr.WfUdp = uo.GetString() ?? "";
                    else if (wf.TryGetProperty("udp", out var ud) && ud.ValueKind == JsonValueKind.String) pr.WfUdp = ud.GetString() ?? "";
                }
                if (p.TryGetProperty("segments", out var segsEl) && segsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var seg in segsEl.EnumerateArray())
                    {
                        var l = new List<string>();
                        foreach (var t in seg.EnumerateArray()) l.Add(t.GetString() ?? "");
                        pr.Segments.Add(l);
                    }
                }
                c.Presets.Add(pr);
            }

            if (r.TryGetProperty("autopilotPool", out var pool) && pool.ValueKind == JsonValueKind.Array)
                foreach (var t in pool.EnumerateArray()) c.AutopilotPool.Add(t.GetString() ?? "");

            if (r.TryGetProperty("editableLists", out var el) && el.ValueKind == JsonValueKind.Array)
                foreach (var t in el.EnumerateArray())
                    c.EditableLists.Add(new EditableList { File = Str(t, "file"), Title = Str(t, "title") });

            if (r.TryGetProperty("targets", out var tg) && tg.ValueKind == JsonValueKind.Array)
            {
                foreach (var t in tg.EnumerateArray())
                {
                    var target = new ProbeTarget
                    {
                        Id = Str(t, "id"), Title = Str(t, "title"), Url = Str(t, "url"),
                        Extra = t.TryGetProperty("extra", out var ex) && ex.ValueKind == JsonValueKind.True,
                    };
                    var exp = new List<int>();
                    if (t.TryGetProperty("expect", out var arr) && arr.ValueKind == JsonValueKind.Array)
                        foreach (var n in arr.EnumerateArray()) if (n.TryGetInt32(out var v)) exp.Add(v);
                    target.Expect = exp.ToArray();
                    c.Targets.Add(target);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("catalog load error: " + ex.Message);
        }
        return c;
    }

    public static Preset Find(string id) => Data.Presets.FirstOrDefault(p => p.Id == id);
    public static string NameOf(string id) => Find(id)?.Name ?? (id ?? "");

    static string Render(string tok)
    {
        return tok
            .Replace("{BIN}", AppPaths.Bin + "\\")
            .Replace("{LISTS}", AppPaths.ListsDir + "\\")
            .Replace("{LUA}", AppPaths.LuaDir + "\\")
            .Replace("{SEP}", "\\");
    }

    static string UnionPorts(string a, string b)
    {
        var parts = a.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        foreach (var p in b.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()))
            if (p.Length > 0 && !parts.Contains(p)) parts.Add(p);
        return string.Join(",", parts);
    }

    public static (string exe, List<string> args) BuildCommand(string presetId, string iface, string gameTcp, string gameUdp)
    {
        var p = Find(presetId);
        if (p == null) return (null, null);
        gameTcp ??= ""; gameUdp ??= "";
        bool hasTcp = gameTcp.Length > 0, hasUdp = gameUdp.Length > 0;
        bool injectAlways = !p.DiscordBuiltIn;

        string wfTcp = p.WfTcp.Replace("{GAME_TCP_EXT}", hasTcp ? "," + gameTcp : "").Replace("{GAME_UDP_EXT}", hasUdp ? "," + gameUdp : "");
        string wfUdp = p.WfUdp.Replace("{GAME_TCP_EXT}", hasTcp ? "," + gameTcp : "").Replace("{GAME_UDP_EXT}", hasUdp ? "," + gameUdp : "");
        if (injectAlways)
        {
            wfTcp = UnionPorts(wfTcp, Data.AlwaysTcpAdd);
            wfUdp = UnionPorts(wfUdp, Data.AlwaysUdpAdd);
        }

        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(iface)) args.Add("--wf-iface=" + iface);
        args.Add((p.WfOut ? "--wf-tcp-out=" : "--wf-tcp=") + wfTcp);
        args.Add((p.WfOut ? "--wf-udp-out=" : "--wf-udp=") + wfUdp);
        foreach (var t in p.PreArgs) args.Add(Render(t));
        foreach (var t in p.LuaInit) args.Add("--lua-init=@" + Render(t));

        void Emit(List<List<string>> segs)
        {
            foreach (var seg in segs)
            {
                if (seg.Contains("SKIP_IF_NO_GAME_TCP") && !hasTcp) continue;
                if (seg.Contains("SKIP_IF_NO_GAME_UDP") && !hasUdp) continue;
                foreach (var tok in seg)
                {
                    if (tok == "SKIP_IF_NO_GAME_TCP" || tok == "SKIP_IF_NO_GAME_UDP") continue;
                    var rendered = Render(tok).Replace("{GAME_TCP}", gameTcp).Replace("{GAME_UDP}", gameUdp);
                    if (rendered.Length == 0 || rendered.EndsWith("=")) continue;
                    args.Add(rendered);
                }
                args.Add("--new");
            }
        }

        if (injectAlways && Data.Always.TryGetValue(p.Engine, out var alw)) Emit(alw);
        Emit(p.Segments);
        if (args.Count > 0 && args[^1] == "--new") args.RemoveAt(args.Count - 1);

        return (p.Engine == "lua" ? "winws2.exe" : "winws.exe", args);
    }
}
