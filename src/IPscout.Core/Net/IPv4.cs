using System.Net;
using System.Net.Sockets;

namespace IPscout.Core.Net;

/// <summary>Contas simples com endereços IPv4 (guardados como uint, ordem "humana": 192.168.1.10 = 0xC0A8010A).</summary>
public static class IPv4
{
    public static bool TryParse(string? text, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split('.');
        if (parts.Length != 4) return false;
        foreach (var p in parts)
        {
            if (p.Length == 0 || p.Length > 3 || !p.All(char.IsDigit)) return false;
            var n = int.Parse(p);
            if (n > 255) return false;
            value = (value << 8) | (uint)n;
        }
        return true;
    }

    public static uint Parse(string text)
        => TryParse(text, out var v) ? v : throw new FormatException($"IP inválido: {text}");

    public static string ToText(uint v) => $"{v >> 24}.{(v >> 16) & 255}.{(v >> 8) & 255}.{v & 255}";

    public static uint FromAddress(IPAddress a)
    {
        if (a.AddressFamily != AddressFamily.InterNetwork) throw new ArgumentException("Não é IPv4");
        var b = a.GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }

    public static IPAddress ToAddress(uint v) => new(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });

    public static uint MaskFromPrefix(int prefix)
        => prefix <= 0 ? 0u : prefix >= 32 ? 0xFFFFFFFFu : 0xFFFFFFFFu << (32 - prefix);

    public static int PrefixFromMask(uint mask)
    {
        int n = 0;
        while (n < 32 && (mask & (0x80000000u >> n)) != 0) n++;
        return n;
    }

    public static bool IsValidMask(uint mask) => MaskFromPrefix(PrefixFromMask(mask)) == mask;

    /// <summary>Aceita "255.255.255.0", "/24" ou "24".</summary>
    public static bool TryParseMask(string? text, out uint mask)
    {
        mask = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().TrimStart('/');
        if (int.TryParse(t, out var prefix) && !t.Contains('.'))
        {
            if (prefix < 1 || prefix > 32) return false;
            mask = MaskFromPrefix(prefix);
            return true;
        }
        return TryParse(t, out mask) && mask != 0 && IsValidMask(mask);
    }

    public static bool IsPrivate(uint ip)
        => (ip >> 24) == 10
        || (ip >> 20) == (172u << 4 | 1)       // 172.16.0.0/12
        || (ip >> 16) == (192u << 8 | 168)     // 192.168.0.0/16
        || (ip >> 16) == (169u << 8 | 254);    // link-local

    public static bool IsLinkLocal(uint ip) => (ip >> 16) == (169u << 8 | 254);
    public static bool IsLoopback(uint ip) => (ip >> 24) == 127;
    public static bool IsMulticast(uint ip) => (ip >> 28) == 0xE;
    public static bool IsUsableHost(uint ip) => ip != 0 && ip != 0xFFFFFFFF && !IsLoopback(ip) && !IsMulticast(ip) && (ip >> 24) < 224;
}

/// <summary>Uma sub-rede (rede + máscara).</summary>
public readonly record struct Subnet(uint Network, uint Mask)
{
    public static Subnet Of(uint ip, uint mask) => new(ip & mask, mask);
    public int Prefix => IPv4.PrefixFromMask(Mask);
    public uint Broadcast => Network | ~Mask;
    public bool Contains(uint ip) => (ip & Mask) == Network;
    public bool Overlaps(Subnet o) { var m = Mask & o.Mask; return (Network & m) == (o.Network & m); }
    public uint FirstHost => Prefix >= 31 ? Network : Network + 1;
    public uint LastHost => Prefix >= 31 ? Broadcast : Broadcast - 1;
    public long HostCount => Prefix >= 31 ? (1L << (32 - Prefix)) : (1L << (32 - Prefix)) - 2;

    public IEnumerable<uint> Hosts()
    {
        for (ulong i = FirstHost; i <= LastHost; i++) yield return (uint)i;
    }

    public override string ToString() => $"{IPv4.ToText(Network)}/{Prefix}";

    public static bool TryParse(string? text, out Subnet subnet)
    {
        subnet = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split('/', ' ');
        parts = parts.Where(p => p.Length > 0).ToArray();
        if (parts.Length != 2 || !IPv4.TryParse(parts[0], out var ip) || !IPv4.TryParseMask(parts[1], out var mask)) return false;
        subnet = Of(ip, mask);
        return true;
    }
}
