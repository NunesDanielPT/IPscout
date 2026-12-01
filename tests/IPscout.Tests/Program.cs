using System.Text;
using IPscout.Core.Discovery;
using IPscout.Core.Net;
using IPscout.Core.Util;

// Testes da lógica do IPscout (correm em qualquer sistema: dotnet run --project tests/IPscout.Tests)
int fails = 0, passes = 0;
void Check(bool ok, string what)
{
    if (ok) passes++;
    else { fails++; Console.WriteLine("FALHOU: " + what); }
}
void Eq<T>(T a, T b, string what) => Check(EqualityComparer<T>.Default.Equals(a, b), $"{what}: esperado '{b}', obtido '{a}'");

// ---------- IPv4 ----------
Eq(IPv4.ToText(IPv4.Parse("192.168.10.240")), "192.168.10.240", "parse/format");
Check(!IPv4.TryParse("192.168.1.256", out _), "rejeita 256");
Check(!IPv4.TryParse("192.168.1", out _), "rejeita 3 octetos");
Check(IPv4.TryParseMask("/24", out var m24) && m24 == 0xFFFFFF00, "máscara /24");
Check(IPv4.TryParseMask("255.255.0.0", out var m16) && IPv4.PrefixFromMask(m16) == 16, "máscara 255.255.0.0");
Check(!IPv4.TryParseMask("255.0.255.0", out _), "máscara inválida");
Check(IPv4.IsPrivate(IPv4.Parse("172.20.1.1")) && !IPv4.IsPrivate(IPv4.Parse("192.100.1.7")), "privado vs público");
Check(Subnet.TryParse("192.168.7.120/24", out var s7) && s7.ToString() == "192.168.7.0/24", "subnet parse");
Check(s7.Contains(IPv4.Parse("192.168.7.1")) && !s7.Contains(IPv4.Parse("192.168.8.1")), "subnet contains");
Check(Subnet.TryParse("10.0.0.0/8", out var s8) && s8.Overlaps(Subnet.Of(IPv4.Parse("10.1.2.3"), 0xFFFFFF00)), "overlap");
Eq(s7.HostCount, 254L, "host count /24");

// ---------- AddressPicker ----------
var used = new HashSet<uint> { IPv4.Parse("192.168.10.250"), IPv4.Parse("192.168.10.249") };
Eq(IPv4.ToText(AddressPicker.Pick(Subnet.Of(IPv4.Parse("192.168.10.240"), 0xFFFFFF00), used)!.Value), "192.168.10.248", "escolhe IP livre");
Eq(IPv4.ToText(AddressPicker.Pick(Subnet.Of(IPv4.Parse("10.0.0.0"), 0xFFFF0000), new HashSet<uint>())!.Value), "10.0.0.250", "escolhe numa /16");
Check(AddressPicker.Pick(Subnet.Of(IPv4.Parse("192.168.1.1"), 0xFFFFFFFF), new HashSet<uint>()) is null, "/32 sem IPs");

// ---------- Netsh ----------
var dhcpCfg = new AdapterConfig { AdapterId = "x", Dhcp = true };
var add = Netsh.Add(12, dhcpCfg, "192.168.10.250", "255.255.255.0");
Eq(add.Count, 1, "DHCP sem lease -> 1 comando");
Eq(add[0], "interface ipv4 set address name=12 source=static address=192.168.10.250 mask=255.255.255.0 gateway=none", "DHCP -> fixo");
var leased = new AdapterConfig { Dhcp = true, Addresses = { new("192.168.1.33", "255.255.255.0") }, Gateways = { "192.168.1.1" } };
var add2 = Netsh.Add(5, leased, "192.168.10.250", "255.255.255.0");
Eq(add2.Count, 2, "DHCP com lease mantém o IP atual");
Check(add2[0].Contains("address=192.168.1.33") && add2[0].Contains("gateway=192.168.1.1"), "lease mantida com gateway");
var stat = new AdapterConfig { Dhcp = false, Addresses = { new("192.168.7.50", "255.255.255.0") } };
Eq(Netsh.Add(3, stat, "192.100.1.50", "255.255.255.0")[0], "interface ipv4 add address name=3 address=192.100.1.50 mask=255.255.255.0", "fixo -> add");
var restore = Netsh.Apply(3, new AdapterConfig { Dhcp = false, Addresses = { new("192.168.7.50", "255.255.255.0"), new("10.0.0.5", "255.0.0.0") }, Gateways = { "192.168.7.1" }, Dns = { "1.1.1.1", "8.8.8.8" } });
Check(restore[0].Contains("source=static address=192.168.7.50") && restore[0].Contains("gateway=192.168.7.1"), "restore 1º IP");
Check(restore[1].StartsWith("interface ipv4 add address name=3 address=10.0.0.5"), "restore 2º IP");
Check(restore.Any(c => c.Contains("set dnsservers") && c.Contains("1.1.1.1")) && restore.Any(c => c.Contains("add dnsservers") && c.Contains("8.8.8.8 index=2")), "restore DNS");
Check(restore.Last().EndsWith("forwarding=disabled"), "restore forwarding");
var restoreDhcp = Netsh.Apply(9, new AdapterConfig { Dhcp = true });
Check(restoreDhcp.Contains(Netsh.SetDhcp(9)) && restoreDhcp.Contains(Netsh.SetDnsDhcp(9)), "restore DHCP");

