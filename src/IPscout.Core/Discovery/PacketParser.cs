using System.Text;
using IPscout.Core.Net;

namespace IPscout.Core.Discovery;

/// <summary>
/// Lê tramas Ethernet apanhadas na escuta passiva e tira o que interessa: quem é (MAC), que IP usa,
/// que nome anuncia. Funciona seja qual for a rede do equipamento — é assim que se descobre um IP desconhecido.
/// </summary>
public static class PacketParser
{
    public static IEnumerable<Observation> Parse(ReadOnlySpan<byte> frame, DateTime? when = null)
    {
        var list = new List<Observation>(1);
        var t = when ?? DateTime.Now;
        try { ParseInto(frame, t, list); } catch { /* pacote estranho: ignora */ }
        return list;
    }

    private static void ParseInto(ReadOnlySpan<byte> f, DateTime t, List<Observation> list)
    {
        if (f.Length < 14) return;
        var srcMacBytes = f.Slice(6, 6);
        if (Mac.IsBroadcastOrZero(srcMacBytes)) return;
        var srcMac = Mac.Format(srcMacBytes);
        int off = 12, vlan = 0;
        int type = (f[off] << 8) | f[off + 1];
        while (type is 0x8100 or 0x88A8 && f.Length >= off + 6)
        {
            vlan = ((f[off + 2] & 0x0F) << 8) | f[off + 3];
            off += 4;
            type = (f[off] << 8) | f[off + 1];
        }
        off += 2;
        var p = f[off..];

        if (type == 0x0806) ParseArp(p, srcMac, vlan, t, list);
        else if (type == 0x0800) ParseIpv4(p, srcMac, vlan, t, list);
        else if (type == 0x88CC) ParseLldp(p, srcMac, vlan, t, list);
    }

    private static void ParseArp(ReadOnlySpan<byte> p, string ethMac, int vlan, DateTime t, List<Observation> list)
    {
        if (p.Length < 28) return;
        if (p[4] != 6 || p[5] != 4) return; // Ethernet / IPv4
        int op = (p[6] << 8) | p[7];
        var senderMac = Mac.Format(p.Slice(8, 6));
        uint senderIp = Be32(p.Slice(14, 4));
        uint targetIp = Be32(p.Slice(24, 4));
        if (Mac.IsBroadcastOrZero(p.Slice(8, 6))) senderMac = ethMac;

        if (senderIp == 0)
        {
            // ARP probe: o equipamento vai começar a usar o IP "target" (verificação de IP duplicado)
            list.Add(new Observation { Ip = IPv4.ToText(targetIp), Mac = senderMac, Source = Seen.Arp, Vlan = vlan, When = t, Note = "probe" });
            return;
        }
        string? looksFor = null;
        if (op == 1 && targetIp != senderIp && targetIp != 0) looksFor = IPv4.ToText(targetIp);
        list.Add(new Observation { Ip = IPv4.ToText(senderIp), Mac = senderMac, Source = Seen.Arp, Vlan = vlan, When = t, LooksFor = looksFor });
    }

