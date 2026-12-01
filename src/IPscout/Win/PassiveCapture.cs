using System.IO;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using IPscout.Core.Discovery;
using SharpPcap;
using SharpPcap.LibPcap;

namespace IPscout.Win;

/// <summary>
/// Escuta passiva com o Npcap: apanha ARP, DHCP, mDNS, LLDP… de todos os equipamentos no cabo,
/// seja qual for a rede deles. É a forma mais fiável de descobrir um IP desconhecido.
/// </summary>
public sealed class PassiveCapture : IDisposable
{
    // Só o tráfego "de anúncio" (leve), para não carregar o PC com streams de vídeo/áudio.
    private const string Filter =
        "arp or ether proto 0x88cc or icmp or (tcp[tcpflags] & tcp-syn != 0) or " +
        "(udp and (port 67 or port 68 or port 5353 or port 1900 or port 3702 or port 319 or port 320 or port 9910 " +
        "or port 5960 or port 52381 or port 137 or port 138 or port 8700 or port 4440 or dst host 255.255.255.255))";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    private LibPcapLiveDevice? _dev;
    private readonly ConcurrentDictionary<string, DateTime> _recent = new();

    public event Action<Observation>? Observed;
    public bool Running => _dev is not null;
    public long Packets { get; private set; }

    public static string NpcapFolder => Path.Combine(Environment.SystemDirectory, "Npcap");

    public static bool NpcapInstalled
        => File.Exists(Path.Combine(NpcapFolder, "wpcap.dll")) || File.Exists(Path.Combine(Environment.SystemDirectory, "wpcap.dll"));

    /// <summary>Começa a escutar na placa indicada. Devolve null se correu bem, senão a mensagem de erro.</summary>
    public string? Start(string adapterId)
    {
        Stop();
        if (!NpcapInstalled) return "npcap";
        try
        {
            if (Directory.Exists(NpcapFolder)) SetDllDirectory(NpcapFolder);
            var dev = CaptureDeviceList.New().OfType<LibPcapLiveDevice>()
                .FirstOrDefault(d => d.Name.Contains(adapterId, StringComparison.OrdinalIgnoreCase));
            if (dev is null) return "nodevice";
            dev.OnPacketArrival += OnPacket;
            dev.Open(new DeviceConfiguration { Mode = DeviceModes.Promiscuous, ReadTimeout = 500, Snaplen = 2048 });
            try { dev.Filter = Filter; } catch (Exception ex) { App.Log("PCAP FILTER", ex); }
            dev.StartCapture();
            _dev = dev;
            return null;
        }
        catch (Exception ex)
        {
            App.Log("PCAP", ex);
            Stop();
            return ex.Message;
        }
    }

    private void OnPacket(object sender, PacketCapture e)
    {
        try
        {
            Packets++;
            var raw = e.GetPacket();
            if (raw.LinkLayerType != PacketDotNet.LinkLayers.Ethernet) return;
            foreach (var o in PacketParser.Parse(raw.Data))
            {
                // o mesmo equipamento manda dezenas de pacotes: no máximo 1 aviso por segundo por tipo
                var key = $"{o.Mac}|{o.Ip}|{o.Source}|{o.Name}";
                var now = DateTime.Now;
                if (_recent.TryGetValue(key, out var last) && (now - last).TotalSeconds < 1.5) continue;
                _recent[key] = now;
                if (_recent.Count > 5000) _recent.Clear();
                Observed?.Invoke(o);
            }
        }
        catch (Exception ex) { App.Log("PCAP RX", ex); }
    }

    public void Stop()
    {
        var dev = _dev;
        _dev = null;
        if (dev is null) return;
        try { dev.OnPacketArrival -= OnPacket; dev.StopCapture(); } catch { }
        try { dev.Close(); } catch { }
    }

    public void Dispose() => Stop();
}
