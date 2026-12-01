namespace IPscout.Core.Net;

/// <summary>
/// Constrói os argumentos do netsh.exe. As placas são indicadas pelo índice (evita problemas com nomes
/// com espaços ou acentos). A execução fica na app Windows; aqui só se monta o texto (testável).
/// </summary>
public static class Netsh
{
    public static string SetDhcp(int ifIndex) => $"interface ipv4 set address name={ifIndex} source=dhcp";
    public static string SetDnsDhcp(int ifIndex) => $"interface ipv4 set dnsservers name={ifIndex} source=dhcp";

    public static string SetStatic(int ifIndex, string ip, string mask, string? gateway = null)
        => $"interface ipv4 set address name={ifIndex} source=static address={ip} mask={mask}"
           + (string.IsNullOrWhiteSpace(gateway) ? " gateway=none" : $" gateway={gateway} gwmetric=0");

    public static string AddAddress(int ifIndex, string ip, string mask)
        => $"interface ipv4 add address name={ifIndex} address={ip} mask={mask}";

    public static string DeleteAddress(int ifIndex, string ip)
        => $"interface ipv4 delete address name={ifIndex} address={ip}";

    public static string SetDnsStatic(int ifIndex, string dns)
        => $"interface ipv4 set dnsservers name={ifIndex} source=static address={dns} register=primary validate=no";

    public static string AddDns(int ifIndex, string dns, int index)
        => $"interface ipv4 add dnsservers name={ifIndex} address={dns} index={index} validate=no";

    public static string SetForwarding(int ifIndex, bool on)
        => $"interface ipv4 set interface interface={ifIndex} forwarding={(on ? "enabled" : "disabled")}";

    /// <summary>Comandos para pôr a placa exatamente na configuração indicada.</summary>
    public static List<string> Apply(int ifIndex, AdapterConfig target)
    {
        var cmds = new List<string>();
        if (target.Dhcp || target.Addresses.Count == 0)
        {
            cmds.Add(SetDhcp(ifIndex));
        }
        else
        {
            var first = target.Addresses[0];
            cmds.Add(SetStatic(ifIndex, first.Address, first.Mask, target.Gateways.FirstOrDefault()));
            foreach (var a in target.Addresses.Skip(1))
                cmds.Add(AddAddress(ifIndex, a.Address, a.Mask));
        }
        if (target.Dns.Count == 0)
            cmds.Add(SetDnsDhcp(ifIndex));
        else
        {
            cmds.Add(SetDnsStatic(ifIndex, target.Dns[0]));
            for (int i = 1; i < target.Dns.Count; i++) cmds.Add(AddDns(ifIndex, target.Dns[i], i + 1));
        }
        cmds.Add(SetForwarding(ifIndex, target.Forwarding));
        return cmds;
    }

    /// <summary>
    /// Comandos para acrescentar um IP. Se a placa está em DHCP passa a IP fixo com este IP
    /// (no Windows não dá para ter IPs extra em DHCP).
    /// </summary>
    public static List<string> Add(int ifIndex, AdapterConfig current, string ip, string mask)
    {
        if (current.Dhcp || current.Addresses.Count == 0)
        {
            // Em DHCP com endereço atribuído (não 169.254): mantém esse endereço como fixo para não cortar a ligação atual.
            var lease = current.Dhcp ? current.Addresses.FirstOrDefault(a => IPv4.TryParse(a.Address, out var v) && !IPv4.IsLinkLocal(v)) : null;
            if (lease is not null && lease.Address != ip)
                return new() { SetStatic(ifIndex, lease.Address, lease.Mask, current.Gateways.FirstOrDefault()), AddAddress(ifIndex, ip, mask) };
            return new() { SetStatic(ifIndex, ip, mask) };
        }
        return new() { AddAddress(ifIndex, ip, mask) };
    }
}
