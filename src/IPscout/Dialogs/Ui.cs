using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IPscout.Core.Net;
using IPscout.Core.Util;

namespace IPscout.Dialogs;

/// <summary>Pequenos ajudantes para construir a interface em código, com o tema escuro.</summary>
internal static class Ui
{
    public static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    public static Window Dialog(string title, double w, double h, Window? owner)
    {
        var win = new Window
        {
            Title = title,
            Width = w,
            Height = h,
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = owner is null,
            ResizeMode = ResizeMode.CanResize,
        };
        win.SetResourceReference(FrameworkElement.StyleProperty, "DarkWindow");
        try { win.Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/ipscout.ico")); } catch { }
        return win;
    }

    public static TextBlock Text(string text, double size = 13, bool bold = false, bool dim = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (dim) t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        return t;
    }

    public static TextBlock Glyph(string code, double size = 14)
        => new() { Text = code, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, VerticalAlignment = VerticalAlignment.Center };

    public static Button Btn(string text, RoutedEventHandler click, double minWidth = 90, string? style = null, string? glyph = null)
    {
        var b = new Button { MinWidth = minWidth, Margin = new Thickness(0, 0, 8, 0) };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph is not null)
            sp.Children.Add(FollowButton(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }));
        sp.Children.Add(FollowButton(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }));
        b.Content = sp;
        if (style is not null) b.SetResourceReference(FrameworkElement.StyleProperty, style);
        b.Click += click;
        return b;
    }

    /// <summary>O texto dentro de um botão usa a cor do botão (o estilo geral de TextBlock sobrepunha-se).</summary>
    public static TextBlock FollowButton(TextBlock t)
    {
        t.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1),
        });
        return t;
    }

    /// <summary>Botão só com ícone (ex.: remover), com dica.</summary>
    public static Button IconBtn(string glyph, string tip, RoutedEventHandler click)
    {
        var b = new Button { Content = FollowButton(Glyph(glyph, 11)), Padding = new Thickness(6, 3, 6, 3), ToolTip = tip, MinWidth = 0, Margin = new Thickness(4, 0, 0, 0) };
        b.Click += click;
        return b;
    }

    public static Button Link(string text, RoutedEventHandler click)
    {
        var b = new Button { Content = new TextBlock { Text = text, TextDecorations = TextDecorations.Underline }, Margin = new Thickness(0, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
        b.SetResourceReference(FrameworkElement.StyleProperty, "LinkButton");
        b.Click += click;
        return b;
    }

    public static TextBox Box(string text, double width = double.NaN)
        => new() { Text = text, Width = width, MinHeight = 26 };

    public static CheckBox Check(string text, bool value)
        => new() { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, Margin = new Thickness(0, 4, 0, 4) };

    /// <summary>Linha "rótulo : controlo".</summary>
    public static Grid Row(string label, UIElement control, double labelWidth = 240)
    {
        var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = Text(label);
        Grid.SetColumn(l, 0);
        Grid.SetColumn(control, 1);
        g.Children.Add(l);
        g.Children.Add(control);
        return g;
    }

    public static StackPanel HStack(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static StackPanel VStack(double margin = 16)
        => new() { Margin = new Thickness(margin) };

    /// <summary>Caixa com título (estilo "cartão").</summary>
    public static Border Card(string title, UIElement content, string? glyph = null)
    {
        var sp = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        if (glyph is not null)
        {
            var g = Glyph(glyph, 13);
            g.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            g.Margin = new Thickness(0, 0, 8, 0);
            head.Children.Add(g);
        }
        var t = Text(title.ToUpperInvariant(), 11, bold: true, dim: true);
        head.Children.Add(t);
        sp.Children.Add(head);
        sp.Children.Add(content);
        var b = new Border { Child = sp, Padding = new Thickness(14), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 12) };
        b.SetResourceReference(Border.BackgroundProperty, "Panel");
        b.SetResourceReference(Border.BorderBrushProperty, "Line");
        return b;
    }

    /// <summary>Etiqueta colorida pequena.</summary>
    public static Border Chip(string text, string fgKey = "Accent", string? bgKey = null)
    {
        var t = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold };
        t.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        var b = new Border { Child = t, Padding = new Thickness(7, 2, 7, 2), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(Border.BorderBrushProperty, fgKey);
        if (bgKey is not null) b.SetResourceReference(Border.BackgroundProperty, bgKey);
        return b;
    }

    /// <summary>Rodapé com botões alinhados à direita.</summary>
    public static Border Footer(params Button[] buttons)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var b in buttons) p.Children.Add(b);
        var border = new Border { Padding = new Thickness(16, 10, 8, 10), Child = p, BorderThickness = new Thickness(0, 1, 0, 0) };
        border.SetResourceReference(Border.BackgroundProperty, "Panel");
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        return border;
    }

    /// <summary>Corpo com rodapé fixo em baixo.</summary>
    public static DockPanel Layout(UIElement body, Border footer)
    {
        var d = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        d.Children.Add(footer);
        d.Children.Add(body);
        return d;
    }

    public static ScrollViewer Scroll(UIElement content)
        => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public static Image Logo(double size)
        => new() { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")), Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };

    public static string KindLabel(DeviceKind k) => k switch
    {
        DeviceKind.Camera => T("kind.camera"),
        DeviceKind.Audio => T("kind.audio"),
        DeviceKind.Video => T("kind.video"),
        DeviceKind.Projector => T("kind.projector"),
        DeviceKind.Lighting => T("kind.lighting"),
        DeviceKind.Network => T("kind.network"),
        DeviceKind.Computer => T("kind.computer"),
        DeviceKind.Phone => T("kind.phone"),
        _ => "",
    };

    public static MessageBoxResult Ask(Window? owner, string text, MessageBoxButton buttons = MessageBoxButton.YesNo, MessageBoxImage img = MessageBoxImage.Question)
        => owner is null ? MessageBox.Show(text, "IPscout", buttons, img) : MessageBox.Show(owner, text, "IPscout", buttons, img);

    public static void Info(Window? owner, string text) => Ask(owner, text, MessageBoxButton.OK, MessageBoxImage.Information);
    public static void Error(Window? owner, string text) => Ask(owner, text, MessageBoxButton.OK, MessageBoxImage.Warning);

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { App.Log("URL", ex); }
    }

    public static string T(string key) => Loc.T(key);
}
