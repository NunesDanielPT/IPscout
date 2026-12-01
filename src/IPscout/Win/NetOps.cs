using IPscout.Core.Discovery;
using IPscout.Core.Net;
using IPscout.Core.Util;

namespace IPscout.Win;

/// <summary>
/// Todas as alterações à rede passam por aqui. Regra de ouro: antes da primeira alteração a uma placa,
/// a configuração original fica gravada em disco — o "Restaurar" repõe-na exatamente.
/// </summary>
public sealed class NetOps
{
    private readonly RestoreStore _store;
    private readonly Action<string> _log;

    public NetOps(RestoreStore store, Action<string> log) { _store = store; _log = log; }

    public RestoreStore Store => _store;

    public sealed record Result(bool Ok, string Message);

    private Result RunAll(IEnumerable<string> cmds)
    {
        foreach (var c in cmds)
        {
            _log("netsh " + c);
            var r = WinNet.Run(c);
            if (!r.Ok)
            {
                _log($"  ✗ ({r.Code}) {r.Output}");
                return new(false, string.IsNullOrWhiteSpace(r.Output) ? $"netsh: {r.Code}" : r.Output);
            }
        }
        return new(true, "");
    }

    private void Protect(AdapterInfo a)
    {
        if (_store.SaveIfMissing(a.Config))
            _log(Loc.F("log.savedOriginal", a.Name, a.Config.Describe()));
    }

    /// <summary>Se a placa voltou a estar como no original, deixa de haver nada para restaurar.</summary>
    public void Tidy(string adapterId)
    {
        var orig = _store.Get(adapterId);
        var now = WinNet.Get(adapterId);
        if (orig is not null && now is not null && orig.SameAs(now.Config)) _store.Remove(adapterId);
    }

    public bool HasChanges => _store.All().Count > 0;

    public async Task<Result> AddAddress(AdapterInfo a, string ip, string mask)
    {
        Protect(a);
        var r = await Task.Run(() => RunAll(Netsh.Add(a.IfIndex, a.Config, ip, mask)));
        if (!r.Ok) return r;
        if (a.Up)
        {
            var dups = await WinNet.WaitForAddresses(a.Id, new[] { ip });
            if (dups.Contains(ip))
            {
                _log(Loc.F("log.duplicate", ip));
                await RemoveAddress(WinNet.Get(a.Id) ?? a, ip);
                return new(false, Loc.F("err.duplicate", ip));
            }
        }
        _log(Loc.F("log.added", ip, mask, a.Name));
        return new(true, "");
    }

    public async Task<Result> RemoveAddress(AdapterInfo a, string ip)
    {
        Protect(a);
        var cfg = a.Config;
        Result r;
        if (!cfg.Dhcp && cfg.Addresses.Count <= 1)
        {
            // era o último IP fixo: volta ao original (ou DHCP)
            var orig = _store.Get(a.Id) ?? new AdapterConfig { Dhcp = true };
            r = await Task.Run(() => RunAll(Netsh.Apply(a.IfIndex, orig)));
        }
        else r = await Task.Run(() => RunAll(new[] { Netsh.DeleteAddress(a.IfIndex, ip) }));
        if (r.Ok) _log(Loc.F("log.removed", ip, a.Name));
        Tidy(a.Id);
        return r;
    }

    public async Task<Result> SetForwarding(AdapterInfo a, bool on)
    {
        Protect(a);
        var r = await Task.Run(() => RunAll(new[] { Netsh.SetForwarding(a.IfIndex, on) }));
        if (r.Ok) _log(Loc.T(on ? "log.fwdOn" : "log.fwdOff"));
        Tidy(a.Id);
        return r;
    }

    public async Task<Result> ApplyProfile(AdapterInfo a, NetProfile p)
    {
        if (p.Addresses.Count == 0) return new(false, Loc.T("err.emptyProfile"));
        Protect(a);
        var target = new AdapterConfig
        {
            Dhcp = false,
            Addresses = p.Addresses.ToList(),
            Gateways = new(),
            Dns = a.Config.Dns.ToList(),
            Forwarding = p.Forwarding,
        };
        var r = await Task.Run(() => RunAll(Netsh.Apply(a.IfIndex, target)));
        if (r.Ok) _log(Loc.F("log.profile", p.Name, a.Name));
        return r;
    }

