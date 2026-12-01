using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IPscout.Core.Net;
using IPscout.Core.Util;
using IPscout.Win;

namespace IPscout.Dialogs;

/// <summary>Definições, Como usar, Novidades e Sobre (separadores).</summary>
public sealed class SettingsWindow
{
    public enum Tab { General, Network, HowTo, WhatsNew, About }

    private readonly Window _win;
    private readonly TabControl _tabs = new() { BorderThickness = new Thickness(0), Padding = new Thickness(0) };
    private readonly AppSettings _s = App.Settings;
    private readonly string _langBefore = App.Settings.Language;

    public bool LanguageChanged { get; private set; }
    public bool OuiChanged { get; private set; }

    private static string T(string k) => Loc.T(k);

    public SettingsWindow(Window owner, Tab tab)
    {
        _win = Ui.Dialog(T("set.title"), 860, 680, owner);
        _tabs.SetResourceReference(Control.BackgroundProperty, "Bg");
        _tabs.Items.Add(new TabItem { Header = T("set.general"), Content = Ui.Scroll(General()) });
        _tabs.Items.Add(new TabItem { Header = T("set.network"), Content = Ui.Scroll(Network()) });
        _tabs.Items.Add(new TabItem { Header = T("set.howto"), Content = Ui.Scroll(HowTo()) });
        _tabs.Items.Add(new TabItem { Header = T("set.whatsNew"), Content = Ui.Scroll(WhatsNew()) });
        _tabs.Items.Add(new TabItem { Header = T("set.about"), Content = Ui.Scroll(About()) });
        _tabs.SelectedIndex = (int)tab;

        var close = Ui.Btn(T("set.close"), (_, _) => _win.Close(), 110, "PrimaryButton");
        close.IsCancel = true;
        _win.Content = Ui.Layout(_tabs, Ui.Footer(close));
        _win.Closed += (_, _) =>
        {
            if (!App.Demo) _s.Save();
            LanguageChanged = _s.Language != _langBefore;
        };
    }

    public void ShowDialog() => _win.ShowDialog();
    internal Window Window => _win;
    internal void Select(Tab t) => _tabs.SelectedIndex = (int)t;

    private static TextBlock Section(string text)
    {
        var t = Ui.Text(text.ToUpperInvariant(), 11.5, bold: true);
        t.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        t.Margin = new Thickness(0, 18, 0, 6);
        return t;
    }

