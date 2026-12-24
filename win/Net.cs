using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace WinZapret2;

public class ProbeResult
{
    public bool Ok;
    public int Status;
    public long Ms;
    public string Error = "";
}

public static class Net
{
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AllowAutoRedirect = true,
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("WinZapret2/38");
        return c;
    }

    public static async Task<ProbeResult> HttpGetAsync(string url, int[] expect, int timeoutMs = 0)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cts = timeoutMs > 0 ? new CancellationTokenSource(timeoutMs) : null;
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts?.Token ?? CancellationToken.None);
            sw.Stop();
            int code = (int)resp.StatusCode;
            return new ProbeResult { Ok = expect.Contains(code), Status = code, Ms = sw.ElapsedMilliseconds };
        }
        catch (Exception ex)
        {
            sw.Stop();
            bool timeout = ex is TaskCanceledException || ex is OperationCanceledException;
            return new ProbeResult { Ok = false, Status = 0, Ms = sw.ElapsedMilliseconds, Error = timeout ? "timeout" : "нет связи" };
        }
    }

    public static async Task<HttpResponseMessage> HttpGetRawAsync(HttpRequestMessage req)
    {
        try { return await Http.SendAsync(req); }
        catch { return null; }
    }

    // ---- adapters (physical only for --wf-iface, VPN/tunnel detection) ----

    static readonly Regex TunRx = new(
        "wireguard|wintun|openvpn|tap[- ]?windows|tap[- ]?win|tun2socks|sing[- ]?box|amnezia|outline|nordlynx|proton|surfshark|mullvad|tailscale|zerotier|cloudflare|warp|happ|hiddify|nekobox|nekoray|xray|v2ray|clash|mihomo|anyconnect|fortinet|globalprotect|pangp|vpn|tunnel",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly Regex VirtRx = new(
        "hyper-?v|vmware|virtualbox|vbox|bluetooth|loopback|pseudo|isatap|teredo|wan miniport",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly string[] VpnProcesses =
    {
        "wireguard", "openvpn", "openvpn-gui", "amneziavpn", "amnezia", "outline", "outline-client",
        "warp-svc", "cloudflarewarp", "warp", "happ", "hiddify", "nekobox", "nekoray", "v2rayn", "xray",
        "clash-verge", "clash", "mihomo", "tun2proxy", "sing-box", "tailscale", "nordvpn", "protonvpn",
        "openconnect", "fortitray", "forticlient", "globalprotect", "windscribe", "expressvpn", "cyberghost",
        "privateinternetaccess", "pia", "mozillavpn", "mozilla vpn", "surfshark",
    };

    public static List<int> PhysicalIfIndexes()
    {
        var res = new List<int>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var blob = nic.Name + " " + nic.Description;
                if (TunRx.IsMatch(blob) || VirtRx.IsMatch(blob)) continue;
                int idx = -1;
                try { idx = nic.GetIPProperties()?.GetIPv4Properties()?.Index ?? -1; } catch { }
                if (idx > 0 && !res.Contains(idx)) res.Add(idx);
            }
        }
        catch { }
        return res;
    }

    public static string PhysicalIfaceList() => string.Join(",", PhysicalIfIndexes());

    // active VPN = an UP tunnel adapter (WireGuard/Wintun/TAP/OpenVPN...).
    // Running VPN clients in the background do NOT count: only a real tunnel
    // (otherwise a tray icon like Happ would pause the bypass for nothing).
    public static List<string> ActiveVpn()
    {
        var hits = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var blob = nic.Name + " " + nic.Description;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel || TunRx.IsMatch(blob))
                    hits.Add(nic.Name);
            }
        }
        catch { }
        return hits;
    }
}
