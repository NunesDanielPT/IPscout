using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IPscout.Core.Discovery;
using IPscout.Core.Net;
using IPscout.Dialogs;
using IPscout.Win;

namespace IPscout;

/// <summary>Dados fictícios para o modo de demonstração e para as capturas de ecrã automáticas.</summary>
internal static class DemoData
{
    public static List<AdapterInfo> Adapters() => new()
    {
        new AdapterInfo
        {
            Id = "{DEMO-WORK}", Name = "Ethernet 2", Description = "Realtek USB GbE Family Controller", Mac = "00:E0:4C:68:01:22",
            Up = true, SpeedBps = 1_000_000_000, IfIndex = 12,
            Config = new AdapterConfig
            {
                AdapterId = "{DEMO-WORK}", Name = "Ethernet 2", Dhcp = false,
                Addresses = { new("192.168.7.50", "255.255.255.0"), new("192.100.1.50", "255.255.255.0") },
            },
            Active = { (new IpEntry("192.168.7.50", "255.255.255.0"), false, false), (new IpEntry("192.100.1.50", "255.255.255.0"), false, false) },
        },
        new AdapterInfo
        {
            Id = "{DEMO-WIFI}", Name = "Wi-Fi", Description = "Intel(R) Wi-Fi 6 AX201", Mac = "A4:C3:F0:11:22:33",
            Up = true, SpeedBps = 866_000_000, IfIndex = 7, Wireless = true,
            Config = new AdapterConfig { AdapterId = "{DEMO-WIFI}", Name = "Wi-Fi", Dhcp = true, Addresses = { new("192.168.1.33", "255.255.255.0") }, Gateways = { "192.168.1.1" } },
            Active = { (new IpEntry("192.168.1.33", "255.255.255.0"), false, false) },
        },
        new AdapterInfo
        {
            Id = "{DEMO-ETH}", Name = "Ethernet", Description = "Intel(R) Ethernet Connection I219-V", Mac = "D8:BB:C1:00:11:22",
            Up = false, IfIndex = 5, Config = new AdapterConfig { AdapterId = "{DEMO-ETH}", Name = "Ethernet", Dhcp = true },
        },
    };

    public static IEnumerable<Observation> Devices()
    {
        var now = DateTime.Now;
        yield return new Observation { Ip = "192.168.7.120", Mac = "00:A0:DE:12:34:56", Name = "Yamaha QL5", Model = "QL5", Service = "Dante", Source = Seen.Mdns, When = now.AddSeconds(-3) };
        yield return new Observation { Ip = "192.168.7.120", Mac = "00:A0:DE:12:34:56", Source = Seen.Arp, When = now.AddSeconds(-3) };
        yield return new Observation { Ip = "192.168.7.1", Mac = "A0:40:A0:5E:10:01", Name = "GS308E", Source = Seen.Scan, When = now.AddSeconds(-40) };
        yield return new Observation { Ip = "192.168.7.80", Mac = "64:EB:8C:22:10:9A", Name = "EB-PU2010B", Source = Seen.Ssdp, When = now.AddSeconds(-12) };
        yield return new Observation { Ip = "192.100.1.7", Mac = "00:1D:BA:55:AA:07", Name = "PTZ Palco", Model = "SRG-X400", Source = Seen.Onvif, Service = "ONVIF", When = now.AddSeconds(-1) };
        yield return new Observation { Ip = "192.100.1.8", Mac = "00:1D:BA:55:AA:08", Name = "PTZ Plateia", Model = "SRG-X400", Source = Seen.Onvif, Service = "ONVIF", When = now.AddSeconds(-1) };
        yield return new Observation { Ip = "192.168.10.240", Mac = "7C:2E:0D:0A:1B:2C", Name = "ATEM Mini Extreme ISO", Service = "Blackmagic", Source = Seen.Mdns, When = now.AddSeconds(-5) };
        yield return new Observation { Ip = "192.168.10.240", Mac = "7C:2E:0D:0A:1B:2C", Source = Seen.Arp, LooksFor = "192.168.10.1", When = now.AddSeconds(-5) };
        yield return new Observation { Ip = "192.168.0.10", Mac = "08:00:23:C1:7A:10", Name = "AW-UE100", Source = Seen.Arp, LooksFor = "192.168.0.1", When = now.AddSeconds(-8) };
        yield return new Observation { Mac = "D4:20:B0:00:12:7F", Name = "BirdDog-P200", Model = "udhcp 1.31", Source = Seen.Dhcp, Note = "dhcp", When = now.AddSeconds(-2) };
        yield return new Observation { Ip = "169.254.12.44", Mac = "00:1D:C1:0B:44:21", Name = "Y001-Yamaha-Tio1608", Service = "Dante", Source = Seen.Mdns, When = now.AddSeconds(-20) };
    }

