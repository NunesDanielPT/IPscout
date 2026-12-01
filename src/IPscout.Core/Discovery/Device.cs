using System.ComponentModel;
using System.Runtime.CompilerServices;
using IPscout.Core.Net;

namespace IPscout.Core.Discovery;

[Flags]
public enum Seen
{
    None = 0,
    Arp = 1,          // pacote ARP apanhado na escuta
    Traffic = 2,      // outro tráfego IP apanhado na escuta
    Dhcp = 4,         // pedido DHCP (equipamento sem IP fixo)
    Mdns = 8,         // Bonjour / mDNS (NDI, Dante, Blackmagic…)
    Onvif = 16,       // câmaras ONVIF
    Ssdp = 32,        // UPnP / SSDP
    Scan = 64,        // varrimento ARP ativo
    ArpTable = 128,   // tabela ARP do Windows
    Ping = 256,
}

/// <summary>Uma coisa que se viu na rede (um pacote, uma resposta).</summary>
public sealed record Observation
{
    public string Ip { get; init; } = "";
    public string Mac { get; init; } = "";
    public string? Name { get; init; }
    public string? Model { get; init; }
    public string? Url { get; init; }
    public string? Note { get; init; }
    public string? Service { get; init; }
    public int Vlan { get; init; }
    /// <summary>IP que o equipamento procura (ex.: o gateway dele) — ajuda a adivinhar a rede.</summary>
    public string? LooksFor { get; init; }
    public Seen Source { get; init; }
    public DateTime When { get; init; } = DateTime.Now;
}

public sealed class Device : INotifyPropertyChanged
{
    private string _ip = "", _mac = "", _vendor = "", _name = "", _model = "", _url = "", _note = "", _looksFor = "";
    private Seen _seen;
    private DateTime _first = DateTime.Now, _last = DateTime.Now;
    private bool _reachable;
    private DeviceKind _kind;
    private int _vlan;
    private readonly SortedSet<string> _services = new();

    public string Ip { get => _ip; set => SetMany(ref _ip, value, nameof(Ip), nameof(SubnetText), nameof(IpSort)); }
    public string Mac { get => _mac; set => Set(ref _mac, value); }
    public string Vendor { get => _vendor; set => Set(ref _vendor, value); }
    public string Name { get => _name; set => SetMany(ref _name, value, nameof(Name), nameof(DisplayName)); }
    public string Model { get => _model; set => SetMany(ref _model, value, nameof(Model), nameof(DisplayName)); }
    public string Url { get => _url; set => Set(ref _url, value); }
    public string Note { get => _note; set => Set(ref _note, value); }
    public string LooksFor { get => _looksFor; set => Set(ref _looksFor, value); }
    public int Vlan { get => _vlan; set => Set(ref _vlan, value); }
    public Seen Seen { get => _seen; set => SetMany(ref _seen, value, nameof(Seen), nameof(SeenText)); }
    public DateTime FirstSeen { get => _first; set => Set(ref _first, value); }
    public DateTime LastSeen { get => _last; set => SetMany(ref _last, value, nameof(LastSeen), nameof(LastSeenText)); }
    /// <summary>O PC tem um IP na mesma rede (dá para comunicar já).</summary>
    public bool Reachable { get => _reachable; set => Set(ref _reachable, value); }
    public DeviceKind Kind { get => _kind; set => Set(ref _kind, value); }
    public IReadOnlyCollection<string> Services => _services;

    public string DisplayName => string.Join(" · ", new[] { Name, Model }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
    public bool HasIp => IPv4.TryParse(Ip, out var v) && v != 0;
    public uint IpSort => IPv4.TryParse(Ip, out var v) ? v : uint.MaxValue;
    public string SubnetText => IPv4.TryParse(Ip, out var v) && v != 0 ? Subnet.Of(v, 0xFFFFFF00).ToString() : "";

    public string SeenText
    {
        get
        {
            var parts = new List<string>();
            foreach (Seen f in Enum.GetValues(typeof(Seen)))
                if (f != Seen.None && _seen.HasFlag(f)) parts.Add(f switch
                {
                    Seen.Arp => "ARP", Seen.Traffic => "IP", Seen.Dhcp => "DHCP", Seen.Mdns => "mDNS", Seen.Onvif => "ONVIF",
                    Seen.Ssdp => "UPnP", Seen.Scan => "Scan", Seen.ArpTable => "ARP*", Seen.Ping => "Ping", _ => f.ToString(),
                });
            return string.Join(" ", parts);
        }
    }

    public string LastSeenText
    {
        get
        {
            var s = (DateTime.Now - _last).TotalSeconds;
            return s < 5 ? IPscout.Core.Util.Loc.T("dev.now") : s < 60 ? $"{(int)s}s" : s < 3600 ? $"{(int)(s / 60)}m" : _last.ToString("HH:mm");
        }
    }

    public void Touch() => OnChanged(nameof(LastSeenText));

    public bool AddService(string s)
    {
        if (!_services.Add(s)) return false;
        OnChanged(nameof(Services));
        return true;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnChanged(name);
    }

    private void SetMany<T>(ref T field, T value, params string[] names)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        foreach (var n in names) OnChanged(n);
    }
}
