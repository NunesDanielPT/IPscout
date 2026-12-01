using System.Text.Json;
using System.Text.Json.Serialization;

namespace IPscout.Core.Net;

/// <summary>Um IP com máscara configurado numa placa.</summary>
public sealed record IpEntry(string Address, string Mask)
{
    [JsonIgnore] public uint Ip => IPv4.Parse(Address);
    [JsonIgnore] public uint MaskValue => IPv4.Parse(Mask);
    [JsonIgnore] public Subnet Subnet => Subnet.Of(Ip, MaskValue);
    public override string ToString() => $"{Address}/{IPv4.PrefixFromMask(MaskValue)}";
}

/// <summary>
/// Configuração IPv4 de uma placa (o que está configurado, não só o que está ativo).
/// É isto que se guarda antes de mexer e se repõe no "Restaurar".
/// </summary>
public sealed class AdapterConfig
{
    public string AdapterId { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Dhcp { get; set; } = true;
    public List<IpEntry> Addresses { get; set; } = new();
    public List<string> Gateways { get; set; } = new();
    /// <summary>DNS fixos. Vazio = DNS automático (DHCP).</summary>
    public List<string> Dns { get; set; } = new();
    public bool Forwarding { get; set; }
    public DateTime SavedAt { get; set; } = DateTime.Now;

    public AdapterConfig Clone() => new()
    {
        AdapterId = AdapterId, Name = Name, Dhcp = Dhcp, Addresses = Addresses.ToList(),
        Gateways = Gateways.ToList(), Dns = Dns.ToList(), Forwarding = Forwarding, SavedAt = SavedAt,
    };

    /// <summary>Iguais para efeitos de "está como estava?" (ignora a ordem dos IPs extra).</summary>
    public bool SameAs(AdapterConfig o)
    {
        if (Dhcp != o.Dhcp || Forwarding != o.Forwarding) return false;
        if (!Dhcp)
        {
            if (!Addresses.Select(a => a.ToString()).OrderBy(x => x).SequenceEqual(o.Addresses.Select(a => a.ToString()).OrderBy(x => x))) return false;
            if (!Gateways.SequenceEqual(o.Gateways)) return false;
        }
        return Dns.SequenceEqual(o.Dns);
    }

    public string Describe()
    {
        var mode = Dhcp ? "DHCP" : string.Join(", ", Addresses.Select(a => a.ToString()));
        if (!Dhcp && Gateways.Count > 0) mode += $" · gw {string.Join(", ", Gateways)}";
        if (Dns.Count > 0) mode += $" · DNS {string.Join(", ", Dns)}";
        if (Forwarding) mode += " · forwarding";
        return mode;
    }

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static AdapterConfig? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<AdapterConfig>(json, Json); } catch { return null; }
    }
}

/// <summary>Escolhe um IP livre numa sub-rede para o PC.</summary>
public static class AddressPicker
{
    /// <summary>Preferência: .250 para baixo até .200, depois o resto de cima para baixo (evita .1 e .254, normalmente gateways).</summary>
    public static uint? Pick(Subnet subnet, ISet<uint> used, int preferredLastOctet = 250)
    {
        if (subnet.HostCount < 2) return null;
        bool Free(uint ip) => subnet.Contains(ip) && ip != subnet.Network && ip != subnet.Broadcast && !used.Contains(ip);

        if (subnet.Prefix >= 24 || subnet.Prefix < 8)
        {
            // /24 ou mais pequena: escolhe no último octeto
            var baseNet = subnet.Network & 0xFFFFFF00;
            for (int o = preferredLastOctet; o >= 200; o--) { var ip = baseNet | (uint)o; if (Free(ip)) return ip; }
        }
        else
        {
            // rede maior (ex.: /16): fica no mesmo "bloco" .x.250 da primeira /24
            var baseNet = subnet.Network;
            for (int o = preferredLastOctet; o >= 200; o--) { var ip = baseNet | (uint)o; if (Free(ip)) return ip; }
        }
        for (uint ip = subnet.LastHost; ip >= subnet.FirstHost && ip > 0; ip--)
        {
            if ((ip & 255) == 254 || (ip & 255) == 1) continue;
            if (Free(ip)) return ip;
            if (subnet.LastHost - ip > 4096) break;
        }
        return null;
    }
}
