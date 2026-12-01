using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace IPscout.Core.Discovery;

/// <summary>mDNS / Bonjour (NDI, Dante, Blackmagic, impressoras, Macs…).</summary>
public static class Mdns
{
    public sealed record Result(string? Name, string? Model, List<string> Services, List<(string Host, string Ip)> Addresses);

    /// <summary>Tipos de serviço comuns em audiovisuais que perguntamos diretamente.</summary>
    public static readonly string[] AvServices =
    {
        "_services._dns-sd._udp.local", "_ndi._tcp.local", "_netaudio-arc._udp.local", "_netaudio-cmc._udp.local",
        "_blackmagic._tcp.local", "_bmd_streaming._tcp.local", "_http._tcp.local", "_osc._udp.local", "_rtsp._tcp.local",
        "_visca._udp.local", "_onvif._tcp.local", "_aes67._udp.local", "_ravenna._udp.local", "_ssh._tcp.local",
    };

    private static readonly Dictionary<string, string> ServiceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["_ndi._tcp"] = "NDI", ["_netaudio-arc._udp"] = "Dante", ["_netaudio-cmc._udp"] = "Dante", ["_netaudio-dbc._udp"] = "Dante",
        ["_blackmagic._tcp"] = "Blackmagic", ["_bmd_streaming._tcp"] = "Blackmagic", ["_http._tcp"] = "Web", ["_osc._udp"] = "OSC",
        ["_rtsp._tcp"] = "RTSP", ["_visca._udp"] = "VISCA", ["_onvif._tcp"] = "ONVIF", ["_aes67._udp"] = "AES67",
        ["_ravenna._udp"] = "Ravenna", ["_ssh._tcp"] = "SSH", ["_airplay._tcp"] = "AirPlay", ["_ipp._tcp"] = "Impressora",
        ["_printer._tcp"] = "Impressora", ["_smb._tcp"] = "Partilha", ["_companion-satellite._tcp"] = "Companion",
    };

    public static string? FriendlyService(string serviceType)
    {
        var st = serviceType.TrimEnd('.');
        if (st.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) st = st[..^6];
        return ServiceNames.TryGetValue(st, out var n) ? n : null;
    }

    /// <summary>Pergunta (QU = resposta unicast pedida) por vários tipos de serviço.</summary>
    public static byte[] BuildQuery(IEnumerable<string> names)
    {
        var ms = new MemoryStream();
        var qs = names.ToList();
        ms.Write(new byte[] { 0, 0, 0, 0, 0, (byte)qs.Count, 0, 0, 0, 0, 0, 0 });
        foreach (var n in qs)
        {
            foreach (var label in n.TrimEnd('.').Split('.'))
            {
                var b = Encoding.UTF8.GetBytes(label);
                ms.WriteByte((byte)b.Length);
                ms.Write(b);
            }
            ms.WriteByte(0);
            ms.Write(new byte[] { 0, 12, 0x80, 1 }); // PTR, classe IN com bit QU
        }
        return ms.ToArray();
    }

    public static Result? ParseResponse(byte[] m)
    {
        if (m.Length < 12) return null;
        int flags = (m[2] << 8) | m[3];
        if ((flags & 0x8000) == 0) return null; // só respostas
        int qd = (m[4] << 8) | m[5], an = (m[6] << 8) | m[7], ns = (m[8] << 8) | m[9], ar = (m[10] << 8) | m[11];
        int i = 12;
        for (int q = 0; q < qd; q++) { ReadName(m, ref i); i += 4; }
        string? instance = null, model = null, host = null;
        var services = new List<string>();
        var addrs = new List<(string, string)>();
        int total = an + ns + ar;
        for (int r = 0; r < total && i < m.Length; r++)
        {
            var name = ReadName(m, ref i);
            if (i + 10 > m.Length) break;
            int type = (m[i] << 8) | m[i + 1];
            int len = (m[i + 8] << 8) | m[i + 9];
            i += 10;
            int start = i;
            if (start + len > m.Length) break;
            switch (type)
            {
                case 12: // PTR: serviço -> instância
                {
                    int j = start;
                    var target = ReadName(m, ref j);
                    var svc = FriendlyService(name);
                    if (svc is not null && !services.Contains(svc)) services.Add(svc);
                    if (!name.StartsWith("_services.", StringComparison.OrdinalIgnoreCase))
                    {
                        var inst = FirstLabel(target);
                        if (inst is not null && (instance is null || svc is "NDI" or "Blackmagic" or "Dante")) instance = inst;
                    }
                    break;
                }
                case 33: // SRV
                {
                    int j = start + 6;
                    host ??= ReadName(m, ref j);
                    var svc = FriendlyService(string.Join('.', name.Split('.').Skip(1)));
                    if (svc is not null && !services.Contains(svc)) services.Add(svc);
                    instance ??= FirstLabel(name);
                    break;
                }
                case 1 when len == 4: // A
                    addrs.Add((name, $"{m[start]}.{m[start + 1]}.{m[start + 2]}.{m[start + 3]}"));
                    host ??= name;
                    break;
                case 16: // TXT
                {
                    int j = start;
                    while (j < start + len)
                    {
                        int l = m[j++];
                        if (j + l > start + len) break;
                        var kv = Encoding.UTF8.GetString(m, j, l);
                        j += l;
                        var eq = kv.IndexOf('=');
                        if (eq <= 0) continue;
                        var k = kv[..eq].ToLowerInvariant();
                        if (k is "model" or "md" or "mf" or "product" or "ty" or "model_name") model ??= kv[(eq + 1)..];
                    }
                    break;
                }
            }
            i = start + len;
        }
        var displayHost = host is null ? null : host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? host[..^6] : host;
        var nameOut = instance ?? displayHost;
        if (nameOut is null && services.Count == 0 && addrs.Count == 0) return null;
        return new Result(nameOut, model, services, addrs);
    }

    private static string? FirstLabel(string fqdn)
    {
        // "BMD ATEM Mini._blackmagic._tcp.local" -> "BMD ATEM Mini" (o nome pode ter pontos; corta no primeiro "._")
        var k = fqdn.IndexOf("._", StringComparison.Ordinal);
        var s = k > 0 ? fqdn[..k] : fqdn.Split('.')[0];
        return s.Length == 0 || s.StartsWith('_') ? null : s;
    }

    private static string ReadName(byte[] m, ref int i)
    {
        var labels = new List<string>();
        int pos = i, jumps = 0;
        bool jumped = false;
        while (pos < m.Length)
        {
            int len = m[pos];
            if (len == 0) { pos++; break; }
            if ((len & 0xC0) == 0xC0)
            {
                if (pos + 1 >= m.Length) break;
                int ptr = ((len & 0x3F) << 8) | m[pos + 1];
                if (!jumped) i = pos + 2;
                jumped = true;
                pos = ptr;
                if (++jumps > 20) break;
                continue;
            }
            pos++;
            if (pos + len > m.Length) break;
            labels.Add(Encoding.UTF8.GetString(m, pos, len));
            pos += len;
        }
        if (!jumped) i = pos;
        return string.Join('.', labels);
    }
}