// ---------- AdapterConfig / RestoreStore ----------
var a1 = new AdapterConfig { AdapterId = "{ABC}", Dhcp = false, Addresses = { new("1.2.3.4", "255.255.255.0"), new("5.6.7.8", "255.255.255.0") } };
var a2 = a1.Clone(); a2.Addresses.Reverse();
Check(a1.SameAs(a2), "SameAs ignora ordem");
a2.Addresses.Add(new("9.9.9.9", "255.255.255.0"));
Check(!a1.SameAs(a2), "SameAs deteta IP extra");
var tmp = Path.Combine(Path.GetTempPath(), "ipscout-test-" + Guid.NewGuid());
var store = new RestoreStore(tmp);
Check(store.SaveIfMissing(a1), "guarda original");
Check(!store.SaveIfMissing(a2), "não substitui o original");
Eq(store.Get("{ABC}")!.Addresses.Count, 2, "lê o original");
Eq(store.All().Count, 1, "lista originais");
store.Remove("{ABC}");
Check(!store.Has("{ABC}"), "remove original");
var setPath = Path.Combine(tmp, "s.json");
var st = new AppSettings { Language = "en", WorkAdapterId = "{W}" };
st.Profiles.Add(new NetProfile { Name = "Auditório", Addresses = { new("192.168.10.250", "255.255.255.0") } });
st.Save(setPath);
var st2 = AppSettings.Load(setPath);
Check(st2.Language == "en" && st2.WorkAdapterId == "{W}" && st2.Profiles[0].Addresses[0].Address == "192.168.10.250", "settings round-trip");
Directory.Delete(tmp, true);

// ---------- OUI ----------
var oui = OuiDb.FromCsv(
    "Registry,Assignment,Organization Name,Organization Address\nMA-L,7C2E0D,Blackmagic Design,\"Rua, 1\"\nMA-L,001DC1,\"Audinate Pty Limited\",x\n",
    "MA-M,70B3D53,Exemplo 28 bits Inc.,x\nMA-S,70B3D53B9,BirdDog Australia,x\n");
Eq(oui.Lookup("7c-2e-0d-11-22-33"), "Blackmagic Design", "OUI 24 bits");
Eq(oui.Lookup("00:1D:C1:00:00:01"), "Audinate", "OUI limpa sufixo");
Eq(oui.Lookup("70:B3:D5:3B:90:01"), "BirdDog Australia", "OUI 36 bits");
Eq(oui.Lookup("70:B3:D5:31:00:01"), "Exemplo 28 bits", "OUI 28 bits");
Eq(OuiDb.Guess("Blackmagic Design"), DeviceKind.Video, "tipo Blackmagic");
Eq(OuiDb.Guess("Audinate"), DeviceKind.Audio, "tipo Dante");
Check(Mac.IsLocallyAdministered("02:00:00:00:00:01") && !Mac.IsLocallyAdministered("7C:2E:0D:00:00:01"), "MAC local");

