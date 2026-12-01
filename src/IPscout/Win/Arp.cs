using System.Runtime.InteropServices;
using IPscout.Core.Discovery;
using IPscout.Core.Net;

namespace IPscout.Win;

/// <summary>Varrimento ARP (SendARP) e tabela ARP do Windows. ARP responde mesmo quando o equipamento bloqueia o ping.</summary>
public static class Arp
{
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] macAddr, ref uint physAddrLen);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetIpNetTable(IntPtr pIpNetTable, ref int pdwSize, bool bOrder);

    /// <summary>uint "humano" -> formato de rede usado pela API (in_addr).</summary>
    private static uint ToNet(uint v) => BitConverter.ToUInt32(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }, 0);

    public static string? Resolve(uint ip, uint srcIp = 0)
    {
        var mac = new byte[6];
        uint len = 6;
        int r = SendARP(ToNet(ip), srcIp == 0 ? 0 : ToNet(srcIp), mac, ref len);
        if (r != 0 || len < 6) return null;
        if (Mac.IsBroadcastOrZero(mac)) return null;
        return Mac.Format(mac);
    }

    /// <summary>Pergunta "quem tem este IP?" a todos os IPs da sub-rede, em paralelo.</summary>
    public static async Task Scan(Subnet subnet, uint srcIp, int parallel, Action<Observation> found, IProgress<double>? progress, CancellationToken ct)
    {
        var hosts = subnet.Hosts().Where(h => h != srcIp).ToList();
        if (hosts.Count == 0) return;
        int done = 0;
        await Parallel.ForEachAsync(hosts, new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct }, (ip, token) =>
        {
            var mac = Resolve(ip, srcIp);
            if (mac is not null) found(new Observation { Ip = IPv4.ToText(ip), Mac = mac, Source = Seen.Scan });
            var d = Interlocked.Increment(ref done);
            if (d % 8 == 0 || d == hosts.Count) progress?.Report((double)d / hosts.Count);
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>Entradas da tabela ARP do Windows (equipamentos com quem o PC falou recentemente).</summary>
    public static List<(int IfIndex, string Ip, string Mac)> Table()
    {
        var res = new List<(int, string, string)>();
        int size = 0;
        GetIpNetTable(IntPtr.Zero, ref size, false);
        if (size <= 0) return res;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetIpNetTable(buf, ref size, false) != 0) return res;
            int n = Marshal.ReadInt32(buf);
            const int rowSize = 24;
            for (int i = 0; i < n; i++)
            {
                var row = buf + 4 + i * rowSize;
                int ifIndex = Marshal.ReadInt32(row, 0);
                int macLen = Marshal.ReadInt32(row, 4);
                var mac = new byte[6];
                for (int j = 0; j < 6; j++) mac[j] = Marshal.ReadByte(row, 8 + j);
                uint addr = (uint)Marshal.ReadInt32(row, 16);
                int type = Marshal.ReadInt32(row, 20);
                if (type == 2 || macLen != 6 || Mac.IsBroadcastOrZero(mac)) continue; // inválida / multicast
                var b = BitConverter.GetBytes(addr);
                var ip = $"{b[0]}.{b[1]}.{b[2]}.{b[3]}";
                res.Add((ifIndex, ip, Mac.Format(mac)));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return res;
    }
}