/// <summary>UPnP / SSDP.</summary>
public static class Ssdp
{
    public sealed record Result(string? Server, string? Location, string? Usn);

    public const string Search =
        "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: ssdp:all\r\n\r\n";

    public static Result? Parse(string text)
    {
        if (!(text.StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase) || text.StartsWith("NOTIFY", StringComparison.OrdinalIgnoreCase))) return null;
        string? H(string name)
        {
            var m = Regex.Match(text, $@"^{name}:\s*(.*?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            return m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : null;
        }
        var server = H("SERVER");
        // "Linux/3.x UPnP/1.0 Sony-PTZ/1.0" -> tira a parte genérica
        if (server is not null)
        {
            var parts = server.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !p.StartsWith("UPnP/", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(p, @"^(Linux|Windows|Microsoft-Windows|POSIX|Darwin)[/\d.,-]*", RegexOptions.IgnoreCase)).ToArray();
            if (parts.Length > 0) server = string.Join(' ', parts);
        }
        return new Result(server, H("LOCATION"), H("USN"));
    }
}

/// <summary>ONVIF WS-Discovery (câmaras IP e PTZ).</summary>
public static class Onvif
{
    public sealed record Result(string? Name, string? Hardware, string? Url);

    public static string BuildProbe() =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
        "<e:Envelope xmlns:e=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:w=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" " +
        "xmlns:d=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\" xmlns:dn=\"http://www.onvif.org/ver10/network/wsdl\">" +
        "<e:Header><w:MessageID>uuid:" + Guid.NewGuid() + "</w:MessageID><w:To e:mustUnderstand=\"true\">urn:schemas-xmlsoap-org:ws:2005:04:discovery</w:To>" +
        "<w:Action e:mustUnderstand=\"true\">http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</w:Action></e:Header>" +
        "<e:Body><d:Probe><d:Types>dn:NetworkVideoTransmitter</d:Types></d:Probe></e:Body></e:Envelope>";

    public static Result? Parse(string xml)
    {
        if (!xml.Contains("ProbeMatch", StringComparison.OrdinalIgnoreCase) && !xml.Contains("Hello", StringComparison.OrdinalIgnoreCase)) return null;
        var scopes = Tag(xml, "Scopes") ?? "";
        string? Scope(string key)
        {
            var m = Regex.Match(scopes, $@"onvif://www\.onvif\.org/{key}/(\S+)", RegexOptions.IgnoreCase);
            return m.Success ? WebUtility.UrlDecode(m.Groups[1].Value).Trim() : null;
        }
        var addrs = Tag(xml, "XAddrs");
        var url = addrs?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var name = Scope("name");
        var hw = Scope("hardware");
        if (name is null && hw is null && url is null) return null;
        return new Result(name, hw, url);
    }

    private static string? Tag(string xml, string local)
    {
        var m = Regex.Match(xml, $@"<(?:\w+:)?{local}[^>]*>(.*?)</(?:\w+:)?{local}>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }
}