// ---------- Pacotes ----------
byte[] Eth(string src, ushort type, byte[] payload, int vlan = 0)
{
    var ms = new MemoryStream();
    ms.Write(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF });
    ms.Write(Mac.Parse(src)!);
    if (vlan > 0) ms.Write(new byte[] { 0x81, 0x00, (byte)(vlan >> 8), (byte)vlan });
    ms.Write(new byte[] { (byte)(type >> 8), (byte)type });
    ms.Write(payload);
    return ms.ToArray();
}
byte[] Ip4(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
byte[] Arp(string mac, string sip, string tip, int op = 1)
{
    var ms = new MemoryStream();
    ms.Write(new byte[] { 0, 1, 8, 0, 6, 4, 0, (byte)op });
    ms.Write(Mac.Parse(mac)!); ms.Write(Ip4(IPv4.Parse(sip)));
    ms.Write(new byte[6]); ms.Write(Ip4(IPv4.Parse(tip)));
    return ms.ToArray();
}
byte[] Udp(string sip, string dip, int sport, int dport, byte[] data)
{
    var ms = new MemoryStream();
    int total = 20 + 8 + data.Length;
    ms.Write(new byte[] { 0x45, 0, (byte)(total >> 8), (byte)total, 0, 0, 0, 0, 64, 17, 0, 0 });
    ms.Write(Ip4(sip.Length == 0 ? 0 : IPv4.Parse(sip))); ms.Write(Ip4(IPv4.Parse(dip)));
    ms.Write(new byte[] { (byte)(sport >> 8), (byte)sport, (byte)(dport >> 8), (byte)dport, (byte)((8 + data.Length) >> 8), (byte)(8 + data.Length), 0, 0 });
    ms.Write(data);
    return ms.ToArray();
}

// ARP de uma PTZ noutra rede, à procura do gateway dela
var obs = PacketParser.Parse(Eth("00:11:22:33:44:55", 0x0806, Arp("00:11:22:33:44:55", "192.100.1.7", "192.100.1.1"), vlan: 20)).ToList();
Eq(obs.Count, 1, "ARP -> 1 observação");
Eq(obs[0].Ip, "192.100.1.7", "ARP IP");
Eq(obs[0].Mac, "00:11:22:33:44:55", "ARP MAC");
Eq(obs[0].LooksFor, "192.100.1.1", "ARP procura gateway");
Eq(obs[0].Vlan, 20, "VLAN");
// ARP probe (equipamento a arrancar)
var probe = PacketParser.Parse(Eth("7C:2E:0D:00:00:01", 0x0806, Arp("7C:2E:0D:00:00:01", "0.0.0.0", "192.168.10.240"))).Single();
Eq(probe.Ip, "192.168.10.240", "ARP probe -> IP que vai usar");

// DHCP discover sem IP
var dhcp = new byte[300];
dhcp[0] = 1; dhcp[1] = 1; dhcp[2] = 6;
Mac.Parse("AA:BB:CC:00:00:01")!.CopyTo(dhcp, 28);
dhcp[236] = 99; dhcp[237] = 130; dhcp[238] = 83; dhcp[239] = 99;
var host = Encoding.ASCII.GetBytes("PTZ-CAM1");
int k = 240;
dhcp[k++] = 53; dhcp[k++] = 1; dhcp[k++] = 1;
dhcp[k++] = 12; dhcp[k++] = (byte)host.Length; host.CopyTo(dhcp, k); k += host.Length;
dhcp[k++] = 255;
var d1 = PacketParser.Parse(Eth("AA:BB:CC:00:00:01", 0x0800, Udp("", "255.255.255.255", 68, 67, dhcp))).Single();
Check(d1.Source == Seen.Dhcp && d1.Ip == "" && d1.Name == "PTZ-CAM1" && d1.Mac == "AA:BB:CC:00:00:01", "DHCP discover");

// tráfego normal / tráfego da internet ignorado
Eq(PacketParser.Parse(Eth("00:11:22:33:44:66", 0x0800, Udp("192.168.7.120", "192.168.7.255", 5000, 5000, new byte[4]))).Single().Ip, "192.168.7.120", "tráfego IP");
Eq(PacketParser.Parse(Eth("00:11:22:33:44:66", 0x0800, Udp("8.8.8.8", "192.168.7.5", 53, 5000, new byte[4]))).Count(), 0, "ignora IP público");
Eq(PacketParser.Parse(new byte[5]).Count(), 0, "trama curta");

// mDNS: resposta de uma ATEM
byte[] Name(params string[] labels)
{
    var ms = new MemoryStream();
    foreach (var l in labels) { var b = Encoding.UTF8.GetBytes(l); ms.WriteByte((byte)b.Length); ms.Write(b); }
    ms.WriteByte(0);
    return ms.ToArray();
}
byte[] Rr(byte[] name, int type, byte[] rdata)
{
    var ms = new MemoryStream();
    ms.Write(name); ms.Write(new byte[] { 0, (byte)type, 0x80, 1, 0, 0, 0, 120, (byte)(rdata.Length >> 8), (byte)rdata.Length }); ms.Write(rdata);
    return ms.ToArray();
}
var txt = new MemoryStream();
var kv = Encoding.UTF8.GetBytes("model=ATEM Mini Pro"); txt.WriteByte((byte)kv.Length); txt.Write(kv);
var mdnsMsg = new MemoryStream();
mdnsMsg.Write(new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 3, 0, 0, 0, 0 });
mdnsMsg.Write(Rr(Name("_blackmagic", "_tcp", "local"), 12, Name("ATEM Mini Pro", "_blackmagic", "_tcp", "local")));
mdnsMsg.Write(Rr(Name("ATEM Mini Pro", "_blackmagic", "_tcp", "local"), 16, txt.ToArray()));
mdnsMsg.Write(Rr(Name("atem", "local"), 1, Ip4(IPv4.Parse("192.168.10.240"))));
var md = Mdns.ParseResponse(mdnsMsg.ToArray())!;
Eq(md.Name, "ATEM Mini Pro", "mDNS nome");
Eq(md.Model, "ATEM Mini Pro", "mDNS modelo (TXT)");
Check(md.Services.Contains("Blackmagic"), "mDNS serviço");
Eq(md.Addresses[0].Ip, "192.168.10.240", "mDNS A");
var mdObs = PacketParser.Parse(Eth("7C:2E:0D:00:00:02", 0x0800, Udp("192.168.10.240", "224.0.0.251", 5353, 5353, mdnsMsg.ToArray()))).Single();
Check(mdObs.Source == Seen.Mdns && mdObs.Name == "ATEM Mini Pro", "mDNS no pacote");
var q = Mdns.BuildQuery(Mdns.AvServices);
Eq(q[5], (byte)Mdns.AvServices.Length, "mDNS query count");