    public async Task<Result> Restore(string adapterId)
    {
        var orig = _store.Get(adapterId);
        if (orig is null) return new(true, "");
        var a = WinNet.Get(adapterId);
        if (a is null) return new(false, Loc.F("err.adapterGone", orig.Name));
        _log(Loc.F("log.restoring", a.Name, orig.Describe()));
        var r = await Task.Run(() => RunAll(Netsh.Apply(a.IfIndex, orig)));
        if (r.Ok) { _store.Remove(adapterId); _log(Loc.F("log.restored", a.Name)); }
        return r;
    }

    public async Task<Result> RestoreAll()
    {
        Result last = new(true, "");
        foreach (var c in _store.All())
        {
            var r = await Restore(c.AdapterId);
            if (!r.Ok) last = r;
        }
        return last;
    }

    /// <summary>
    /// Modo caça: põe temporariamente um IP em cada rede de fábrica comum, faz varrimento ARP em todas
    /// e no fim deixa a placa exatamente como estava antes.
    /// </summary>
    public async Task<Result> Hunt(AdapterInfo a, IEnumerable<(Subnet Subnet, string Label)> subnets, IEnumerable<AdapterInfo> all,
        AppSettings s, Action<Observation> found, IProgress<(string Text, double Value)> progress, CancellationToken ct)
    {
        if (!a.Up) return new(false, Loc.T("err.noLink"));
        var before = a.Config.Clone();
        // redes que já existem noutras placas ou nesta ficam de fora (para não estragar a internet)
        var taken = all.SelectMany(x => x.Subnets.Select(sn => (x, sn))).ToList();
        var plan = new List<(Subnet Subnet, string Label, string Ip)>();
        foreach (var (sn, label) in subnets)
        {
            var clash = taken.FirstOrDefault(t => t.sn.Overlaps(sn));
            if (clash.x is not null)
            {
                if (clash.x.Id == a.Id) continue; // já está ligado: o varrimento normal trata disso
                _log(Loc.F("log.huntSkip", sn, clash.x.Name));
                continue;
            }
            var ip = AddressPicker.Pick(sn, new HashSet<uint>(), s.PreferredHostOctet);
            if (ip is null) continue;
            plan.Add((sn, label, IPv4.ToText(ip.Value)));
        }
        if (plan.Count == 0) return new(false, Loc.T("err.huntNothing"));

        Protect(a);
        try
        {
            progress.Report((Loc.T("hunt.adding"), 0));
            var cfg = before.Clone();
            var cmds = new List<string>();
            foreach (var p in plan)
            {
                var mask = IPv4.ToText(p.Subnet.Mask);
                cmds.AddRange(Netsh.Add(a.IfIndex, cfg, p.Ip, mask));
                if (cfg.Dhcp || cfg.Addresses.Count == 0)
                {
                    // depois do primeiro comando a placa passa a IP fixo
                    var lease = cfg.Dhcp ? cfg.Addresses.FirstOrDefault(x => !IPv4.IsLinkLocal(x.Ip)) : null;
                    cfg = new AdapterConfig { Dhcp = false, Gateways = cfg.Gateways.ToList() };
                    if (lease is not null && lease.Address != p.Ip) cfg.Addresses.Add(lease);
                }
                cfg.Addresses.Add(new IpEntry(p.Ip, mask));
            }
            var r = await Task.Run(() => RunAll(cmds), ct);
            if (!r.Ok) return r;
            await WinNet.WaitForAddresses(a.Id, plan.Select(p => p.Ip), 5000);

            int i = 0;
            foreach (var p in plan)
            {
                ct.ThrowIfCancellationRequested();
                var label = $"{p.Subnet} · {p.Label}";
                var baseValue = (double)i / plan.Count;
                var prog = new Progress<double>(v => progress.Report((label, baseValue + v / plan.Count)));
                await Arp.Scan(p.Subnet, IPv4.Parse(p.Ip), s.ScanParallel, found, prog, ct);
                i++;
            }
            progress.Report((Loc.T("hunt.cleaning"), 1));
            return new(true, "");
        }
        catch (OperationCanceledException) { return new(false, Loc.T("err.cancelled")); }
        finally
        {
            // volta sempre ao que estava antes do modo caça
            await Task.Run(() => RunAll(Netsh.Apply(a.IfIndex, before)));
            Tidy(a.Id);
        }
    }
}
