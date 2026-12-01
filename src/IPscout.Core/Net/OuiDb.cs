using System.IO.Compression;
using System.Text;

namespace IPscout.Core.Net;

public enum DeviceKind { Unknown, Camera, Audio, Video, Projector, Lighting, Network, Computer, Phone }

/// <summary>
/// Fabricante a partir do endereço MAC, com a lista pública do IEEE (oui.csv / mam.csv / oui36.csv).
/// A lista vem embutida na app (gerada no build) e pode ser atualizada nas Definições.
/// </summary>
public sealed class OuiDb
{
    private readonly Dictionary<ulong, string> _l = new();   // 24 bits
    private readonly Dictionary<ulong, string> _m = new();   // 28 bits
    private readonly Dictionary<ulong, string> _s = new();   // 36 bits

    public int Count => _l.Count + _m.Count + _s.Count;
    public static OuiDb Empty { get; } = new();

    /// <summary>Lê um ou mais CSV do IEEE (Registry,Assignment,Organization Name,Organization Address).</summary>
    public static OuiDb FromCsv(params string[] csvTexts)
    {
        var db = new OuiDb();
        foreach (var text in csvTexts) db.AddCsv(text);
        return db;
    }

    public static OuiDb FromGzip(Stream gz)
    {
        using var z = new GZipStream(gz, CompressionMode.Decompress);
        using var r = new StreamReader(z, Encoding.UTF8);
        return FromCsv(r.ReadToEnd());
    }