// ONVIF / SSDP
var onvifXml = "<s:Envelope><s:Body><d:ProbeMatches><d:ProbeMatch><d:Scopes>onvif://www.onvif.org/type/video_encoder onvif://www.onvif.org/name/PTZ%20Palco onvif://www.onvif.org/hardware/SRG-X400</d:Scopes><d:XAddrs>http://192.168.0.100/onvif/device_service http://[fe80::1]/x</d:XAddrs></d:ProbeMatch></d:ProbeMatches></s:Body></s:Envelope>";
var ov = Onvif.Parse(onvifXml)!;
Check(ov.Name == "PTZ Palco" && ov.Hardware == "SRG-X400" && ov.Url == "http://192.168.0.100/onvif/device_service", "ONVIF parse");
Check(Onvif.BuildProbe().Contains("NetworkVideoTransmitter"), "ONVIF probe");
var ss = Ssdp.Parse("HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nLOCATION: http://192.168.1.50:80/desc.xml\r\nSERVER: Linux/4.9 UPnP/1.0 Panasonic-AW/1.0\r\nST: upnp:rootdevice\r\n\r\n")!;
Check(ss.Server == "Panasonic-AW/1.0" && ss.Location == "http://192.168.1.50:80/desc.xml", $"SSDP parse ({ss.Server})");

// ---------- DeviceTable ----------
var table = new DeviceTable { Oui = oui };
table.OwnMacs.Add("11:11:11:11:11:11");
int added = 0;
table.Added += _ => added++;
table.Merge(new Observation { Ip = "192.168.10.240", Source = Seen.Onvif, Name = "Câmara" });
table.Merge(new Observation { Ip = "192.168.10.240", Mac = "7c:2e:0d:00:00:01", Source = Seen.Arp });
Eq(table.Devices.Count, 1, "junta IP + MAC");
Eq(table.Devices[0].Vendor, "Blackmagic Design", "fabricante pelo MAC");
Check(table.Devices[0].Seen.HasFlag(Seen.Onvif) && table.Devices[0].Seen.HasFlag(Seen.Arp), "origens somadas");
table.Merge(new Observation { Mac = "AA:BB:CC:00:00:01", Source = Seen.Dhcp, Name = "PTZ-CAM1" });
table.Merge(new Observation { Ip = "192.168.0.10", Mac = "AA:BB:CC:00:00:01", Source = Seen.Arp });
Eq(table.Devices.Count, 2, "DHCP depois com IP = mesmo equipamento");
Eq(table.Devices[1].Ip, "192.168.0.10", "DHCP ganhou IP");
Check(table.Merge(new Observation { Ip = "192.168.0.99", Mac = "11:11:11:11:11:11", Source = Seen.Arp }) is null, "ignora o próprio PC");
Check(table.Merge(new Observation { Ip = "224.0.0.251", Source = Seen.Traffic }) is null, "ignora multicast");
Eq(added, 2, "evento Added");
table.UpdateReachable(new[] { Subnet.Of(IPv4.Parse("192.168.10.250"), 0xFFFFFF00) });
Check(table.Devices[0].Reachable && !table.Devices[1].Reachable, "alcançável");
Eq(table.SubnetsSeen().Count, 2, "redes vistas");

// ---------- Textos ----------
var missEn = Loc.MissingInEnglish().ToList();
var missPt = Loc.MissingInPortuguese().ToList();
Check(missEn.Count == 0, "faltam traduções EN: " + string.Join(", ", missEn));
Check(missPt.Count == 0, "faltam textos PT: " + string.Join(", ", missPt));
Check(ChangeLog.Entries.All(e => e.Pt.Length == e.En.Length), "novidades PT/EN alinhadas");

Console.WriteLine($"{passes} ok, {fails} falharam");
return fails == 0 ? 0 : 1;
