using System.IO;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using IPscout.Core.Net;
using Microsoft.Win32;

namespace IPscout.Win;

/// <summary>Uma placa de rede do PC, com a configuração que tem agora.</summary>
public sealed class AdapterInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Mac { get; init; } = "";
    public bool Up { get; init; }
    public long SpeedBps { get; init; }
    public int IfIndex { get; init; }
    public bool Wireless { get; init; }
    public bool Virtual { get; init; }
    /// <summary>Configuração gravada (registo) + IPs ativos.</summary>
    public AdapterConfig Config { get; init; } = new();
    /// <summary>IPs ativos neste momento (com o estado da verificação de duplicados).</summary>
    public List<(IpEntry Entry, bool Duplicate, bool Tentative)> Active { get; init; } = new();
    public bool HasGateway => Active.Count > 0 && Config.Gateways.Count > 0;

    public string SpeedText => !Up ? "" : SpeedBps >= 1_000_000_000 ? $"{SpeedBps / 1_000_000_000.0:0.#} Gbps" : SpeedBps > 0 ? $"{SpeedBps / 1_000_000} Mbps" : "";
    public IEnumerable<Subnet> Subnets => Active.Select(a => a.Entry.Subnet);
    public override string ToString() => Name;
}

/// <summary>Leitura e alteração da configuração de rede do Windows (netsh + registo).</summary>
public static class WinNet
{
    public static List<AdapterInfo> List()
    {
        var res = new List<AdapterInfo>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp) continue;
            if (!ni.Supports(NetworkInterfaceComponent.IPv4)) continue;
            var desc = ni.Description ?? "";
            // filtros/minis do Windows que não interessam
            if (desc.Contains("Filter", StringComparison.OrdinalIgnoreCase) || desc.Contains("Miniport", StringComparison.OrdinalIgnoreCase)
                || desc.Contains("Kernel Debug", StringComparison.OrdinalIgnoreCase) || desc.Contains("Teredo", StringComparison.OrdinalIgnoreCase)
                || desc.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)) continue;
            try { res.Add(Read(ni)); } catch (Exception ex) { App.Log("ADAPTER " + ni.Name, ex); }
        }
        return res.OrderByDescending(a => a.Up).ThenBy(a => a.Virtual).ThenBy(a => a.Name).ToList();
    }

    public static AdapterInfo? Get(string id) => List().FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private static AdapterInfo Read(NetworkInterface ni)
    {
        var props = ni.GetIPProperties();
        var v4 = props.GetIPv4Properties();
        var active = new List<(IpEntry, bool, bool)>();
        foreach (var u in props.UnicastAddresses)
        {
            if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
            var mask = u.IPv4Mask is { } m && !m.Equals(System.Net.IPAddress.Any) ? m.ToString() : IPv4.ToText(IPv4.MaskFromPrefix(u.PrefixLength));
            bool dup = false, tentative = false;
            try
            {
                dup = u.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Duplicate;
                tentative = u.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Tentative;
            }
            catch { }
            active.Add((new IpEntry(u.Address.ToString(), mask), dup, tentative));
        }
        var gws = props.GatewayAddresses.Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any))
            .Select(g => g.Address.ToString()).ToList();

        var cfg = ReadRegistry(ni.Id) ?? new AdapterConfig { Dhcp = v4?.IsDhcpEnabled ?? true };
        cfg.AdapterId = ni.Id;
        cfg.Name = ni.Name;
        try { cfg.Forwarding = v4?.IsForwardingEnabled ?? false; } catch { }
        if (cfg.Dhcp)
        {
            // em DHCP o que interessa guardar é o que está atribuído agora (para manter a ligação se for preciso)
            cfg.Addresses = active.Select(a => a.Item1).ToList();
            cfg.Gateways = gws;
        }

        var desc = ni.Description ?? "";
        bool isVirtual = desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
            || desc.Contains("VMware", StringComparison.OrdinalIgnoreCase) || desc.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase)
            || desc.Contains("TAP-", StringComparison.OrdinalIgnoreCase) || desc.Contains("WireGuard", StringComparison.OrdinalIgnoreCase)
            || desc.Contains("Tailscale", StringComparison.OrdinalIgnoreCase) || desc.Contains("ZeroTier", StringComparison.OrdinalIgnoreCase);

        return new AdapterInfo
        {
            Id = ni.Id,
            Name = ni.Name,
            Description = desc,
            Mac = Mac.Normalize(ni.GetPhysicalAddress().ToString()),
            Up = ni.OperationalStatus == OperationalStatus.Up,
            SpeedBps = ni.OperationalStatus == OperationalStatus.Up ? Math.Max(0, ni.Speed) : 0,
            IfIndex = v4?.Index ?? 0,
            Wireless = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
            Virtual = isVirtual,
            Config = cfg,
            Active = active,
        };
    }

    /// <summary>Configuração gravada da placa (funciona mesmo com o cabo desligado).</summary>
    private static AdapterConfig? ReadRegistry(string id)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{id}");
            if (k is null) return null;
            var cfg = new AdapterConfig { Dhcp = Convert.ToInt32(k.GetValue("EnableDHCP", 1)) != 0 };
            var ips = k.GetValue("IPAddress") as string[] ?? Array.Empty<string>();
            var masks = k.GetValue("SubnetMask") as string[] ?? Array.Empty<string>();
            for (int i = 0; i < ips.Length; i++)
            {
                if (!IPv4.TryParse(ips[i], out var ip) || ip == 0) continue;
                var mask = i < masks.Length && IPv4.TryParse(masks[i], out _) ? masks[i] : "255.255.255.0";
                cfg.Addresses.Add(new IpEntry(ips[i], mask));
            }
            cfg.Gateways = (k.GetValue("DefaultGateway") as string[] ?? Array.Empty<string>()).Where(g => IPv4.TryParse(g, out var v) && v != 0).ToList();
            var ns = k.GetValue("NameServer") as string ?? "";
            cfg.Dns = ns.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Where(d => IPv4.TryParse(d, out _)).ToList();
            return cfg;
        }
        catch { return null; }
    }

    public sealed record NetshResult(string Args, int Code, string Output)
    {
        public bool Ok => Code == 0;
    }

    /// <summary>Corre o netsh e devolve o resultado (o texto vem na língua do Windows).</summary>
    public static NetshResult Run(string args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        try
        {
            psi.StandardOutputEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            psi.StandardErrorEncoding = psi.StandardOutputEncoding;
        }
        catch { }
        using var p = Process.Start(psi)!;
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return new(args, -1, "timeout"); }
        var text = (outTask.Result + "\n" + errTask.Result).Trim();
        return new(args, p.ExitCode, text);
    }

    /// <summary>Espera que os IPs indicados fiquem ativos (fim da verificação de duplicados). Devolve os que ficaram duplicados.</summary>
    public static async Task<List<string>> WaitForAddresses(string adapterId, IEnumerable<string> ips, int timeoutMs = 4000)
    {
        var want = ips.ToHashSet();
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            var a = Get(adapterId);
            if (a is null || !a.Up) return new();
            var found = a.Active.Where(x => want.Contains(x.Entry.Address)).ToList();
            var dups = found.Where(x => x.Duplicate).Select(x => x.Entry.Address).ToList();
            if (found.Count == want.Count && found.All(x => !x.Tentative)) return dups;
            await Task.Delay(250);
        }
        var last = Get(adapterId);
        return last?.Active.Where(x => want.Contains(x.Entry.Address) && x.Duplicate).Select(x => x.Entry.Address).ToList() ?? new();
    }
}
