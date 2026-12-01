using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IPscout.Core.Util;

namespace IPscout.Dialogs;

/// <summary>Tutorial inicial: o que o IPscout faz e como se usa, em 6 passos.</summary>
public sealed class TutorialWindow
{
    private readonly Window _win;
    private readonly ContentControl _page = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private Button _back = null!, _next = null!;
    private CheckBox _again = null!;
    private int _index;

    public bool LanguageChanged { get; private set; }

    private sealed record Step(string Glyph, string TitleKey, string TextKey, string[] Bullets);

    private static readonly Step[] Steps =
    {
        new("", "tut.1.title", "tut.1.text", new[] { "tut.1.b1", "tut.1.b2", "tut.1.b3" }),
        new("", "tut.2.title", "tut.2.text", new[] { "tut.2.b1", "tut.2.b2", "tut.2.b3" }),
        new("", "tut.3.title", "tut.3.text", new[] { "tut.3.b1", "tut.3.b2", "tut.3.b3", "tut.3.b4" }),
        new("", "tut.4.title", "tut.4.text", new[] { "tut.4.b1", "tut.4.b2", "tut.4.b3" }),
        new("", "tut.5.title", "tut.5.text", new[] { "tut.5.b1", "tut.5.b2", "tut.5.b3" }),
        new("", "tut.6.title", "tut.6.text", new[] { "tut.6.b1", "tut.6.b2", "tut.6.b3" }),
    };

    public static int Count => Steps.Length;
    private static string T(string k) => Loc.T(k);

    public TutorialWindow(Window? owner, int start = 0)
    {
        _win = Ui.Dialog(T("tut.window"), 760, 560, owner);
        _win.ResizeMode = ResizeMode.NoResize;
        _index = start;
        Build();
    }

    private void Build()
    {
        _back = Ui.Btn(T("tut.back"), (_, _) => Go(_index - 1), 100, glyph: "");
        _next = Ui.Btn(T("tut.next"), (_, _) => { if (_index < Steps.Length - 1) Go(_index + 1); else _win.Close(); }, 130, "PrimaryButton");
        _next.IsDefault = true;
        _again = Ui.Check(T("tut.showAgain"), App.Settings.ShowTutorialOnStartup);
        _again.Click += (_, _) => { App.Settings.ShowTutorialOnStartup = _again.IsChecked == true; if (!App.Demo) App.Settings.Save(); };

        var footer = new DockPanel();
        var buttons = Ui.HStack(_back, _next);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        _dots.Margin = new Thickness(0, 0, 18, 0);
        footer.Children.Add(Ui.HStack(_dots, _again));
        var fb = new Border { Child = footer, Padding = new Thickness(20, 12, 12, 12), BorderThickness = new Thickness(0, 1, 0, 0) };
        fb.SetResourceReference(Border.BackgroundProperty, "Panel");
        fb.SetResourceReference(Border.BorderBrushProperty, "Line");

        var d = new DockPanel();
        DockPanel.SetDock(fb, Dock.Bottom);
        d.Children.Add(fb);
        d.Children.Add(_page);
        _win.Content = d;
        Go(_index);
    }

    private void Go(int i)
    {
        _index = Math.Clamp(i, 0, Steps.Length - 1);
        var s = Steps[_index];
        _win.Title = $"{T("tut.window")} · {_index + 1}/{Steps.Length}";

        var grid = new Grid { Margin = new Thickness(36, 30, 36, 20) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ícone
        FrameworkElement icon;
        if (s.Glyph.Length == 0) icon = Ui.Logo(120);
        else
        {
            var g = new Grid { Width = 110, Height = 110 };
            var c = new Ellipse { StrokeThickness = 3 };
            c.SetResourceReference(Shape.StrokeProperty, "Accent");
            c.SetResourceReference(Shape.FillProperty, "AccentSoft");
            g.Children.Add(c);
            var gl = Ui.Glyph(s.Glyph, 46);
            gl.HorizontalAlignment = HorizontalAlignment.Center;
            gl.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            g.Children.Add(gl);
            icon = g;
        }
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(0, 6, 0, 0);
        grid.Children.Add(icon);

        var text = new StackPanel();
        var step = Ui.Text(Loc.F("tut.step", _index + 1, Steps.Length).ToUpperInvariant(), 11, bold: true);
        step.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        text.Children.Add(step);
        var title = Ui.Text(T(s.TitleKey), 24, bold: true);
        title.Margin = new Thickness(0, 4, 0, 10);
        text.Children.Add(title);
        text.Children.Add(Ui.Text(T(s.TextKey), 14));
        var list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var b in s.Bullets)
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var dot = Ui.Glyph("", 12);
            dot.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            dot.Margin = new Thickness(0, 2, 10, 0);
            dot.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(dot);
            row.Children.Add(Ui.Text(T(b), 13.5, dim: true));
            list.Children.Add(row);
        }
        text.Children.Add(list);

        if (_index == 0)
        {
            var lang = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
            lang.Children.Add(Ui.Text(T("tut.language") + "  ", 13, dim: true));
            var pt = Ui.Btn("Português", (_, _) => SetLang("pt"), 0, Loc.Language == "pt" ? "PrimaryButton" : null);
            var en = Ui.Btn("English", (_, _) => SetLang("en"), 0, Loc.Language == "en" ? "PrimaryButton" : null);
            lang.Children.Add(pt);
            lang.Children.Add(en);
            text.Children.Add(lang);
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        _page.Content = grid;

        _dots.Children.Clear();
        for (int k = 0; k < Steps.Length; k++)
        {
            var e = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0) };
            e.SetResourceReference(Shape.FillProperty, k == _index ? "Accent" : "Line");
            _dots.Children.Add(e);
        }
        _back.IsEnabled = _index > 0;
        ((TextBlock)((StackPanel)_next.Content).Children[^1]).Text = _index == Steps.Length - 1 ? T("tut.start") : T("tut.next");
    }

    private void SetLang(string lang)
    {
        if (Loc.Language == lang) return;
        Loc.Language = lang;
        App.Settings.Language = lang;
        if (!App.Demo) App.Settings.Save();
        LanguageChanged = true;
        _win.Title = T("tut.window");
        Build();
    }

    public void ShowDialog() => _win.ShowDialog();
    internal Window Window => _win;
    internal void GoTo(int i) => Go(i);
}