    private static readonly Dictionary<string, string> Vendors = new()
    {
        ["00:A0:DE"] = "Yamaha", ["A0:40:A0"] = "NETGEAR", ["64:EB:8C"] = "Seiko Epson", ["00:1D:BA"] = "Sony", ["7C:2E:0D"] = "Blackmagic Design",
        ["08:00:23"] = "Panasonic", ["D4:20:B0"] = "BirdDog", ["00:1D:C1"] = "Audinate",
    };

    public static void Fill(MainWindow w)
    {
        // fabricantes fictícios (o build de demonstração pode não ter a lista do IEEE)
        var csv = "Registry,Assignment,Organization Name,Organization Address\n" + string.Join("\n", Vendors.Select(v => $"MA-L,{v.Key.Replace(":", "")},{v.Value},x"));
        w.Table.Oui = OuiDb.FromCsv(csv);
        w.SetAdapters(Adapters());
        foreach (var o in Devices()) w.Merge(o);
        w.DemoRefresh();
        w.DemoLog("netsh interface ipv4 add address name=12 address=192.100.1.50 mask=255.255.255.0");
        w.DemoLog("192.100.1.50 / 255.255.255.0 → Ethernet 2");
        w.DemoBanner(true);
        w.ShowStatus("IPscout");
    }
}

/// <summary>Gera capturas de ecrã das janelas (corre no build: IPscout.exe --screenshots pasta).</summary>
internal static class Screenshots
{
    public static async Task Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var lang = IPscout.Core.Util.Loc.Language;
        string N(string name) => Path.Combine(outDir, $"{lang}-{name}.png");

        var w = new MainWindow { Width = 1440, Height = 880, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        Application.Current.MainWindow = w;
        w.Show();
        await Task.Delay(1500);
        Save(w, N("01-main"));
        w.DemoSelect(7);
        await Task.Delay(500);
        Save(w, N("02-main-selected"));

        var adapters = DemoData.Adapters();
        var dev = w.Table.Devices.First(d => d.Ip == "192.168.10.240");
        var add = new AddIpDialog(w, "192.168.10.250", "255.255.255.0", dev, adapters, adapters[0], new HashSet<uint>());
        add.Window.Show();
        await Task.Delay(600);
        Save(add.Window, N("03-add-ip"));
        add.Window.Close();

        var t = new TutorialWindow(w);
        t.Window.Show();
        for (int i = 0; i < TutorialWindow.Count; i++)
        {
            t.GoTo(i);
            await Task.Delay(400);
            Save(t.Window, N($"10-tutorial-{i + 1}"));
        }
        t.Window.Close();

        var s = new SettingsWindow(w, SettingsWindow.Tab.General);
        s.Window.Show();
        foreach (SettingsWindow.Tab tab in Enum.GetValues(typeof(SettingsWindow.Tab)))
        {
            s.Select(tab);
            await Task.Delay(500);
            Save(s.Window, N($"20-settings-{(int)tab + 1}-{tab.ToString().ToLowerInvariant()}"));
        }
        s.Window.Close();

        w.DemoEmpty();
        await Task.Delay(400);
        Save(w, N("04-main-empty"));
        w.SkipExitChecks = true;
        w.Close();
    }

    private static void Save(Window win, string path)
    {
        win.UpdateLayout();
        if (win.Content is not FrameworkElement fe || fe.ActualWidth < 1) return;
        int wpx = (int)Math.Ceiling(fe.ActualWidth), hpx = (int)Math.Ceiling(fe.ActualHeight);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen())
            dc.DrawRectangle(win.Background ?? Brushes.Black, null, new Rect(0, 0, wpx, hpx));
        var rtb = new RenderTargetBitmap(wpx, hpx, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(bg);
        rtb.Render(fe);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }
}