    // ------------------------------------------------------------------ Geral
    private UIElement General()
    {
        var p = Ui.VStack(24);
        p.Children.Add(Section(T("set.sec.language")));
        var lang = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        lang.Items.Add(new ComboBoxItem { Content = "Português", Tag = "pt" });
        lang.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });
        lang.SelectedIndex = _s.Language == "en" ? 1 : 0;
        lang.SelectionChanged += (_, _) => { if (lang.SelectedItem is ComboBoxItem { Tag: string l }) { _s.Language = l; Loc.Language = l; } };
        p.Children.Add(Ui.Row(T("set.language"), lang));
        p.Children.Add(Ui.Row("", Ui.Text(T("set.languageHint"), 12, dim: true)));

        p.Children.Add(Section(T("set.sec.startup")));
        var upd = Ui.Check(T("set.checkUpdates"), _s.CheckUpdatesOnStartup);
        upd.Click += (_, _) => _s.CheckUpdatesOnStartup = upd.IsChecked == true;
        p.Children.Add(upd);
        var tut = Ui.Check(T("set.showTutorial"), _s.ShowTutorialOnStartup);
        tut.Click += (_, _) => _s.ShowTutorialOnStartup = tut.IsChecked == true;
        p.Children.Add(tut);

        p.Children.Add(Section(T("set.sec.exit")));
        var exit = new ComboBox { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        exit.Items.Add(T("set.exit.ask"));
        exit.Items.Add(T("set.exit.always"));
        exit.Items.Add(T("set.exit.never"));
        exit.SelectedIndex = (int)_s.RestoreOnExit;
        exit.SelectionChanged += (_, _) => _s.RestoreOnExit = (ExitRestore)Math.Max(0, exit.SelectedIndex);
        p.Children.Add(Ui.Row(T("set.exitRestore"), exit));
        p.Children.Add(Ui.Row("", Ui.Text(T("set.exitHint"), 12, dim: true)));

        p.Children.Add(Section(T("set.sec.updates")));
        var status = Ui.Text(Loc.F("set.version", UpdateChecker.CurrentVersionText), 13);
        var check = Ui.Btn(T("set.checkNow"), async (_, _) =>
        {
            status.Text = T("set.checking");
            try
            {
                var u = await UpdateChecker.CheckAsync();
                status.Text = u is null ? Loc.F("update.none", UpdateChecker.CurrentVersionText) : Loc.F("set.updateFound", $"{u.Version.Major}.{u.Version.Minor}.{u.Version.Build}");
            }
            catch (Exception ex) { status.Text = Loc.F("update.failed", ex.Message); }
        }, 0, glyph: "");
        var releases = Ui.Link(T("set.allReleases"), (_, _) => Ui.OpenUrl($"https://github.com/{UpdateChecker.Owner}/{UpdateChecker.Repo}/releases"));
        var row = Ui.HStack(check, status);
        p.Children.Add(row);
        p.Children.Add(releases);
        return p;
    }

    // ------------------------------------------------------------------ Rede
    private UIElement Network()
    {
        var p = Ui.VStack(24);

        p.Children.Add(Section(T("set.sec.protected")));
        p.Children.Add(Ui.Text(T("set.protectedHint"), 12.5, dim: true));
        var auto = Ui.Check(T("set.autoProtect"), _s.AutoProtectInternet);
        auto.Margin = new Thickness(0, 8, 0, 4);
        auto.Click += (_, _) => _s.AutoProtectInternet = auto.IsChecked == true;
        p.Children.Add(auto);
        List<AdapterInfo> adapters;
        try { adapters = App.Demo ? DemoData.Adapters() : WinNet.List(); } catch { adapters = new(); }
        foreach (var a in adapters)
        {
            var c = Ui.Check($"{a.Name} — {a.Description}", _s.ProtectedAdapterIds.Contains(a.Id));
            c.Margin = new Thickness(20, 2, 0, 2);
            c.Click += (_, _) =>
            {
                _s.ProtectedAdapterIds.Remove(a.Id);
                if (c.IsChecked == true) _s.ProtectedAdapterIds.Add(a.Id);
            };
            p.Children.Add(c);
        }

        p.Children.Add(Section(T("set.sec.discovery")));
        var passive = Ui.Check(T("set.passive"), _s.PassiveListen);
        passive.Click += (_, _) => _s.PassiveListen = passive.IsChecked == true;
        p.Children.Add(passive);
        var npcap = PassiveCapture.NpcapInstalled;
        var npText = Ui.Text(npcap ? T("set.npcapOk") : T("set.npcapMissing"), 12.5);
        npText.SetResourceReference(TextBlock.ForegroundProperty, npcap ? "Ok" : "Warn");
        npText.Margin = new Thickness(22, 0, 0, 4);
        p.Children.Add(npText);
        if (!npcap)
        {
            var l = Ui.Link(T("set.npcapDownload"), (_, _) => Ui.OpenUrl("https://npcap.com/#download"));
            l.Margin = new Thickness(22, 0, 0, 6);
            p.Children.Add(l);
        }
        var probes = Ui.Check(T("set.probes"), _s.ActiveProbes);
        probes.Click += (_, _) => _s.ActiveProbes = probes.IsChecked == true;
        p.Children.Add(probes);

        var par = Ui.Box(_s.ScanParallel.ToString(), 80);
        par.LostFocus += (_, _) => { if (int.TryParse(par.Text, out var v)) _s.ScanParallel = Math.Clamp(v, 4, 254); par.Text = _s.ScanParallel.ToString(); };
        p.Children.Add(Ui.Row(T("set.parallel"), par, 300));
        var oct = Ui.Box(_s.PreferredHostOctet.ToString(), 80);
        oct.LostFocus += (_, _) => { if (int.TryParse(oct.Text, out var v)) _s.PreferredHostOctet = Math.Clamp(v, 2, 253); oct.Text = _s.PreferredHostOctet.ToString(); };
        p.Children.Add(Ui.Row(T("set.octet"), oct, 300));

        p.Children.Add(Section(T("set.sec.hunt")));
        p.Children.Add(Ui.Text(T("set.huntHint"), 12.5, dim: true));
        var huntList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        void RenderHunt()
        {
            huntList.Children.Clear();
            foreach (var h in _s.HuntSubnets.ToList())
            {
                var en = new CheckBox { IsChecked = h.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                en.Click += (_, _) => h.Enabled = en.IsChecked == true;
                var cidr = Ui.Box(h.Cidr, 150);
                cidr.FontFamily = new FontFamily("Consolas");
                cidr.LostFocus += (_, _) =>
                {
                    if (Subnet.TryParse(cidr.Text, out var sn) && sn.Prefix >= 16) { h.Cidr = sn.ToString(); cidr.Text = h.Cidr; cidr.ClearValue(Control.BorderBrushProperty); }
                    else cidr.SetResourceReference(Control.BorderBrushProperty, "Live");
                };
                var label = Ui.Box(h.Label, 330);
                label.Margin = new Thickness(8, 0, 0, 0);
                label.LostFocus += (_, _) => h.Label = label.Text;
                var del = Ui.IconBtn("", T("set.huntRemove"), (_, _) => { _s.HuntSubnets.Remove(h); RenderHunt(); });
                var row = Ui.HStack(en, cidr, label, del);
                row.Margin = new Thickness(0, 3, 0, 3);
                huntList.Children.Add(row);
            }
        }
        RenderHunt();
        p.Children.Add(huntList);
        var add = Ui.Btn(T("set.huntAdd"), (_, _) => { _s.HuntSubnets.Add(new HuntSubnet { Cidr = "192.168.50.0/24", Label = "" }); RenderHunt(); }, 0, glyph: "");
        var reset = Ui.Btn(T("set.huntReset"), (_, _) => { _s.HuntSubnets = AppSettings.DefaultHunt(); RenderHunt(); }, 0, glyph: "");
        var hb = Ui.HStack(add, reset);
        hb.Margin = new Thickness(0, 8, 0, 0);
        p.Children.Add(hb);

        p.Children.Add(Section(T("set.sec.oui")));
        var ouiText = Ui.Text(Loc.F("set.ouiCount", App.Oui.Count), 13);
        p.Children.Add(ouiText);
        var dl = Ui.Btn(T("set.ouiUpdate"), async (s, _) =>
        {
            var b = (Button)s;
            b.IsEnabled = false;
            ouiText.Text = T("set.ouiDownloading");
            try
            {
                await DownloadOui();
                App.LoadOui();
                OuiChanged = true;
                ouiText.Text = Loc.F("set.ouiCount", App.Oui.Count);
            }
            catch (Exception ex) { App.Log("OUI DL", ex); ouiText.Text = Loc.F("set.ouiFailed", ex.Message); }
            finally { b.IsEnabled = true; }
        }, 0, glyph: "");
        dl.Margin = new Thickness(0, 8, 0, 0);
        dl.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(dl);
        return p;
    }

    private static async Task DownloadOui()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) IPscout");
        var sb = new System.Text.StringBuilder();
        foreach (var url in new[] { "https://standards-oui.ieee.org/oui/oui.csv", "https://standards-oui.ieee.org/oui28/mam.csv", "https://standards-oui.ieee.org/oui36/oui36.csv" })
        {
            try { sb.AppendLine(await http.GetStringAsync(url)); }
            catch when (sb.Length > 0) { /* as listas pequenas são opcionais */ }
        }
        var test = OuiDb.FromCsv(sb.ToString());
        if (test.Count < 1000) throw new InvalidOperationException("lista incompleta");
        Directory.CreateDirectory(AppSettings.Folder);
        var tmp = App.OuiUserPath + ".tmp";
        await using (var f = File.Create(tmp))
        await using (var z = new GZipStream(f, CompressionLevel.Optimal))
        await using (var w = new StreamWriter(z))
            await w.WriteAsync(sb.ToString());
        File.Move(tmp, App.OuiUserPath, overwrite: true);
    }

    // ------------------------------------------------------------------ Como usar
    private UIElement HowTo()
    {
        var p = Ui.VStack(24);
        var tut = Ui.Btn(T("set.openTutorial"), (_, _) => new TutorialWindow(_win).ShowDialog(), 0, "PrimaryButton", "");
        tut.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(tut);
        foreach (var i in Enumerable.Range(1, 8))
        {
            p.Children.Add(Section(T($"how.{i}.title")));
            p.Children.Add(Ui.Text(T($"how.{i}.text"), 13.5));
        }
        p.Children.Add(Section(T("how.keys.title")));
        p.Children.Add(Ui.Text(T("how.keys.text"), 13.5));
        return p;
    }

    // ------------------------------------------------------------------ Novidades
    private UIElement WhatsNew()
    {
        var p = Ui.VStack(24);
        p.Children.Add(Ui.Text(Loc.F("set.youHave", UpdateChecker.CurrentVersionText), 13, dim: true));
        foreach (var e in ChangeLog.Entries)
        {
            var head = Ui.HStack(Ui.Text("IPscout " + e.Version, 18, bold: true), Ui.Text("   " + e.Date, 13, dim: true));
            head.Margin = new Thickness(0, 18, 0, 8);
            p.Children.Add(head);
            foreach (var item in Loc.English ? e.En : e.Pt)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var g = Ui.Glyph("", 12);
                g.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                g.Margin = new Thickness(0, 2, 10, 0);
                g.VerticalAlignment = VerticalAlignment.Top;
                row.Children.Add(g);
                row.Children.Add(Ui.Text(item, 13.5));
                p.Children.Add(row);
            }
        }
        var l = Ui.Link(T("set.allReleases"), (_, _) => Ui.OpenUrl($"https://github.com/{UpdateChecker.Owner}/{UpdateChecker.Repo}/releases"));
        l.Margin = new Thickness(0, 18, 0, 0);
        p.Children.Add(l);
        return p;
    }

    // ------------------------------------------------------------------ Sobre
    private UIElement About()
    {
        var p = Ui.VStack(28);
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var logo = Ui.Logo(112);
        logo.Margin = new Thickness(0, 0, 22, 0);
        head.Children.Add(logo);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Ui.Text("IPscout", 30, bold: true));
        titles.Children.Add(Ui.Text(T("app.tagline"), 14, dim: true));
        var v = Ui.Text(Loc.F("set.version", UpdateChecker.CurrentVersionText), 13);
        v.Margin = new Thickness(0, 8, 0, 0);
        titles.Children.Add(v);
        head.Children.Add(titles);
        p.Children.Add(head);

        p.Children.Add(Section(T("about.what")));
        p.Children.Add(Ui.Text(T("about.whatText"), 13.5));

        p.Children.Add(Section(T("about.who")));
        p.Children.Add(Ui.Text(T("about.whoText"), 13.5));
        var gh = Ui.Link("github.com/NunesDanielPT", (_, _) => Ui.OpenUrl("https://github.com/NunesDanielPT"));
        gh.Margin = new Thickness(0, 6, 0, 0);
        p.Children.Add(gh);
        p.Children.Add(Ui.Link(T("about.repo"), (_, _) => Ui.OpenUrl($"https://github.com/{UpdateChecker.Owner}/{UpdateChecker.Repo}")));

        p.Children.Add(Section(T("about.showkit")));
        p.Children.Add(Ui.Text(T("about.showkitText"), 13.5));

        p.Children.Add(Section(T("about.credits")));
        p.Children.Add(Ui.Text(T("about.creditsText"), 12.5, dim: true));
        var copy = Ui.Text($"© {DateTime.Now.Year} Daniel Nunes", 12, dim: true);
        copy.Margin = new Thickness(0, 16, 0, 0);
        p.Children.Add(copy);
        return p;
    }
}
