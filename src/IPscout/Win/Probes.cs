using System.Net;
using System.Net.Sockets;
using System.Text;
using IPscout.Core.Discovery;
using IPscout.Core.Net;

namespace IPscout.Win;

/// <summary>
/// Pergunta à rede "quem está aí?" (ONVIF, UPnP/SSDP, mDNS/Bonjour). Envia por cada IP da placa de trabalho.
/// </summary>
public static class Probes
{
    public static async Task Run(IEnumerable<string> localIps, Action<Observation> found, int listenMs, CancellationToken ct)
    {
        var tasks = new List<Task>();
        foreach (var ip in localIps.Distinct())
        {
            if (!IPAddress.TryParse(ip, out var local)) continue;
            tasks.Add(Send(local, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 3702), Encoding.UTF8.GetBytes(Onvif.BuildProbe()), listenMs, found, ParseOnvif, ct));
            tasks.Add(Send(local, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900), Encoding.ASCII.GetBytes(Ssdp.Search), listenMs, found, ParseSsdp, ct));
            tasks.Add(Send(local, new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353), Mdns.BuildQuery(Mdns.AvServices), listenMs, found, ParseMdns, ct));
        }
        tasks.Add(ListenMdns(localIps, listenMs, found, ct));
        try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }
    }

    private static IEnumerable<Observation> ParseOnvif(IPEndPoint from, byte[] data)
    {
        var o = Onvif.Parse(Encoding.UTF8.GetString(data));
        if (o is not null) yield return new Observation { Ip = from.Address.ToString(), Name = o.Name, Model = o.Hardware, Url = o.Url, Source = Seen.Onvif, Service = "ONVIF" };
    }

    private static IEnumerable<Observation> ParseSsdp(IPEndPoint from, byte[] data)
    {
        var s = Ssdp.Parse(Encoding.UTF8.GetString(data));
        if (s is not null) yield return new Observation { Ip = from.Address.ToString(), Name = s.Server, Url = s.Location, Source = Seen.Ssdp };
    }

    private static IEnumerable<Observation> ParseMdns(IPEndPoint from, byte[] data)
    {
        var m = Mdns.ParseResponse(data);
        if (m is null) yield break;
        yield return new Observation { Ip = from.Address.ToString(), Name = m.Name, Model = m.Model, Source = Seen.Mdns, Service = m.Services.FirstOrDefault() };
        foreach (var s in m.Services.Skip(1))
            yield return new Observation { Ip = from.Address.ToString(), Source = Seen.Mdns, Service = s };
    }

    private static async Task Send(IPAddress local, IPEndPoint target, byte[] payload, int listenMs, Action<Observation> found,
        Func<IPEndPoint, byte[], IEnumerable<Observation>> parse, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            udp.Client.Bind(new IPEndPoint(local, 0));
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 4);
            await udp.SendAsync(payload, payload.Length, target);
            await Task.Delay(300, ct);
            await udp.SendAsync(payload, payload.Length, target); // UDP perde-se: envia duas vezes
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { App.Log($"PROBE {target}", ex); return; }
        await Receive(udp, listenMs, found, parse, ct);
    }

    private static async Task Receive(UdpClient udp, int listenMs, Action<Observation> found, Func<IPEndPoint, byte[], IEnumerable<Observation>> parse, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(listenMs);
        while (!cts.IsCancellationRequested)
        {
            try
            {
                var r = await udp.ReceiveAsync(cts.Token);
                foreach (var o in parse(r.RemoteEndPoint, r.Buffer)) found(o);
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { }
            catch (Exception ex) { App.Log("PROBE RX", ex); }
        }
    }

    /// <summary>Ouve as respostas mDNS enviadas para o grupo multicast (muitos equipamentos não respondem diretamente).</summary>
    private static async Task ListenMdns(IEnumerable<string> localIps, int listenMs, Action<Observation> found, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            udp.ExclusiveAddressUse = false;
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));
            foreach (var ip in localIps.Distinct())
                if (IPAddress.TryParse(ip, out var local))
                    try { udp.JoinMulticastGroup(IPAddress.Parse("224.0.0.251"), local); } catch { }
        }
        catch (Exception ex) { App.Log("MDNS LISTEN", ex); return; }
        await Receive(udp, listenMs, found, ParseMdns, ct);
    }
}
