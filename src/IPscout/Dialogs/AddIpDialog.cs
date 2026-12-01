using System.Windows;
using System.Windows.Controls;
using IPscout.Core.Discovery;
using IPscout.Core.Net;
using IPscout.Core.Util;
using IPscout.Win;

namespace IPscout.Dialogs;

/// <summary>Acrescentar um IP (uma rede) à placa de trabalho, com verificação antes de aplicar.</summary>
public sealed class AddIpDialog
{
    private readonly Window _win;
    private readonly TextBox _ip, _mask;
    private readonly TextBlock _check;
    private readonly Button _ok;
    private readonly List<AdapterInfo> _adapters;
    private readonly AdapterInfo _work;
    private readonly HashSet<uint> _used;

    public string Ip { get; private set; } = "";
    public string Mask { get; private set; } = "";

    private static string T(string k) => Loc.T(k);

    public AddIpDialog(Window owner, string ip, string mask, Device? device, List<AdapterInfo> adapters, AdapterInfo work, HashSet<uint> used)
    {
        _adapters = adapters;
        _work = work;
        _used = used;
        _win = Ui.Dialog(T("add.title"), 560, 520, owner);
        _win.ResizeMode = ResizeMode.NoResize;
        _win.SizeToContent = SizeToContent.Height;

        var body = Ui.VStack(20);
        if (device is not null)
        {
            var who = string.Join(" · ", new[] { device.DisplayName, device.Vendor }.Where(s => !string.IsNullOrWhiteSpace(s)));
            body.Children.Add(Ui.Text(Loc.F("add.forDevice", device.Ip, who.Length > 0 ? who : device.Mac), 14, bold: true));
            var expl = Ui.Text(Loc.F("add.explainDevice", device.SubnetText), 13, dim: true);
            expl.Margin = new Thickness(0, 6, 0, 14);
            body.Children.Add(expl);
        }
        else
        {
            var expl = Ui.Text(T("add.explain"), 13, dim: true);
            expl.Margin = new Thickness(0, 0, 0, 14);
            body.Children.Add(expl);
        }

        _ip = Ui.Box(ip, 200);
        _ip.FontFamily = new System.Windows.Media.FontFamily("Consolas");
        _ip.FontSize = 15;
        _mask = Ui.Box(mask, 200);
        _mask.FontFamily = _ip.FontFamily;
        _mask.FontSize = 15;
        body.Children.Add(Ui.Row(T("add.pcIp"), _ip, 200));
        body.Children.Add(Ui.Row(T("add.mask"), _mask, 200));
        body.Children.Add(Ui.Row("", Ui.Text(T("add.maskHint"), 11.5, dim: true), 200));

        _check = Ui.Text("", 13);
        _check.Margin = new Thickness(0, 14, 0, 0);
        body.Children.Add(_check);

        var adapterNote = Ui.Text(Loc.F("add.onAdapter", work.Name), 12, dim: true);
        adapterNote.Margin = new Thickness(0, 14, 0, 0);
        body.Children.Add(adapterNote);

        _ok = Ui.Btn(T("add.ok"), (_, _) => { _win.DialogResult = true; }, 140, "PrimaryButton", "");
        _ok.IsDefault = true;
        var cancel = Ui.Btn(T("dlg.cancel"), (_, _) => _win.DialogResult = false, 100);
        cancel.IsCancel = true;
        _win.Content = Ui.Layout(body, Ui.Footer(_ok, cancel));

        _ip.TextChanged += (_, _) => Validate();
        _mask.TextChanged += (_, _) => Validate();
        _win.Loaded += (_, _) => { _ip.Focus(); _ip.SelectAll(); };
        Validate();
    }

    private void Validate()
    {
        var (ok, msg, warn) = Check();
        _check.Text = msg;
        _check.SetResourceReference(TextBlock.ForegroundProperty, !ok ? "Live" : warn ? "Warn" : "Ok");
        _ok.IsEnabled = ok;
    }

    private (bool Ok, string Msg, bool Warn) Check()
    {
        if (!IPv4.TryParse(_ip.Text, out var ip) || !IPv4.IsUsableHost(ip)) return (false, T("add.badIp"), false);
        if (!IPv4.TryParseMask(_mask.Text, out var mask)) return (false, T("add.badMask"), false);
        var sn = Subnet.Of(ip, mask);
        if (sn.Prefix < 31 && (ip == sn.Network || ip == sn.Broadcast)) return (false, T("add.netOrBroadcast"), false);
        if (_used.Contains(ip)) return (false, T("add.inUse"), false);
        foreach (var a in _adapters)
        {
            var clash = a.Active.FirstOrDefault(x => x.Entry.Subnet.Overlaps(sn));
            if (clash.Entry is null) continue;
            if (a.Id == _work.Id)
            {
                if (clash.Entry.Ip == ip) return (false, T("add.already"), false);
                if (!IPv4.IsLinkLocal(clash.Entry.Ip)) return (false, Loc.F("add.sameNet", clash.Entry), false);
            }
            else return (false, Loc.F("add.otherAdapter", a.Name, clash.Entry), false);
        }
        Ip = IPv4.ToText(ip);
        Mask = IPv4.ToText(mask);
        if (!IPv4.IsPrivate(ip)) return (true, Loc.F("add.publicWarn", sn), true);
        return (true, Loc.F("add.okText", Ip, sn), false);
    }

    public bool? ShowDialog() => _win.ShowDialog();
    internal Window Window => _win;
}

/// <summary>Pergunta simples com uma caixa de texto.</summary>
public static class InputDialog
{
    public static string? Ask(Window owner, string title, string text, string value)
    {
        var w = Ui.Dialog(title, 460, 220, owner);
        w.SizeToContent = SizeToContent.Height;
        w.ResizeMode = ResizeMode.NoResize;
        var body = Ui.VStack(20);
        body.Children.Add(Ui.Text(text, 13));
        var box = Ui.Box(value);
        box.Margin = new Thickness(0, 12, 0, 0);
        body.Children.Add(box);
        var ok = Ui.Btn("OK", (_, _) => w.DialogResult = true, 90, "PrimaryButton");
        ok.IsDefault = true;
        var cancel = Ui.Btn(Loc.T("dlg.cancel"), (_, _) => w.DialogResult = false, 90);
        cancel.IsCancel = true;
        w.Content = Ui.Layout(body, Ui.Footer(ok, cancel));
        w.Loaded += (_, _) => box.Focus();
        return w.ShowDialog() == true ? box.Text : null;
    }
}