    private static void ParseIpv4(ReadOnlySpan<byte> p, string srcMac, int vlan, DateTime t, List<Observation> list)
    {
        if (p.Length < 20 || (p[0] >> 4) != 4) return;
        int ihl = (p[0] & 0x0F) * 4;
        int proto = p[9];
        uint src = Be32(p.Slice(12, 4));
        uint dst = Be32(p.Slice(16, 4));
        if (p.Length < ihl) return;
        var payload = p[ihl..];

        if (proto == 17 && payload.Length >= 8)
        {
            int sport = (payload[0] << 8) | payload[1];
            int dport = (payload[2] << 8) | payload[3];
            var udp = payload[8..];
            if (sport == 68 && dport == 67) { ParseDhcp(udp, srcMac, vlan, t, list, src); return; }
            if (sport == 5353 || dport == 5353)
            {
                var m = Mdns.ParseResponse(udp.ToArray());
                if (m is not null && src != 0)
                {
                    list.Add(new Observation { Ip = IPv4.ToText(src), Mac = srcMac, Source = Seen.Mdns, Vlan = vlan, When = t, Name = m.Name, Model = m.Model, Service = m.Services.FirstOrDefault() });
                    return;
                }
            }
            if (sport == 1900 || dport == 1900)
            {
                var s = Ssdp.Parse(Encoding.UTF8.GetString(udp));
                if (s is not null && src != 0)
                {
                    list.Add(new Observation { Ip = IPv4.ToText(src), Mac = srcMac, Source = Seen.Ssdp, Vlan = vlan, When = t, Name = s.Server, Url = s.Location });
                    return;
                }
            }
            if (sport == 3702)
            {
                var o = Onvif.Parse(Encoding.UTF8.GetString(udp));
                if (o is not null && src != 0)
                {
                    list.Add(new Observation { Ip = IPv4.ToText(src), Mac = srcMac, Source = Seen.Onvif, Vlan = vlan, When = t, Name = o.Name, Model = o.Hardware, Url = o.Url });
                    return;
                }
            }
        }

        if (src == 0 || !IPv4.IsUsableHost(src) || !IPv4.IsPrivate(src)) return;
        // pacotes encaminhados por um router trazem o MAC do router, não do equipamento: só confiamos se o destino for local/multicast
        list.Add(new Observation { Ip = IPv4.ToText(src), Mac = srcMac, Source = Seen.Traffic, Vlan = vlan, When = t });
    }

    private static void ParseDhcp(ReadOnlySpan<byte> p, string srcMac, int vlan, DateTime t, List<Observation> list, uint src)
    {
        if (p.Length < 240) return;
        if (p[0] != 1) return; // BOOTREQUEST
        var chaddr = Mac.Format(p.Slice(28, 6));
        uint ciaddr = Be32(p.Slice(12, 4));
        if (p[236] != 99 || p[237] != 130 || p[238] != 83 || p[239] != 99) return;
        string? host = null, vendor = null; uint requested = 0;
        int i = 240;
        while (i < p.Length)
        {
            int code = p[i++];
            if (code == 0) continue;
            if (code == 255 || i >= p.Length) break;
            int len = p[i++];
            if (i + len > p.Length) break;
            var v = p.Slice(i, len);
            if (code == 12) host = Encoding.ASCII.GetString(v).Trim('\0', ' ');
            else if (code == 60) vendor = Encoding.ASCII.GetString(v).Trim('\0', ' ');
            else if (code == 50 && len == 4) requested = Be32(v);
            i += len;
        }
        var ip = ciaddr != 0 ? ciaddr : src;
        list.Add(new Observation
        {
            Ip = ip != 0 ? IPv4.ToText(ip) : "",
            Mac = chaddr,
            Name = host,
            Model = vendor,
            Source = Seen.Dhcp,
            Vlan = vlan,
            When = t,
            Note = "dhcp",
            LooksFor = requested != 0 ? IPv4.ToText(requested) : null,
        });
    }

    /// <summary>LLDP: switches e muitos equipamentos profissionais anunciam nome, descrição e IP de gestão.</summary>
    private static void ParseLldp(ReadOnlySpan<byte> p, string srcMac, int vlan, DateTime t, List<Observation> list)
    {
        string? name = null, desc = null; uint mgmt = 0;
        int i = 0;
        while (i + 2 <= p.Length)
        {
            int type = p[i] >> 1;
            int len = ((p[i] & 1) << 8) | p[i + 1];
            i += 2;
            if (type == 0 || i + len > p.Length) break;
            var v = p.Slice(i, len);
            if (type == 5) name = Encoding.UTF8.GetString(v);
            else if (type == 6) desc = Encoding.UTF8.GetString(v);
            else if (type == 8 && len >= 6 && v[1] == 1 && v[0] >= 5) mgmt = Be32(v.Slice(2, 4));
            i += len;
        }
        if (name is null && mgmt == 0) return;
        list.Add(new Observation { Ip = mgmt != 0 ? IPv4.ToText(mgmt) : "", Mac = srcMac, Name = name, Model = desc, Source = Seen.Traffic, Vlan = vlan, When = t, Note = "lldp" });
    }

    internal static uint Be32(ReadOnlySpan<byte> b) => ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
}
