using System.Text.Json;
using System.Text.Json.Serialization;
using IPscout.Core.Net;

namespace IPscout.Core.Util;

public enum ExitRestore { Ask, Always, Never }

/// <summary>Rede onde se procura no "modo caça" (IPs de fábrica comuns).</summary>
public sealed class HuntSubnet
{
    public string Cidr { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

/// <summary>Perfil de um evento/local: as redes que o PC deve ter na placa de trabalho.</summary>
public sealed class NetProfile
{
    public string Name { get; set; } = "";
    public List<IpEntry> Addresses { get; set; } = new();
    public bool Forwarding { get; set; }
    public DateTime Saved { get; set; } = DateTime.Now;
    public override string ToString() => Name;
}

/// <summary>Definições da máquina em %AppData%\IPscout\settings.json.</summary>
public sealed class AppSettings
{
    public string Language { get; set; } = "pt";
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool ShowTutorialOnStartup { get; set; } = true;
    public ExitRestore RestoreOnExit { get; set; } = ExitRestore.Ask;

    /// <summary>Id (GUID) da placa de trabalho escolhida.</summary>
    public string WorkAdapterId { get; set; } = "";
    /// <summary>Placas que a app nunca altera (ex.: a da internet).</summary>
    public List<string> ProtectedAdapterIds { get; set; } = new();
    /// <summary>Marcar automaticamente como protegida a placa que tem a internet (gateway).</summary>
    public bool AutoProtectInternet { get; set; } = true;

    public bool PassiveListen { get; set; } = true;
    public bool ActiveProbes { get; set; } = true;
    public int ScanTimeoutMs { get; set; } = 800;
    public int ScanParallel { get; set; } = 64;
    /// <summary>Último octeto preferido para o IP do PC numa rede nova (ex.: 250 → 192.168.10.250).</summary>
    public int PreferredHostOctet { get; set; } = 250;

    public List<HuntSubnet> HuntSubnets { get; set; } = DefaultHunt();
    public List<NetProfile> Profiles { get; set; } = new();
    public string LastSeenVersion { get; set; } = "";

    public static List<HuntSubnet> DefaultHunt() => new()
    {
        new() { Cidr = "192.168.0.0/24", Label = "Panasonic PTZ (.10) · genérico" },
        new() { Cidr = "192.168.1.0/24", Label = "Genérico / routers" },
        new() { Cidr = "192.168.10.0/24", Label = "Blackmagic ATEM (.240)" },
        new() { Cidr = "192.168.100.0/24", Label = "PTZOptics e PTZ genéricas (.88)" },
        new() { Cidr = "192.168.2.0/24", Label = "Genérico" },
        new() { Cidr = "192.168.88.0/24", Label = "MikroTik (.1)" },
        new() { Cidr = "10.0.0.0/24", Label = "Genérico" },
        new() { Cidr = "10.10.10.0/24", Label = "Genérico" },
    };

    [JsonIgnore]
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IPscout");
    [JsonIgnore]
    public static string FilePath => Path.Combine(Folder, "settings.json");

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
                if (s is not null)
                {
                    if (s.HuntSubnets.Count == 0) s.HuntSubnets = DefaultHunt();
                    s.ScanParallel = Math.Clamp(s.ScanParallel, 4, 254);
                    s.ScanTimeoutMs = Math.Clamp(s.ScanTimeoutMs, 200, 5000);
                    s.PreferredHostOctet = Math.Clamp(s.PreferredHostOctet, 2, 253);
                    return s;
                }
            }
        }
        catch { /* definições corrompidas: usa as de origem */ }
        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        path ??= FilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }
}

/// <summary>
/// Configuração original das placas que a app alterou. Fica gravada em disco ANTES da primeira alteração,
/// por isso mesmo que a app (ou o PC) feche a meio, dá para repor tudo na próxima vez.
/// </summary>
public sealed class RestoreStore
{
    private readonly string _folder;
    public RestoreStore(string? folder = null) => _folder = folder ?? Path.Combine(AppSettings.Folder, "original");

    private string FileFor(string adapterId)
        => Path.Combine(_folder, string.Concat(adapterId.Where(c => char.IsLetterOrDigit(c) || c == '-')) + ".json");

    public bool Has(string adapterId) => File.Exists(FileFor(adapterId));

    /// <summary>Guarda o original só se ainda não houver um (o primeiro é o verdadeiro original).</summary>
    public bool SaveIfMissing(AdapterConfig original)
    {
        if (Has(original.AdapterId)) return false;
        Directory.CreateDirectory(_folder);
        var copy = original.Clone();
        copy.SavedAt = DateTime.Now;
        File.WriteAllText(FileFor(original.AdapterId), copy.ToJson());
        return true;
    }

    public AdapterConfig? Get(string adapterId)
        => Has(adapterId) ? AdapterConfig.FromJson(File.ReadAllText(FileFor(adapterId))) : null;

    public void Remove(string adapterId)
    {
        try { File.Delete(FileFor(adapterId)); } catch { }
    }

    public List<AdapterConfig> All()
    {
        if (!Directory.Exists(_folder)) return new();
        return Directory.GetFiles(_folder, "*.json")
            .Select(f => { try { return AdapterConfig.FromJson(File.ReadAllText(f)); } catch { return null; } })
            .Where(c => c is not null).Cast<AdapterConfig>().ToList();
    }
}
