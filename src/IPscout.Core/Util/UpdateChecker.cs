using System.Net.Http.Headers;
using System.Text.Json;

namespace IPscout.Core.Util;

public sealed record UpdateInfo(Version Version, string Tag, string Notes, string InstallerUrl, string InstallerName);

/// <summary>Verifica a última release no GitHub (NunesDanielPT/ipscout).</summary>
public static class UpdateChecker
{
    public const string Owner = "NunesDanielPT";
    public const string Repo = "ipscout";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("IPscout", "1.0"));
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return c;
    }

    public static Version CurrentVersion =>
        typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(1, 0, 0);

    public static string CurrentVersionText
    {
        get { var v = CurrentVersion; return $"{v.Major}.{v.Minor}.{v.Build}"; }
    }

    /// <summary>Devolve a release se for mais recente do que esta versão, senão null.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        var url = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";
        using var res = await Http.GetAsync(url, ct).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // ainda sem releases
        res.EnsureSuccessStatusCode();
        await using var stream = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        return Parse(doc.RootElement, CurrentVersion);
    }

    public static UpdateInfo? Parse(JsonElement root, Version current)
    {
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!TryParseVersion(tag, out var v)) return null;
        if (Normalize(v) <= Normalize(current)) return null;
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return new UpdateInfo(v, tag, notes, a.GetProperty("browser_download_url").GetString() ?? "", name);
        }
        return null;
    }

    public static bool TryParseVersion(string tag, out Version v)
        => Version.TryParse(tag.TrimStart('v', 'V').Split('-')[0], out v!);

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var path = Path.Combine(Path.GetTempPath(), info.InstallerName);
        using var res = await Http.GetAsync(info.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        var total = res.Content.Headers.ContentLength ?? -1;
        await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = File.Create(path);
        var buf = new byte[81920];
        long done = 0; int n;
        while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            if (total > 0) progress?.Report((double)done / total);
        }
        return path;
    }
}
