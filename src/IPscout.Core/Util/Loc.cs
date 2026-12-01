namespace IPscout.Core.Util;

/// <summary>Textos da app em português (PT) e inglês (EN).</summary>
public static partial class Loc
{
    public static string Language { get; set; } = "pt";
    public static bool English => Language == "en";

    public static string T(string key)
    {
        var dict = English ? En : Pt;
        if (dict.TryGetValue(key, out var v)) return v;
        if (Pt.TryGetValue(key, out var p)) return p;
        return key;
    }

    public static string F(string key, params object[] args) => string.Format(T(key), args);

    /// <summary>Todas as chaves existem nas duas línguas? (usado nos testes)</summary>
    public static IEnumerable<string> MissingInEnglish() => Pt.Keys.Where(k => !En.ContainsKey(k));
    public static IEnumerable<string> MissingInPortuguese() => En.Keys.Where(k => !Pt.ContainsKey(k));
}
