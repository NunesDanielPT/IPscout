using IPscout.Core.Net;

namespace IPscout.Core.Discovery;

/// <summary>
/// Junta as observações num único equipamento por (MAC, IP). Não é thread-safe: chamar sempre da mesma thread (a da interface).
/// </summary>
public sealed class DeviceTable
{
    private readonly Dictionary<string, Device> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Device> _list = new();

    public OuiDb Oui { get; set; } = OuiDb.Empty;
    /// <summary>MACs e IPs do próprio PC (não aparecem na lista).</summary>
    public HashSet<string> OwnMacs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> OwnIps { get; } = new();

    public IReadOnlyList<Device> Devices => _list;
    public event Action<Device>? Added;

    public void Clear() { _byKey.Clear(); _list.Clear(); }

    /// <summary>Esquece um equipamento (se voltar a aparecer, entra como novo).</summary>
    public void Remove(Device d)
    {
        _list.Remove(d);
        foreach (var k in _byKey.Where(kv => kv.Value == d).Select(kv => kv.Key).ToList()) _byKey.Remove(k);
    }

    private static string Key(string mac, string ip) => $"{mac}|{ip}";

    /// <summary>Junta a observação. Devolve o equipamento (novo ou atualizado) ou null se foi ignorada.</summary>
    public Device? Merge(Observation o)
    {
        var mac = Mac.Normalize(o.Mac);
        var ipOk = IPv4.TryParse(o.Ip, out var ipv) && ipv != 0;
        var ip = ipOk ? IPv4.ToText(ipv) : "";
        if (ipOk && (!IPv4.IsUsableHost(ipv) || IPv4.IsLoopback(ipv))) return null;
        if (mac.Length == 0 && !ipOk) return null;
        if (mac.Length > 0 && OwnMacs.Contains(mac)) return null;
        if (ipOk && OwnIps.Contains(ip)) return null;

        Device? d = null;
        if (mac.Length > 0)
        {
            _byKey.TryGetValue(Key(mac, ip), out d);
            if (d is null && ipOk && _byKey.TryGetValue(Key("", ip), out var ipOnly))
            {
                // sabíamos o IP mas não o MAC: completa
                _byKey.Remove(Key("", ip));
                ipOnly.Mac = mac;
                _byKey[Key(mac, ip)] = ipOnly;
                d = ipOnly;
            }
            if (d is null && ipOk && _byKey.TryGetValue(Key(mac, ""), out var noIp))
            {
                // pedia DHCP e agora já tem IP
                _byKey.Remove(Key(mac, ""));
                noIp.Ip = ip;
                _byKey[Key(mac, ip)] = noIp;
                d = noIp;
            }
            if (d is null && !ipOk)
                d = _list.FirstOrDefault(x => x.Mac == mac); // DHCP de um equipamento que já conhecemos
        }
        else
        {
            _byKey.TryGetValue(Key("", ip), out d);
            d ??= _list.FirstOrDefault(x => x.Ip == ip);
        }

        bool isNew = d is null;
        if (d is null)
        {
            d = new Device { Ip = ip, Mac = mac, FirstSeen = o.When };
            _byKey[Key(mac, ip)] = d;
            _list.Add(d);
        }

        if (d.Mac.Length > 0 && d.Vendor.Length == 0)
        {
            var v = Mac.IsLocallyAdministered(d.Mac) ? "" : Oui.Lookup(d.Mac) ?? "";
            if (v.Length > 0) d.Vendor = v;
        }
        if (!string.IsNullOrWhiteSpace(o.Name) && (d.Name.Length == 0 || o.Source is Seen.Onvif or Seen.Mdns)) d.Name = o.Name.Trim();
        if (!string.IsNullOrWhiteSpace(o.Model) && d.Model.Length == 0) d.Model = o.Model.Trim();
        if (!string.IsNullOrWhiteSpace(o.Url) && d.Url.Length == 0) d.Url = o.Url.Trim();
        if (!string.IsNullOrWhiteSpace(o.Note)) d.Note = o.Note.Trim();
        if (!string.IsNullOrWhiteSpace(o.LooksFor)) d.LooksFor = o.LooksFor!;
        if (!string.IsNullOrWhiteSpace(o.Service)) d.AddService(o.Service!);
        if (o.Vlan > 0) d.Vlan = o.Vlan;
        d.Seen |= o.Source;
        if (o.When > d.LastSeen) d.LastSeen = o.When;
        var kind = OuiDb.Guess(d.Vendor, d.DisplayName + " " + string.Join(" ", d.Services));
        if (kind != DeviceKind.Unknown) d.Kind = kind;

        if (isNew) Added?.Invoke(d);
        return d;
    }

    /// <summary>Atualiza "dá para comunicar" com as redes que o PC tem agora.</summary>
    public void UpdateReachable(IEnumerable<Subnet> pcSubnets)
    {
        var subs = pcSubnets.ToList();
        foreach (var d in _list)
            d.Reachable = IPv4.TryParse(d.Ip, out var v) && v != 0 && subs.Any(s => s.Contains(v));
    }

    /// <summary>Redes onde há equipamentos (assume /24), com quantos equipamentos tem cada uma.</summary>
    public List<(Subnet Subnet, int Count)> SubnetsSeen()
        => _list.Where(d => d.HasIp && !IPv4.IsLinkLocal(d.IpSort))
                .GroupBy(d => Subnet.Of(d.IpSort, 0xFFFFFF00))
                .Select(g => (g.Key, g.Count()))
                .OrderByDescending(x => x.Item2).ToList();
}
