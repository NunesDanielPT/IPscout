using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using IPscout.Core.Discovery;
using IPscout.Core.Net;
using IPscout.Core.Util;
using IPscout.Dialogs;
using IPscout.Win;

namespace IPscout;

public sealed class MainWindow : Window
{
    private static AppSettings S => App.Settings;
    private static string T(string k) => Loc.T(k);

    private readonly RestoreStore _store = new();
    private readonly NetOps _ops;
    private readonly DeviceTable _table = new();
    private readonly ObservableCollection<Device> _devices = new();
    private readonly ListCollectionView _view;
    private readonly ConcurrentQueue<Observation> _incoming = new();
    private readonly PassiveCapture _capture = new();
    private readonly ObservableCollection<string> _logLines = new();
    private readonly DispatcherTimer _drain, _tick, _netDebounce;

    private List<AdapterInfo> _adapters = new();
    private AdapterInfo? _work;
    private CancellationTokenSource? _scanCts;
    private bool _busy, _updatingCombo, _closingChecked;
    private string? _passiveError;
    private UpdateInfo? _update;

    public bool SkipExitChecks { get; set; }

    // controlos
    private ComboBox _adapterCombo = null!;
    private StackPanel _workPanel = null!, _subnetsPanel = null!, _othersPanel = null!, _profilesPanel = null!, _detailsPanel = null!;
    private DataGrid _grid = null!;
    private TextBox _filter = null!;
    private TextBlock _count = null!, _status = null!, _passiveText = null!, _progressText = null!, _bannerText = null!;
    private Grid _empty = null!;
    private ProgressBar _progress = null!;
    private Border _banner = null!, _progressBar = null!;
    private Button _scanBtn = null!, _huntBtn = null!, _stopBtn = null!, _updateBtn = null!;
    private ListBox _logList = null!;

    public MainWindow()
    {
        _ops = new NetOps(_store, AddLog);
        _table.Oui = App.Oui;
        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_devices);
        _view.SortDescriptions.Add(new SortDescription(nameof(Device.IpSort), ListSortDirection.Ascending));
        _view.IsLiveSorting = true;
        _view.LiveSortingProperties.Add(nameof(Device.IpSort));
        _view.Filter = FilterDevice;
        _table.Added += d => _devices.Add(d);

        Title = "IPscout";
        Width = 1360; Height = 840; MinWidth = 1050; MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(StyleProperty, "DarkWindow");
        try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/ipscout.ico")); } catch { }
        Content = BuildUi();
        UpdateCount();