    public void AddCsv(string text)
    {
        using var r = new StringReader(text);
        string? line;
        while ((line = r.ReadLine()) is not null)
        {
            var f = SplitCsv(line);
            if (f.Count < 3) continue;
            var hex = f[1].Trim();
            if (hex.Length is not (6 or 7 or 9) || !ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var key)) continue;
            var name = Clean(f[2]);
            if (name.Length == 0) continue;
            (hex.Length == 6 ? _l : hex.Length == 7 ? _m : _s)[key] = name;
        }
    }

    public string? Lookup(string? mac)
    {
        var b = Mac.Parse(mac);
        if (b is null) return null;
        ulong v = 0;
        foreach (var x in b) v = (v << 8) | x;               // 48 bits
        if (_s.TryGetValue(v >> 12, out var s)) return s;
        if (_m.TryGetValue(v >> 20, out var m)) return m;
        if (_l.TryGetValue(v >> 24, out var l)) return l;
        return null;
    }

    private static List<string> SplitCsv(string line)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (q)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') q = false;
                else sb.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }

    private static readonly string[] Suffixes =
    {
        ", Inc.", ", Inc", " Inc.", " Inc", ", Ltd.", " Co.,Ltd.", " Co., Ltd.", " Co.,Ltd", " Co., Ltd", ", Ltd", " Ltd.", " Ltd",
        " Corporation", " Corp.", " Corp", " GmbH", " S.A.", " SA", " LLC", " Limited", " Pty", " B.V.", " AG", " AB", " Oy",
    };

    private static string Clean(string name)
    {
        var n = name.Trim().Trim('"').Trim();
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var s in Suffixes)
                if (n.EndsWith(s, StringComparison.OrdinalIgnoreCase) && n.Length > s.Length + 2) { n = n[..^s.Length].TrimEnd(' ', ','); changed = true; }
        }
        return n;
    }

    private static readonly (string key, DeviceKind kind)[] Hints =
    {
        ("blackmagic", DeviceKind.Video), ("newtek", DeviceKind.Video), ("vizrt", DeviceKind.Video), ("aja video", DeviceKind.Video),
        ("roland", DeviceKind.Video), ("datavideo", DeviceKind.Video), ("magewell", DeviceKind.Video), ("kiloview", DeviceKind.Video),
        ("ptzoptics", DeviceKind.Camera), ("birddog", DeviceKind.Camera), ("lumens", DeviceKind.Camera), ("aver ", DeviceKind.Camera),
        ("marshall", DeviceKind.Camera), ("canon", DeviceKind.Camera), ("jvc", DeviceKind.Camera), ("axis comm", DeviceKind.Camera),
        ("hikvision", DeviceKind.Camera), ("dahua", DeviceKind.Camera), ("gopro", DeviceKind.Camera), ("sony", DeviceKind.Camera),
        ("panasonic", DeviceKind.Camera), ("minrray", DeviceKind.Camera), ("telycam", DeviceKind.Camera),
        ("audinate", DeviceKind.Audio), ("yamaha", DeviceKind.Audio), ("allen", DeviceKind.Audio), ("shure", DeviceKind.Audio),
        ("sennheiser", DeviceKind.Audio), ("digico", DeviceKind.Audio), ("music tribe", DeviceKind.Audio), ("behringer", DeviceKind.Audio),
        ("midas", DeviceKind.Audio), ("soundcraft", DeviceKind.Audio), ("harman", DeviceKind.Audio), ("focusrite", DeviceKind.Audio),
        ("riedel", DeviceKind.Audio), ("clear-com", DeviceKind.Audio), ("d&b", DeviceKind.Audio), ("l-acoustics", DeviceKind.Audio),
        ("qsc", DeviceKind.Audio), ("biamp", DeviceKind.Audio), ("rme", DeviceKind.Audio), ("avid", DeviceKind.Audio),
        ("barco", DeviceKind.Projector), ("christie", DeviceKind.Projector), ("seiko epson", DeviceKind.Projector), ("epson", DeviceKind.Projector),
        ("nec display", DeviceKind.Projector), ("sharp nec", DeviceKind.Projector), ("optoma", DeviceKind.Projector), ("benq", DeviceKind.Projector),
        ("novastar", DeviceKind.Video), ("colorlight", DeviceKind.Video), ("brompton", DeviceKind.Video),
        ("ma lighting", DeviceKind.Lighting), ("chamsys", DeviceKind.Lighting), ("robe", DeviceKind.Lighting), ("martin pro", DeviceKind.Lighting),
        ("etc ", DeviceKind.Lighting), ("electronic theatre", DeviceKind.Lighting), ("avolites", DeviceKind.Lighting), ("enttec", DeviceKind.Lighting),
        ("ubiquiti", DeviceKind.Network), ("cisco", DeviceKind.Network), ("netgear", DeviceKind.Network), ("mikrotik", DeviceKind.Network),
        ("routerboard", DeviceKind.Network), ("tp-link", DeviceKind.Network), ("tp-link", DeviceKind.Network), ("zyxel", DeviceKind.Network),
        ("aruba", DeviceKind.Network), ("juniper", DeviceKind.Network), ("d-link", DeviceKind.Network), ("huawei", DeviceKind.Network),
        ("luminex", DeviceKind.Network), ("araknis", DeviceKind.Network), ("fortinet", DeviceKind.Network),
        ("apple", DeviceKind.Computer), ("intel", DeviceKind.Computer), ("dell", DeviceKind.Computer), ("hewlett", DeviceKind.Computer),
        ("lenovo", DeviceKind.Computer), ("realtek", DeviceKind.Computer), ("microsoft", DeviceKind.Computer), ("asustek", DeviceKind.Computer),
        ("micro-star", DeviceKind.Computer), ("giga-byte", DeviceKind.Computer), ("raspberry", DeviceKind.Computer), ("vmware", DeviceKind.Computer),
        ("samsung", DeviceKind.Phone), ("xiaomi", DeviceKind.Phone), ("oneplus", DeviceKind.Phone),
    };

    public static DeviceKind Guess(string? vendor, string? name = null)
    {
        var n = (name ?? "").ToLowerInvariant();
        if (n.Contains("ptz") || n.Contains("camera") || n.Contains("onvif") || n.Contains("cam")) return DeviceKind.Camera;
        if (n.Contains("atem") || n.Contains("ndi") || n.Contains("hyperdeck") || n.Contains("videohub")) return DeviceKind.Video;
        if (n.Contains("dante") || n.Contains("mixer") || n.Contains("ql") && n.Contains("yamaha")) return DeviceKind.Audio;
        if (n.Contains("projector") || n.Contains("projetor")) return DeviceKind.Projector;
        var v = (vendor ?? "").ToLowerInvariant();
        if (v.Length == 0) return DeviceKind.Unknown;
        foreach (var (key, kind) in Hints)
            if (v.Contains(key)) return kind;
        return DeviceKind.Unknown;
    }
}

public static class Mac
{
    public static byte[]? Parse(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return null;
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12) return null;
        var b = new byte[6];
        for (int i = 0; i < 6; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return b;
    }

    public static string Format(ReadOnlySpan<byte> b)
        => b.Length < 6 ? "" : $"{b[0]:X2}:{b[1]:X2}:{b[2]:X2}:{b[3]:X2}:{b[4]:X2}:{b[5]:X2}";

    public static string Normalize(string? mac) { var b = Parse(mac); return b is null ? "" : Format(b); }

    /// <summary>MAC "local"/aleatório (telemóveis, máquinas virtuais): o fabricante não é fiável.</summary>
    public static bool IsLocallyAdministered(string? mac) { var b = Parse(mac); return b is not null && (b[0] & 0x02) != 0; }

    public static bool IsBroadcastOrZero(ReadOnlySpan<byte> b)
    {
        bool allZero = true, allFF = true;
        for (int i = 0; i < 6 && i < b.Length; i++) { if (b[i] != 0) allZero = false; if (b[i] != 0xFF) allFF = false; }
        return allZero || allFF || (b.Length > 0 && (b[0] & 1) == 1);
    }
}