        _drain = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Drain(), Dispatcher);
        _tick = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher);
        _netDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _netDebounce.Tick += (_, _) => { _netDebounce.Stop(); RefreshAdapters(); };

        Loaded += async (_, _) => await OnLoaded();
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _capture.Dispose();
            _drain.Stop(); _tick.Stop();
            NetworkChange.NetworkAddressChanged -= OnNetChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnNetChanged;
        };
        _capture.Observed += o => _incoming.Enqueue(o);
        PreviewKeyDown += OnKey;
    }

    // ===================================================================== interface

    private UIElement BuildUi()
    {
        var root = new DockPanel();

        // ---- cabeçalho
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var logo = Ui.Logo(42);
        logo.Margin = new Thickness(0, 0, 12, 0);
        header.Children.Add(logo);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Ui.Text("IPscout", 21, bold: true));
        titles.Children.Add(Ui.Text(T("app.tagline"), 12, dim: true));
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);

        var adapterBox = new StackPanel { Margin = new Thickness(28, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
        adapterBox.Children.Add(Ui.Text(T("main.workAdapter"), 11, dim: true));
        _adapterCombo = new ComboBox { MinWidth = 380, Margin = new Thickness(0, 3, 0, 0), ToolTip = T("main.workAdapterTip") };
        _adapterCombo.SelectionChanged += (_, _) => OnAdapterPicked();
        adapterBox.Children.Add(_adapterCombo);
        Grid.SetColumn(adapterBox, 2);
        header.Children.Add(adapterBox);

        _scanBtn = Ui.Btn(T("main.scan"), async (_, _) => await Scan(), 120, "PrimaryButton", "");
        _scanBtn.ToolTip = T("main.scanTip");
        _huntBtn = Ui.Btn(T("main.hunt"), async (_, _) => await Hunt(), 120, glyph: "");
        _huntBtn.ToolTip = T("main.huntTip");
        _stopBtn = Ui.Btn(T("main.stop"), (_, _) => _scanCts?.Cancel(), 80, glyph: "");
        _stopBtn.Visibility = Visibility.Collapsed;
        var menuBtn = Ui.Btn(T("main.menu"), (s, _) => OpenMenu((Button)s), 80, glyph: "");
        var actions = Ui.HStack(_scanBtn, _huntBtn, _stopBtn, menuBtn);
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 3);
        header.Children.Add(actions);

        var headerBorder = new Border { Child = header, Padding = new Thickness(18, 12, 10, 12), BorderThickness = new Thickness(0, 0, 0, 1) };
        headerBorder.SetResourceReference(Border.BackgroundProperty, "Panel");
        headerBorder.SetResourceReference(Border.BorderBrushProperty, "Line");
        DockPanel.SetDock(headerBorder, Dock.Top);
        root.Children.Add(headerBorder);

        // ---- aviso "configuração alterada"
        _bannerText = Ui.Text("", 13, bold: true);
        _bannerText.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        var bannerGrid = new DockPanel();
        var restoreBtn = Ui.Btn(T("main.restore"), async (_, _) => await RestoreAll(), 160, "WarnButton", "");
        DockPanel.SetDock(restoreBtn, Dock.Right);
        bannerGrid.Children.Add(restoreBtn);
        var warnGlyph = Ui.Glyph("", 16);
        warnGlyph.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        warnGlyph.Margin = new Thickness(0, 0, 10, 0);
        bannerGrid.Children.Add(Ui.HStack(warnGlyph, _bannerText));
        _banner = new Border { Child = bannerGrid, Padding = new Thickness(18, 8, 10, 8), Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0, 0, 0, 1) };
        _banner.SetResourceReference(Border.BackgroundProperty, "WarnSoft");
        _banner.SetResourceReference(Border.BorderBrushProperty, "Warn");
        DockPanel.SetDock(_banner, Dock.Top);
        root.Children.Add(_banner);

        // ---- barra de estado
        var status = new DockPanel();
        _passiveText = Ui.Text("", 12, dim: true);
        _passiveText.Margin = new Thickness(0, 0, 18, 0);
        _updateBtn = Ui.Btn("", async (_, _) => await InstallUpdate(), 0, "PrimaryButton", "");
        _updateBtn.Visibility = Visibility.Collapsed;
        _updateBtn.Padding = new Thickness(10, 2, 10, 2);
        var ver = Ui.Text("v" + UpdateChecker.CurrentVersionText + " · Daniel Nunes", 12, dim: true);
        ver.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(ver, Dock.Right);
        DockPanel.SetDock(_updateBtn, Dock.Right);
        status.Children.Add(ver);
        status.Children.Add(_updateBtn);
        status.Children.Add(_passiveText);
        _status = Ui.Text("", 12, dim: true);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _status.TextWrapping = TextWrapping.NoWrap;
        status.Children.Add(_status);
        var statusBorder = new Border { Child = status, Padding = new Thickness(16, 6, 12, 6), BorderThickness = new Thickness(0, 1, 0, 0) };
        statusBorder.SetResourceReference(Border.BackgroundProperty, "Panel");
        statusBorder.SetResourceReference(Border.BorderBrushProperty, "Line");
        DockPanel.SetDock(statusBorder, Dock.Bottom);
        root.Children.Add(statusBorder);

        // ---- lateral
        _workPanel = new StackPanel();
        _subnetsPanel = new StackPanel();
        _profilesPanel = new StackPanel();
        _othersPanel = new StackPanel();
        var side = new StackPanel { Margin = new Thickness(14, 14, 6, 14) };
        side.Children.Add(Ui.Card(T("side.work"), _workPanel, ""));
        side.Children.Add(Ui.Card(T("side.subnets"), _subnetsPanel, ""));
        side.Children.Add(Ui.Card(T("side.profiles"), _profilesPanel, ""));
        side.Children.Add(Ui.Card(T("side.others"), _othersPanel, ""));
        var sideScroll = Ui.Scroll(side);
        sideScroll.Width = 360;
        DockPanel.SetDock(sideScroll, Dock.Left);
        root.Children.Add(sideScroll);

        // ---- centro
        var center = new Grid { Margin = new Thickness(8, 14, 14, 10) };
        center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var searchGlyph = Ui.Glyph("", 13);
        searchGlyph.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        searchGlyph.Margin = new Thickness(0, 0, 8, 0);
        _filter = new TextBox { Width = 280, ToolTip = T("main.filterTip") };
        _filter.TextChanged += (_, _) => { _view.Refresh(); UpdateCount(); };
        var clearBtn = Ui.Btn(T("main.clear"), (_, _) => ClearDevices(), 0, glyph: "");
        clearBtn.ToolTip = T("main.clearTip");
        DockPanel.SetDock(clearBtn, Dock.Right);
        tools.Children.Add(clearBtn);
        _count = Ui.Text("", 12, dim: true);
        _count.Margin = new Thickness(14, 0, 0, 0);
        tools.Children.Add(Ui.HStack(searchGlyph, Ui.Text(T("main.filter"), 12, dim: true), new Border { Width = 8 }, _filter, _count));
        Grid.SetRow(tools, 0);
        center.Children.Add(tools);

        _progress = new ProgressBar { Height = 6, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 4, 0, 0) };
        _progress.SetResourceReference(ForegroundProperty, "Accent");
        _progress.SetResourceReference(BackgroundProperty, "Panel2");
        _progress.BorderThickness = new Thickness(0);
        _progressText = Ui.Text("", 12, dim: true);
        var pp = new StackPanel();
        pp.Children.Add(_progressText);
        pp.Children.Add(_progress);
        _progressBar = new Border { Child = pp, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
        Grid.SetRow(_progressBar, 1);
        center.Children.Add(_progressBar);

        _grid = BuildGrid();
        var gridHost = new Grid();
        gridHost.Children.Add(_grid);
        _empty = BuildEmptyState();
        gridHost.Children.Add(_empty);
        Grid.SetRow(gridHost, 2);
        center.Children.Add(gridHost);

        _detailsPanel = new StackPanel();
        var details = new Border { Child = _detailsPanel, Padding = new Thickness(14), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 10, 0, 0) };
        details.SetResourceReference(Border.BackgroundProperty, "Panel");
        details.SetResourceReference(Border.BorderBrushProperty, "Line");
        Grid.SetRow(details, 3);
        center.Children.Add(details);

        _logList = new ListBox { Height = 120, FontFamily = new FontFamily("Consolas"), FontSize = 12, BorderThickness = new Thickness(0), ItemsSource = _logLines };
        _logList.SetResourceReference(BackgroundProperty, "Bg");
        _logList.SetResourceReference(ForegroundProperty, "Dim");
        var logExp = new Expander { Header = Ui.Text(T("main.log"), 12, dim: true), Content = _logList, Margin = new Thickness(0, 8, 0, 0) };
        Grid.SetRow(logExp, 4);
        center.Children.Add(logExp);

        root.Children.Add(center);
        RenderDetails(null);
        return root;
    }

    private DataGrid BuildGrid()
    {
        var g = new DataGrid
        {
            ItemsSource = _view,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Single,
            CanUserAddRows = false,
            CanUserResizeRows = false,
            RowHeaderWidth = 0,
            BorderThickness = new Thickness(1),
            EnableRowVirtualization = true,
        };
        g.SetResourceReference(DataGrid.RowStyleProperty, "DeviceRow");

        // estado (bola)
        var dot = new FrameworkElementFactory(typeof(Ellipse));
        dot.SetValue(WidthProperty, 10.0);
        dot.SetValue(HeightProperty, 10.0);
        dot.SetBinding(Shape.FillProperty, new Binding(nameof(Device.Reachable)) { Converter = new ReachableBrush() });
        dot.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        g.Columns.Add(new DataGridTemplateColumn { Header = "", Width = 30, CellTemplate = new DataTemplate { VisualTree = dot }, SortMemberPath = nameof(Device.Reachable) });

        // tipo
        var kind = new FrameworkElementFactory(typeof(TextBlock));
        kind.SetBinding(TextBlock.TextProperty, new Binding(nameof(Device.Kind)) { Converter = new KindText() });
        kind.SetValue(TextBlock.FontSizeProperty, 11.0);
        kind.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        kind.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        g.Columns.Add(new DataGridTemplateColumn { Header = T("col.kind"), Width = 78, CellTemplate = new DataTemplate { VisualTree = kind }, SortMemberPath = nameof(Device.Kind) });

        var ipStyle = new Style(typeof(TextBlock));
        ipStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
        ipStyle.Setters.Add(new Setter(TextBlock.FontFamilyProperty, new FontFamily("Consolas")));
        ipStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 14.0));
        g.Columns.Add(new DataGridTextColumn { Header = "IP", Binding = new Binding(nameof(Device.Ip)) { Converter = new EmptyDash() }, Width = 135, ElementStyle = ipStyle, SortMemberPath = nameof(Device.IpSort) });
        g.Columns.Add(new DataGridTextColumn { Header = T("col.name"), Binding = new Binding(nameof(Device.DisplayName)), Width = new DataGridLength(1.4, DataGridLengthUnitType.Star), MinWidth = 170 });
        g.Columns.Add(new DataGridTextColumn { Header = T("col.vendor"), Binding = new Binding(nameof(Device.Vendor)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 120 });
        var monoStyle = new Style(typeof(TextBlock));
        monoStyle.Setters.Add(new Setter(TextBlock.FontFamilyProperty, new FontFamily("Consolas")));
        monoStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 12.5));
        g.Columns.Add(new DataGridTextColumn { Header = "MAC", Binding = new Binding(nameof(Device.Mac)), Width = 140, ElementStyle = monoStyle });
        g.Columns.Add(new DataGridTextColumn { Header = T("col.subnet"), Binding = new Binding(nameof(Device.SubnetText)), Width = 130, ElementStyle = monoStyle });
        g.Columns.Add(new DataGridTextColumn { Header = T("col.seen"), Binding = new Binding(nameof(Device.SeenText)), Width = 110 });
        g.Columns.Add(new DataGridTextColumn { Header = T("col.last"), Binding = new Binding(nameof(Device.LastSeenText)), Width = 60, SortMemberPath = nameof(Device.LastSeen) });

        g.SelectionChanged += (_, _) => RenderDetails(g.SelectedItem as Device);
        g.MouseDoubleClick += async (_, e) =>
        {
            if (e.OriginalSource is FrameworkElement fe && fe.DataContext is Device d) await Connect(d);
        };
        g.ContextMenuOpening += (_, e) =>
        {
            if (g.SelectedItem is not Device d) { e.Handled = true; return; }
            g.ContextMenu = DeviceMenu(d);
        };
        g.ContextMenu = new ContextMenu();
        return g;
    }

    private Grid BuildEmptyState()
    {
        var g = new Grid { IsHitTestVisible = false };
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 560 };
        var logo = Ui.Logo(96);
        logo.Opacity = 0.85;
        logo.Margin = new Thickness(0, 0, 0, 14);
        sp.Children.Add(logo);
        var t1 = Ui.Text(T("empty.title"), 18, bold: true);
        t1.TextAlignment = TextAlignment.Center;
        sp.Children.Add(t1);
        var t2 = Ui.Text(T("empty.text"), 13, dim: true);
        t2.TextAlignment = TextAlignment.Center;
        t2.Margin = new Thickness(0, 8, 0, 0);
        sp.Children.Add(t2);
        g.Children.Add(sp);
        return g;
    }

    private ContextMenu DeviceMenu(Device d)
    {
        var m = new ContextMenu();
        MenuItem Item(string text, Action a)
        {
            var i = new MenuItem { Header = text };
            i.Click += (_, _) => a();
            m.Items.Add(i);
            return i;
        }
        var c = Item(T("dev.connect"), async () => await Connect(d));
        c.IsEnabled = d.HasIp && !d.Reachable;
        Item(T("dev.openWeb"), () => OpenWeb(d)).IsEnabled = d.HasIp;
        Item(T("dev.ping"), async () => await PingDevice(d)).IsEnabled = d.HasIp;
        m.Items.Add(new Separator());
        Item(T("dev.copyIp"), () => Copy(d.Ip)).IsEnabled = d.HasIp;
        Item(T("dev.copyMac"), () => Copy(d.Mac)).IsEnabled = d.Mac.Length > 0;
        Item(T("dev.copyAll"), () => Copy(DeviceSummary(d)));
        m.Items.Add(new Separator());
        Item(T("dev.forget"), () => { _table.Remove(d); _devices.Remove(d); RenderDetails(null); UpdateCount(); });
        return m;
    }

    private void OpenMenu(Button anchor)
    {
        var m = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        void Item(string text, Action a)
        {
            var i = new MenuItem { Header = text };
            i.Click += (_, _) => a();
            m.Items.Add(i);
        }
        Item(T("menu.settings"), () => OpenSettings(SettingsWindow.Tab.General));
        Item(T("menu.tutorial"), () => ShowTutorial());
        Item(T("menu.howto"), () => OpenSettings(SettingsWindow.Tab.HowTo));
        Item(T("menu.whatsNew"), () => OpenSettings(SettingsWindow.Tab.WhatsNew));
        m.Items.Add(new Separator());
        Item(T("menu.updates"), async () => await CheckUpdates(manual: true));
        Item(T("menu.npcap"), () => Ui.OpenUrl("https://npcap.com/#download"));
        Item(T("menu.logFile"), () => Ui.OpenUrl(AppSettings.Folder));
        m.Items.Add(new Separator());
        Item(T("menu.about"), () => OpenSettings(SettingsWindow.Tab.About));
        m.IsOpen = true;
    }

    /// <summary>Mostra o tutorial. Devolve true se a língua mudou (a janela foi reconstruída).</summary>
    private bool ShowTutorial()
    {
        App.TutorialShown = true;
        var t = new TutorialWindow(this);
        t.ShowDialog();
        if (!t.LanguageChanged) return false;
        S.LastSeenVersion = UpdateChecker.CurrentVersionText;
        S.Save();
        App.OpenMain(this);
        return true;
    }

    private void OpenSettings(SettingsWindow.Tab tab)
    {
        var w = new SettingsWindow(this, tab);
        w.ShowDialog();
        if (w.LanguageChanged) { App.OpenMain(this); return; }
        if (w.OuiChanged) { _table.Oui = App.Oui; }
        RefreshAdapters();
        RestartPassive();
    }

    // ===================================================================== arranque

    private async Task OnLoaded()
    {
        if (App.Demo)
        {
            DemoData.Fill(this);
            return;
        }
        NetworkChange.NetworkAddressChanged += OnNetChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetChanged;
        RefreshAdapters();
        _drain.Start();
        _tick.Start();

        // ficou alguma alteração por repor da última vez?
        var pending = _store.All();
        if (pending.Count > 0)
        {
            var differs = pending.Where(o => WinNet.Get(o.AdapterId) is { } a && !o.SameAs(a.Config)).ToList();
            foreach (var same in pending.Except(differs)) _store.Remove(same.AdapterId);
            if (differs.Count > 0 && Ui.Ask(this, Loc.F("dlg.pendingRestore", string.Join(", ", differs.Select(d => d.Name)))) == MessageBoxResult.Yes)
                await RestoreAll();
        }
        UpdateBanner();

        if (S.ShowTutorialOnStartup && !App.TutorialShown)
        {
            if (ShowTutorial()) return;
        }
        else if (S.LastSeenVersion.Length > 0 && S.LastSeenVersion != UpdateChecker.CurrentVersionText)
        {
            ShowStatus(Loc.F("status.updated", UpdateChecker.CurrentVersionText));
        }
        S.LastSeenVersion = UpdateChecker.CurrentVersionText;
        S.Save();

        RestartPassive();
        if (_work is not null && _work.Up) _ = Scan(quiet: true);
        if (S.CheckUpdatesOnStartup) _ = CheckUpdates(manual: false);
    }

    private void OnNetChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(() => { _netDebounce.Stop(); _netDebounce.Start(); });

    // ===================================================================== placas

    internal void SetAdapters(List<AdapterInfo> list)
    {
        _adapters = list;
        var wanted = S.WorkAdapterId;
        _work = list.FirstOrDefault(a => a.Id == wanted) ?? PickDefaultWork(list);
        if (_work is not null && S.WorkAdapterId != _work.Id && !App.Demo) { S.WorkAdapterId = _work.Id; S.Save(); }

        _updatingCombo = true;
        _adapterCombo.Items.Clear();
        foreach (var a in list)
        {
            var item = new ComboBoxItem { Tag = a.Id, Content = AdapterLabel(a) };
            _adapterCombo.Items.Add(item);
            if (a.Id == _work?.Id) _adapterCombo.SelectedItem = item;
        }
        _updatingCombo = false;

        _table.OwnMacs.Clear();
        _table.OwnIps.Clear();
        foreach (var a in list)
        {
            if (a.Mac.Length > 0) _table.OwnMacs.Add(a.Mac);
            foreach (var x in a.Active) _table.OwnIps.Add(x.Entry.Address);
        }
        // equipamentos que já estavam na lista mas afinal são o próprio PC
        foreach (var d in _devices.Where(d => _table.OwnIps.Contains(d.Ip) || _table.OwnMacs.Contains(d.Mac)).ToList()) _devices.Remove(d);
        _table.UpdateReachable(_work?.Subnets ?? Enumerable.Empty<Subnet>());
        RenderSide();
        UpdateBanner();
    }

    private static AdapterInfo? PickDefaultWork(List<AdapterInfo> list)
        => list.FirstOrDefault(a => a.Up && !a.Wireless && !a.Virtual && !a.HasGateway)
        ?? list.FirstOrDefault(a => !a.Wireless && !a.Virtual && !a.HasGateway)
        ?? list.FirstOrDefault(a => a.Up && !a.Virtual)
        ?? list.FirstOrDefault();

    private static string AdapterLabel(AdapterInfo a)
    {
        var ips = string.Join(", ", a.Active.Select(x => x.Entry.Address).Take(2));
        var extra = a.Up ? ips : T("ad.noCable");
        return $"{(a.Up ? "●" : "○")}  {a.Name}   ·   {a.Description}   ·   {extra}{(IsProtected(a) ? "   🔒" : "")}";
    }

    internal static bool IsProtected(AdapterInfo a)
        => S.ProtectedAdapterIds.Contains(a.Id) || (S.AutoProtectInternet && a.HasGateway && a.Config.Dhcp);

    private bool CanModify => _work is not null && !IsProtected(_work) && !_busy;

    private void RefreshAdapters()
    {
        if (App.Demo) return;
        try { SetAdapters(WinNet.List()); }
        catch (Exception ex) { App.Log("REFRESH", ex); }
    }

    private void OnAdapterPicked()
    {
        if (_updatingCombo || _adapterCombo.SelectedItem is not ComboBoxItem { Tag: string id }) return;
        var a = _adapters.FirstOrDefault(x => x.Id == id);
        if (a is null || a.Id == _work?.Id) return;
        _work = a;
        if (!App.Demo) { S.WorkAdapterId = a.Id; S.Save(); }
        if (IsProtected(a)) ShowStatus(T("status.protectedPicked"));
        _table.UpdateReachable(a.Subnets);
        RenderSide();
        RestartPassive();
    }

    private void RenderSide()
    {
        RenderWork();
        RenderSubnets();
        RenderProfiles();
        RenderOthers();
    }

    private void RenderWork()
    {
        _workPanel.Children.Clear();
        var a = _work;
        if (a is null) { _workPanel.Children.Add(Ui.Text(T("side.noAdapter"), dim: true)); return; }

        _workPanel.Children.Add(Ui.Text(a.Name, 15, bold: true));
        var desc = Ui.Text(a.Description, 12, dim: true);
        desc.Margin = new Thickness(0, 2, 0, 6);
        _workPanel.Children.Add(desc);
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        chips.Children.Add(a.Up ? Ui.Chip(T("ad.connected") + (a.SpeedText.Length > 0 ? " · " + a.SpeedText : ""), "Ok") : Ui.Chip(T("ad.noCable"), "Warn"));
        chips.Children.Add(Ui.Chip(a.Config.Dhcp ? "DHCP" : T("ad.static"), "Dim"));
        if (a.Config.Forwarding) chips.Children.Add(Ui.Chip(T("ad.bridge"), "Accent"));
        if (IsProtected(a)) chips.Children.Add(Ui.Chip("🔒 " + T("ad.protected"), "Warn"));
        _workPanel.Children.Add(chips);
        if (a.Mac.Length > 0) _workPanel.Children.Add(Ui.Text("MAC " + a.Mac, 12, dim: true));

        var title = Ui.Text(T("side.pcNetworks"), 12, bold: true);
        title.Margin = new Thickness(0, 10, 0, 4);
        _workPanel.Children.Add(title);
        var shown = a.Up ? a.Active.Select(x => (x.Entry, x.Duplicate, x.Tentative)).ToList()
                         : a.Config.Addresses.Select(e => (e, false, false)).ToList();
        if (shown.Count == 0) _workPanel.Children.Add(Ui.Text(T("side.noIps"), 12, dim: true));
        foreach (var (e, dup, tent) in shown)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var linkLocal = IPv4.IsLinkLocal(e.Ip);
            if (CanModify && !(a.Config.Dhcp && shown.Count == 1))
            {
                var rm = Ui.IconBtn("", T("side.removeIp"), async (_, _) => await RemoveIp(e.Address));
                DockPanel.SetDock(rm, Dock.Right);
                row.Children.Add(rm);
            }
            var ipText = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            ipText.Inlines.Add(new System.Windows.Documents.Run(e.Address) { FontWeight = FontWeights.SemiBold });
            ipText.Inlines.Add(new System.Windows.Documents.Run($" /{IPv4.PrefixFromMask(e.MaskValue)}") { Foreground = Ui.Res("Dim") });
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(ipText);
            if (dup) line.Children.Add(Ui.Chip(T("ad.duplicate"), "Live"));
            else if (tent) line.Children.Add(Ui.Chip("…", "Dim"));
            if (linkLocal) line.Children.Add(Ui.Chip(T("ad.linkLocal"), "Dim"));
            line.Children[0].SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
            row.Children.Add(line);
            _workPanel.Children.Add(row);
        }

        var addBtn = Ui.Btn(T("side.addNetwork"), async (_, _) => await AddNetworkManual(), 0, glyph: "");
        addBtn.Margin = new Thickness(0, 10, 0, 0);
        addBtn.HorizontalAlignment = HorizontalAlignment.Left;
        addBtn.IsEnabled = CanModify;
        _workPanel.Children.Add(addBtn);

        var fwd = Ui.Check(T("side.bridge"), a.Config.Forwarding);
        fwd.Margin = new Thickness(0, 12, 0, 2);
        fwd.IsEnabled = CanModify;
        fwd.Click += async (_, _) => await SetBridge(fwd.IsChecked == true);
        _workPanel.Children.Add(fwd);
        var hint = Ui.Text(a.Config.Forwarding ? BridgeHint(a) : T("side.bridgeHint"), 11.5, dim: true);
        hint.Margin = new Thickness(22, 0, 0, 0);
        _workPanel.Children.Add(hint);

        if (IsProtected(a))
        {
            var p = Ui.Text(T("side.protectedHint"), 12);
            p.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            p.Margin = new Thickness(0, 10, 0, 0);
            _workPanel.Children.Add(p);
        }
    }

    private static string BridgeHint(AdapterInfo a)
    {
        var lines = a.Active.Where(x => !IPv4.IsLinkLocal(x.Entry.Ip)).Select(x => Loc.F("side.bridgeGw", x.Entry.Subnet, x.Entry.Address));
        return T("side.bridgeOn") + "\n" + string.Join("\n", lines);
    }

    private void RenderSubnets()
    {
        _subnetsPanel.Children.Clear();
        var seen = _table.SubnetsSeen();
        var mine = _work?.Subnets.ToList() ?? new();
        if (seen.Count == 0) { _subnetsPanel.Children.Add(Ui.Text(T("side.noSubnets"), 12, dim: true)); return; }
        foreach (var (sn, count) in seen.Take(12))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            bool connected = mine.Any(m => m.Overlaps(sn));
            if (connected)
            {
                var ok = Ui.Chip("✓ " + T("side.connected"), "Ok");
                DockPanel.SetDock(ok, Dock.Right);
                row.Children.Add(ok);
            }
            else
            {
                var b = Ui.Btn(T("side.join"), async (_, _) => await JoinSubnet(sn, null), 0, glyph: "");
                b.Padding = new Thickness(8, 2, 8, 2);
                b.Margin = new Thickness(0);
                b.IsEnabled = CanModify;
                DockPanel.SetDock(b, Dock.Right);
                row.Children.Add(b);
            }
            var t = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            t.Inlines.Add(new System.Windows.Documents.Run(sn.ToString()) { FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.SemiBold });
            t.Inlines.Add(new System.Windows.Documents.Run("  " + Loc.F("side.devices", count)) { Foreground = Ui.Res("Dim"), FontSize = 12 });
            row.Children.Add(t);
            _subnetsPanel.Children.Add(row);
        }
    }

    private void RenderProfiles()
    {
        _profilesPanel.Children.Clear();
        var combo = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var p in S.Profiles) combo.Items.Add(p);
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        if (S.Profiles.Count == 0) _profilesPanel.Children.Add(Ui.Text(T("side.noProfiles"), 12, dim: true));
        else _profilesPanel.Children.Add(combo);
        var apply = Ui.Btn(T("side.apply"), async (_, _) => { if (combo.SelectedItem is NetProfile p) await ApplyProfile(p); }, 0, "PrimaryButton");
        apply.IsEnabled = CanModify && S.Profiles.Count > 0;
        var save = Ui.Btn(T("side.saveProfile"), (_, _) => SaveProfile(), 0, glyph: "");
        save.IsEnabled = _work is not null && !App.Demo;
        var del = Ui.IconBtn("", T("side.deleteProfile"), (_, _) =>
        {
            if (combo.SelectedItem is not NetProfile p) return;
            if (Ui.Ask(this, Loc.F("dlg.deleteProfile", p.Name)) != MessageBoxResult.Yes) return;
            S.Profiles.Remove(p); S.Save(); RenderProfiles();
        });
        del.IsEnabled = S.Profiles.Count > 0;
        var row = Ui.HStack(apply, save, del);
        row.Margin = new Thickness(0, 4, 0, 0);
        _profilesPanel.Children.Add(row);
    }

    private void RenderOthers()
    {
        _othersPanel.Children.Clear();
        foreach (var a in _adapters.Where(x => x.Id != _work?.Id))
        {
            var sp = new StackPanel { Margin = new Thickness(0, 3, 0, 5) };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), Fill = Ui.Res(a.Up ? "Ok" : "Dim"), VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(dot);
            head.Children.Add(Ui.Text(a.Name, 13, bold: true));
            if (IsProtected(a)) { var c = Ui.Chip("🔒 " + T("ad.protected"), "Warn"); c.Margin = new Thickness(8, 0, 0, 0); head.Children.Add(c); }
            if (a.HasGateway) { var c = Ui.Chip(T("ad.internet"), "Accent"); c.Margin = new Thickness(6, 0, 0, 0); head.Children.Add(c); }
            sp.Children.Add(head);
            var ips = a.Up ? string.Join(", ", a.Active.Select(x => x.Entry.ToString())) : T("ad.noCable");
            var t = Ui.Text(ips, 12, dim: true);
            t.Margin = new Thickness(16, 2, 0, 0);
            sp.Children.Add(t);
            _othersPanel.Children.Add(sp);
        }
        if (_othersPanel.Children.Count == 0) _othersPanel.Children.Add(Ui.Text("—", dim: true));
    }

    private void UpdateBanner()
    {
        var changed = _store.All();
        _banner.Visibility = changed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (changed.Count > 0) _bannerText.Text = Loc.F("main.changedBanner", string.Join(", ", changed.Select(c => c.Name)));
    }

    // ===================================================================== equipamentos

    private bool FilterDevice(object o)
    {
        if (o is not Device d) return false;
        var f = _filter?.Text?.Trim();
        if (string.IsNullOrEmpty(f)) return true;
        return d.Ip.Contains(f, StringComparison.OrdinalIgnoreCase) || d.Mac.Contains(f, StringComparison.OrdinalIgnoreCase)
            || d.DisplayName.Contains(f, StringComparison.OrdinalIgnoreCase) || d.Vendor.Contains(f, StringComparison.OrdinalIgnoreCase)
            || Ui.KindLabel(d.Kind).Contains(f, StringComparison.OrdinalIgnoreCase) || d.SeenText.Contains(f, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateCount()
    {
        _count.Text = Loc.F("main.count", _view.Count, _devices.Count);
        _empty.Visibility = _devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Merge(Observation o)
    {
        var d = _table.Merge(o);
        if (d is null) return;
        if (o.Source is Seen.Mdns or Seen.Onvif or Seen.Ssdp or Seen.Dhcp && _grid.SelectedItem == d) RenderDetails(d);
    }

    private void Drain()
    {
        int n = 0;
        bool any = false;
        while (n++ < 500 && _incoming.TryDequeue(out var o)) { Merge(o); any = true; }
        if (!any) return;
        _table.UpdateReachable(_work?.Subnets ?? Enumerable.Empty<Subnet>());
        UpdateCount();
        RenderSubnets();
    }

    private int _ticks;
    private void Tick()
    {
        foreach (var d in _devices) d.Touch();
        _ticks++;
        UpdatePassiveText();
        if (_ticks % 5 == 0 && _grid.SelectedItem is Device sel) RenderDetails(sel);
    }

    private void ClearDevices()
    {
        _table.Clear();
        _devices.Clear();
        RenderDetails(null);
        UpdateCount();
        RenderSubnets();
    }

    private void RenderDetails(Device? d)
    {
        _detailsPanel.Children.Clear();
        if (d is null)
        {
            _detailsPanel.Children.Add(Ui.Text(T("details.none"), 13, dim: true));
            return;
        }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel();
        var head = new WrapPanel();
        var ip = Ui.Text(d.HasIp ? d.Ip : T("details.noIp"), 22, bold: true);
        ip.FontFamily = new FontFamily("Consolas");
        ip.Margin = new Thickness(0, 0, 12, 0);
        head.Children.Add(ip);
        var kl = Ui.KindLabel(d.Kind);
        if (kl.Length > 0) head.Children.Add(Ui.Chip(kl, "Accent"));
        head.Children.Add(d.Reachable ? Ui.Chip("✓ " + T("details.reachable"), "Ok") : d.HasIp ? Ui.Chip(T("details.otherNet"), "Warn") : Ui.Chip("DHCP", "Warn"));
        foreach (var s in d.Services) head.Children.Add(Ui.Chip(s, "Dim"));
        if (d.Vlan > 0) head.Children.Add(Ui.Chip("VLAN " + d.Vlan, "Dim"));
        info.Children.Add(head);
        var line2 = string.Join("  ·  ", new[] { d.DisplayName, d.Vendor, d.Mac }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (line2.Length > 0) { var l = Ui.Text(line2, 13); l.Margin = new Thickness(0, 6, 0, 0); info.Children.Add(l); }
        foreach (var note in Notes(d))
        {
            var n = Ui.Text("• " + note, 12.5, dim: true);
            n.Margin = new Thickness(0, 4, 0, 0);
            info.Children.Add(n);
        }
        grid.Children.Add(info);

        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Top, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Right };
        var connect = Ui.Btn(T("dev.connect"), async (_, _) => await Connect(d), 0, "PrimaryButton", "");
        connect.IsEnabled = d.HasIp && !d.Reachable && CanModify;
        if (d.Reachable) connect.ToolTip = T("details.alreadyReachable");
        buttons.Children.Add(connect);
        var web = Ui.Btn(T("dev.openWeb"), (_, _) => OpenWeb(d), 0, glyph: "");
        web.IsEnabled = d.HasIp;
        buttons.Children.Add(web);
        var ping = Ui.Btn("Ping", async (_, _) => await PingDevice(d), 0, glyph: "");
        ping.IsEnabled = d.HasIp;
        buttons.Children.Add(ping);
        buttons.Children.Add(Ui.Btn(T("dev.copyIp"), (_, _) => Copy(d.HasIp ? d.Ip : d.Mac), 0, glyph: ""));
        Grid.SetColumn(buttons, 1);
        grid.Children.Add(buttons);
        _detailsPanel.Children.Add(grid);
    }

    private IEnumerable<string> Notes(Device d)
    {
        if (!d.HasIp) yield return T("note.noIp");
        if (d.Note == "probe") yield return T("note.probe");
        if (d.LooksFor.Length > 0 && d.LooksFor != d.Ip)
            yield return Loc.F(d.Note == "dhcp" ? "note.requested" : "note.looksFor", d.LooksFor);
        if (d.HasIp && !d.Reachable)
        {
            if (IPv4.IsLinkLocal(d.IpSort)) yield return T("note.linkLocal");
            else if (!IPv4.IsPrivate(d.IpSort)) yield return T("note.public");
            yield return Loc.F("note.otherNet", d.SubnetText);
        }
        if (d.Seen.HasFlag(Seen.Traffic) && d.Seen == Seen.Traffic) yield return T("note.trafficOnly");
        yield return Loc.F("note.firstSeen", d.FirstSeen.ToString("HH:mm:ss"), d.SeenText);
    }

    private static string DeviceSummary(Device d)
        => string.Join("\t", new[] { d.Ip, d.DisplayName, d.Vendor, d.Mac, d.SubnetText }.Select(x => x ?? ""));

    private void Copy(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); ShowStatus(Loc.F("status.copied", text)); } catch { }
    }

    private void OpenWeb(Device d)
    {
        if (!d.HasIp) return;
        var url = d.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && d.Url.Contains(d.Ip) && !d.Url.Contains("/onvif/") ? d.Url : $"http://{d.Ip}/";
        if (!d.Reachable) ShowStatus(T("status.notReachableWeb"));
        Ui.OpenUrl(url);
    }

    private async Task PingDevice(Device d)
    {
        if (!d.HasIp) return;
        ShowStatus(Loc.F("status.pinging", d.Ip));
        using var p = new Ping();
        int ok = 0; long total = 0;
        for (int i = 0; i < 4; i++)
        {
            try
            {
                var r = await p.SendPingAsync(d.Ip, 1000);
                if (r.Status == IPStatus.Success) { ok++; total += r.RoundtripTime; }
            }
            catch { }
        }
        var msg = ok > 0 ? Loc.F("status.pingOk", d.Ip, ok, total / ok) : Loc.F("status.pingFail", d.Ip);
        AddLog(msg);
        ShowStatus(msg);
        if (ok > 0) _incoming.Enqueue(new Observation { Ip = d.Ip, Source = Seen.Ping });
    }

    // ===================================================================== procurar

    private void SetBusy(bool busy, string text = "")
    {
        _busy = busy;
        _progressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _progressText.Text = text;
        _progress.Value = 0;
        _scanBtn.IsEnabled = !busy;
        _huntBtn.IsEnabled = !busy;
        _stopBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RenderSide();
    }

    private async Task Scan(bool quiet = false)
    {
        if (_busy || _work is null || App.Demo) return;
        var a = WinNet.Get(_work.Id) ?? _work;
        if (!a.Up) { if (!quiet) Ui.Info(this, T("err.noLink")); return; }
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        SetBusy(true, T("scan.arpTable"));
        try
        {
            ReadArpTable(a);
            var ips = a.Active.Select(x => x.Entry.Address).ToList();
            if (S.ActiveProbes)
            {
                _progressText.Text = T("scan.probes");
                var probe = Probes.Run(ips, o => _incoming.Enqueue(o), 3000, ct);
                await ScanSubnets(a, ct);
                await probe;
            }
            else await ScanSubnets(a, ct);
            ReadArpTable(a);
            if (!quiet) ShowStatus(Loc.F("status.scanDone", _devices.Count));
        }
        catch (OperationCanceledException) { ShowStatus(T("err.cancelled")); }
        catch (Exception ex) { App.Log("SCAN", ex); ShowStatus("⚠ " + ex.Message); }
        finally { SetBusy(false); }
    }

    private async Task ScanSubnets(AdapterInfo a, CancellationToken ct)
    {
        var targets = new List<(Subnet, uint)>();
        foreach (var (e, dup, _) in a.Active)
        {
            if (dup || IPv4.IsLinkLocal(e.Ip)) continue;
            var sn = e.Subnet.Prefix >= 22 ? e.Subnet : Subnet.Of(e.Ip, 0xFFFFFF00);
            if (targets.Any(t => t.Item1 == sn)) continue;
            targets.Add((sn, e.Ip));
        }
        int i = 0;
        foreach (var (sn, src) in targets)
        {
            var label = Loc.F("scan.subnet", sn);
            var baseV = (double)i / targets.Count;
            var prog = new Progress<double>(v => { _progressText.Text = label; _progress.Value = baseV + v / targets.Count; });
            await Arp.Scan(sn, src, S.ScanParallel, o => _incoming.Enqueue(o), prog, ct);
            i++;
        }
    }

    private void ReadArpTable(AdapterInfo a)
    {
        try
        {
            foreach (var (idx, ip, mac) in Arp.Table())
                if (idx == a.IfIndex) _incoming.Enqueue(new Observation { Ip = ip, Mac = mac, Source = Seen.ArpTable });
        }
        catch (Exception ex) { App.Log("ARP TABLE", ex); }
    }

    private async Task Hunt()
    {
        if (_busy || _work is null) return;
        if (App.Demo) return;
        if (!CanModify) { Ui.Info(this, T("err.protected")); return; }
        var a = WinNet.Get(_work.Id) ?? _work;
        if (!a.Up) { Ui.Info(this, T("err.noLink")); return; }
        var list = S.HuntSubnets.Where(h => h.Enabled && Subnet.TryParse(h.Cidr, out _))
            .Select(h => { Subnet.TryParse(h.Cidr, out var sn); return (sn, h.Label); }).ToList();
        if (list.Count == 0) { Ui.Info(this, T("err.huntNothing")); return; }
        var text = Loc.F("dlg.hunt", string.Join("\n", list.Select(x => $"   • {x.sn}  — {x.Label}")));
        if (Ui.Ask(this, text, MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;

        _scanCts = new CancellationTokenSource();
        SetBusy(true, T("hunt.adding"));
        try
        {
            var progress = new Progress<(string Text, double Value)>(p => { _progressText.Text = Loc.F("hunt.progress", p.Text); _progress.Value = p.Value; });
            var r = await _ops.Hunt(a, list, _adapters, S, o => _incoming.Enqueue(o), progress, _scanCts.Token);
            if (!r.Ok) Ui.Info(this, r.Message);
            else ShowStatus(Loc.F("status.huntDone", _table.SubnetsSeen().Count));
        }
        catch (Exception ex) { App.Log("HUNT", ex); Ui.Error(this, ex.Message); }
        finally { SetBusy(false); RefreshAdapters(); }
    }

    // ===================================================================== alterações de rede

    private async Task Connect(Device d)
    {
        if (!d.HasIp)
        {
            Ui.Info(this, T("dlg.noIpDevice"));
            return;
        }
        if (d.Reachable) { ShowStatus(T("details.alreadyReachable")); return; }
        var mask = IPv4.IsLinkLocal(d.IpSort) ? 0xFFFF0000u : 0xFFFFFF00u;
        await JoinSubnet(Subnet.Of(d.IpSort, mask), d);
    }

    private async Task JoinSubnet(Subnet sn, Device? d)
    {
        if (!CanModify) { Ui.Info(this, _work is not null && IsProtected(_work) ? T("err.protected") : T("err.busy")); return; }
        var used = new HashSet<uint>(_table.Devices.Where(x => x.HasIp).Select(x => x.IpSort));
        foreach (var ip in _table.OwnIps) if (IPv4.TryParse(ip, out var v)) used.Add(v);
        var pick = AddressPicker.Pick(sn, used, S.PreferredHostOctet);
        var dlg = new AddIpDialog(this, pick is null ? "" : IPv4.ToText(pick.Value), IPv4.ToText(sn.Mask), d, _adapters, _work!, used);
        if (dlg.ShowDialog() != true) return;
        await AddIp(dlg.Ip, dlg.Mask);
    }

    private async Task AddNetworkManual()
    {
        if (!CanModify) return;
        var used = new HashSet<uint>(_table.Devices.Where(x => x.HasIp).Select(x => x.IpSort));
        var dlg = new AddIpDialog(this, "", "255.255.255.0", null, _adapters, _work!, used);
        if (dlg.ShowDialog() != true) return;
        await AddIp(dlg.Ip, dlg.Mask);
    }

    private async Task AddIp(string ip, string mask)
    {
        if (App.Demo) return;
        var a = WinNet.Get(_work!.Id) ?? _work;
        if (a.Config.Dhcp && a.Active.Any(x => !IPv4.IsLinkLocal(x.Entry.Ip)) && a.Config.Gateways.Count > 0)
        {
            if (Ui.Ask(this, T("dlg.dhcpToStatic")) != MessageBoxResult.Yes) return;
        }
        SetBusy(true, Loc.F("busy.adding", ip));
        try
        {
            var r = await _ops.AddAddress(a, ip, mask);
            if (!r.Ok) Ui.Error(this, Loc.F("err.netsh", r.Message));
            else ShowStatus(Loc.F("status.added", ip));
        }
        finally { SetBusy(false); RefreshAdapters(); }
        if (WinNet.Get(_work.Id) is { Up: true } now) _ = QuickScan(now, Subnet.Of(IPv4.Parse(ip), IPv4.Parse(mask)), IPv4.Parse(ip));
    }

    /// <summary>Depois de entrar numa rede, confirma logo quem lá está.</summary>
    private async Task QuickScan(AdapterInfo a, Subnet sn, uint src)
    {
        if (sn.Prefix < 22) sn = Subnet.Of(src, 0xFFFFFF00);
        try { await Arp.Scan(sn, src, S.ScanParallel, o => _incoming.Enqueue(o), null, CancellationToken.None); }
        catch (Exception ex) { App.Log("QUICKSCAN", ex); }
    }

    private async Task RemoveIp(string ip)
    {
        if (App.Demo) return;
        if (!CanModify) return;
        var a = WinNet.Get(_work!.Id) ?? _work;
        SetBusy(true, Loc.F("busy.removing", ip));
        try
        {
            var r = await _ops.RemoveAddress(a, ip);
            if (!r.Ok) Ui.Error(this, Loc.F("err.netsh", r.Message));
        }
        finally { SetBusy(false); RefreshAdapters(); }
    }

    private async Task SetBridge(bool on)
    {
        if (App.Demo) return;
        if (!CanModify) { RenderWork(); return; }
        if (on && Ui.Ask(this, T("dlg.bridge")) != MessageBoxResult.Yes) { RenderWork(); return; }
        var a = WinNet.Get(_work!.Id) ?? _work;
        SetBusy(true, T("busy.bridge"));
        try
        {
            var r = await _ops.SetForwarding(a, on);
            if (!r.Ok) Ui.Error(this, Loc.F("err.netsh", r.Message));
        }
        finally { SetBusy(false); RefreshAdapters(); }
    }

    private void SaveProfile()
    {
        if (_work is null) return;
        var a = WinNet.Get(_work.Id) ?? _work;
        var addrs = (a.Up ? a.Active.Select(x => x.Entry) : a.Config.Addresses).Where(e => !IPv4.IsLinkLocal(e.Ip)).ToList();
        if (addrs.Count == 0) { Ui.Info(this, T("err.emptyProfile")); return; }
        var name = InputDialog.Ask(this, T("dlg.profileName"), Loc.F("dlg.profileText", string.Join(", ", addrs.Select(x => x.ToString()))), "");
        if (string.IsNullOrWhiteSpace(name)) return;
        S.Profiles.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        S.Profiles.Insert(0, new NetProfile { Name = name.Trim(), Addresses = addrs, Forwarding = a.Config.Forwarding });
        S.Save();
        RenderProfiles();
        ShowStatus(Loc.F("status.profileSaved", name));
    }

    private async Task ApplyProfile(NetProfile p)
    {
        if (App.Demo) return;
        if (!CanModify) return;
        if (Ui.Ask(this, Loc.F("dlg.applyProfile", p.Name, string.Join(", ", p.Addresses.Select(x => x.ToString())), _work!.Name)) != MessageBoxResult.Yes) return;
        var a = WinNet.Get(_work.Id) ?? _work;
        SetBusy(true, Loc.F("busy.profile", p.Name));
        try
        {
            var r = await _ops.ApplyProfile(a, p);
            if (!r.Ok) Ui.Error(this, Loc.F("err.netsh", r.Message));
        }
        finally { SetBusy(false); RefreshAdapters(); }
    }

    private async Task RestoreAll()
    {
        if (App.Demo) return;
        SetBusy(true, T("busy.restoring"));
        try
        {
            var r = await _ops.RestoreAll();
            if (!r.Ok) Ui.Error(this, Loc.F("err.netsh", r.Message));
            else ShowStatus(T("status.restored"));
        }
        finally { SetBusy(false); RefreshAdapters(); }
    }

    // ===================================================================== escuta passiva

    private void RestartPassive()
    {
        if (App.Demo) return;
        _capture.Stop();
        _passiveError = null;
        if (!S.PassiveListen || _work is null) { UpdatePassiveText(); return; }
        _passiveError = _capture.Start(_work.Id);
        if (_passiveError is not null && _passiveError != "npcap") AddLog(Loc.F("log.passiveError", _passiveError));
        UpdatePassiveText();
    }

    private void UpdatePassiveText()
    {
        if (App.Demo) { _passiveText.Text = Loc.F("passive.on", 1834); return; }
        _passiveText.Text = !S.PassiveListen ? T("passive.off")
            : _passiveError == "npcap" ? T("passive.noNpcap")
            : _passiveError is not null ? T("passive.error")
            : _capture.Running ? Loc.F("passive.on", _capture.Packets) : T("passive.off");
        _passiveText.Cursor = _passiveError == "npcap" ? Cursors.Hand : null;
        _passiveText.ToolTip = _passiveError == "npcap" ? T("passive.noNpcapTip") : T("passive.tip");
        _passiveText.MouseLeftButtonUp -= OpenNpcap;
        if (_passiveError == "npcap") _passiveText.MouseLeftButtonUp += OpenNpcap;
    }

    private void OpenNpcap(object sender, MouseButtonEventArgs e) => Ui.OpenUrl("https://npcap.com/#download");

    // ===================================================================== atualizações

    private async Task CheckUpdates(bool manual)
    {
        try
        {
            _update = await UpdateChecker.CheckAsync();
            if (_update is not null)
            {
                _updateBtn.Content = Ui.FollowButton(new TextBlock { Text = Loc.F("update.available", VerText(_update.Version)) });
                _updateBtn.Visibility = Visibility.Visible;
                if (manual && Ui.Ask(this, Loc.F("update.ask", VerText(_update.Version), UpdateChecker.CurrentVersionText)) == MessageBoxResult.Yes)
                    await InstallUpdate();
            }
            else if (manual) Ui.Info(this, Loc.F("update.none", UpdateChecker.CurrentVersionText));
        }
        catch (Exception ex)
        {
            App.Log("UPDATE", ex);
            if (manual) Ui.Error(this, Loc.F("update.failed", ex.Message));
        }
    }

    private async Task InstallUpdate()
    {
        if (_update is null) return;
        if (_ops.HasChanges)
        {
            var ans = Ui.Ask(this, T("dlg.exitRestore"), MessageBoxButton.YesNoCancel);
            if (ans == MessageBoxResult.Cancel) return;
            if (ans == MessageBoxResult.Yes) await _ops.RestoreAll();
        }
        SetBusy(true, T("update.downloading"));
        try
        {
            var prog = new Progress<double>(v => _progress.Value = v);
            var path = await UpdateChecker.DownloadAsync(_update, prog);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, "/SILENT /SP- /NOCANCEL") { UseShellExecute = true });
            SkipExitChecks = true;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            App.Log("UPDATE DL", ex);
            Ui.Error(this, Loc.F("update.failed", ex.Message));
            SetBusy(false);
        }
    }

    private static string VerText(Version v) => $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";

    // ===================================================================== sair

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (SkipExitChecks || App.Demo || _closingChecked) return;
        _scanCts?.Cancel();
        if (!_ops.HasChanges) return;
        bool restore = S.RestoreOnExit switch
        {
            ExitRestore.Always => true,
            ExitRestore.Never => false,
            _ => AskExit(e),
        };
        if (e.Cancel) return;
        if (!restore) return;
        e.Cancel = true;
        await RestoreAll();
        _closingChecked = true;
        Close();
    }

    private bool AskExit(CancelEventArgs e)
    {
        var ans = Ui.Ask(this, T("dlg.exitRestore"), MessageBoxButton.YesNoCancel);
        if (ans == MessageBoxResult.Cancel) { e.Cancel = true; return false; }
        return ans == MessageBoxResult.Yes;
    }

    // ===================================================================== diversos

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5) { _ = Scan(); e.Handled = true; }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { _filter.Focus(); _filter.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Escape && _busy) { _scanCts?.Cancel(); e.Handled = true; }
    }

    public void ShowStatus(string text) => _status.Text = $"{DateTime.Now:HH:mm:ss}  {text}";

    private void AddLog(string line)
    {
        void Do()
        {
            _logLines.Add($"{DateTime.Now:HH:mm:ss}  {line}");
            if (_logLines.Count > 400) _logLines.RemoveAt(0);
            _logList.ScrollIntoView(_logLines[^1]);
        }
        if (Dispatcher.CheckAccess()) Do(); else Dispatcher.BeginInvoke(Do);
    }

    // usados pelo modo de demonstração e pelas capturas de ecrã
    internal void DemoSelect(int index) { if (index < _view.Count) { _grid.SelectedIndex = index; } }
    internal void DemoBanner(bool on) { _banner.Visibility = on ? Visibility.Visible : Visibility.Collapsed; _bannerText.Text = Loc.F("main.changedBanner", "Ethernet 2"); }
    internal void DemoLog(string s) => AddLog(s);
    internal void DemoRefresh() { _table.UpdateReachable(_work?.Subnets ?? Enumerable.Empty<Subnet>()); UpdateCount(); RenderSubnets(); UpdatePassiveText(); }
    internal void DemoEmpty() { ClearDevices(); }
    internal DeviceTable Table => _table;
}
