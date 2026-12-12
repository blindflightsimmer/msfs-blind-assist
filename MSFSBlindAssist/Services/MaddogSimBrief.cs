using System.Xml;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.Services;

/// <summary>
/// The pilot's latest SimBrief plan in the form the Leonardo Maddog X reads it: SimBrief publishes the company route (.mdr)
/// and the flight folder (.txt) for this aircraft among its FMS downloads, and the tablet and the FMS look for both in
/// <c>%LOCALAPPDATA%\Maddog X Files\Routes</c> as ORIGDEST.mdr and ORIGDEST_ACARS.txt. The Maddog Manager does the same
/// when it has a pilot ID; this uses the SimBrief name already in this app's settings.
/// </summary>
internal static class MaddogSimBrief
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    internal static string RoutesFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Maddog X Files", "Routes");

    /// <summary>The Maddog files of a plan: link and the name to save it under. https on simbrief.com only.</summary>
    internal static IReadOnlyList<(Uri Link, string FileName)> Files(XmlDocument doc)
    {
        string orig = Code(doc, "//origin/icao_code"), dest = Code(doc, "//destination/icao_code");
        string dir = doc.SelectSingleNode("//fms_downloads/directory")?.InnerText.Trim() ?? "";
        var list = new List<(Uri, string)>();
        if (orig.Length != 4 || dest.Length != 4) return list;
        foreach (XmlNode entry in doc.SelectNodes("//fms_downloads/*")!)
        {
            string name = entry.SelectSingleNode("name")?.InnerText ?? "", link = entry.SelectSingleNode("link")?.InnerText.Trim() ?? "";
            // "Leonardo MD80" (mdr) and "Leonardo MD80 (ACARS)" (mda)
            if (link.Length == 0 || !(entry.Name is "mdr" or "mda" || name.Contains("Leonardo", StringComparison.OrdinalIgnoreCase))) continue;
            string full = link.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? link : $"{dir.TrimEnd('/')}/{link.TrimStart('/')}";
            if (!Uri.TryCreate(full, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || !(uri.Host.Equals("simbrief.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".simbrief.com", StringComparison.OrdinalIgnoreCase))) continue;
            string? file = entry.Name == "mda" || uri.AbsolutePath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? $"{orig}{dest}_ACARS.txt"
                : uri.AbsolutePath.EndsWith(".mdr", StringComparison.OrdinalIgnoreCase) ? $"{orig}{dest}.mdr" : null;
            if (file != null && list.All(f => f.Item2 != file)) list.Add((uri, file));
        }
        return list;

        static string Code(XmlDocument d, string path) => new((d.SelectSingleNode(path)?.InnerText ?? "").Where(char.IsAsciiLetterOrDigit).ToArray());
    }

    /// <summary>Downloads the plan; returns the sentence for the pilot.</summary>
    public static async Task<string> FetchAsync(CancellationToken ct)
    {
        string user = Settings.SettingsManager.Current.SimbriefUsername;
        if (string.IsNullOrWhiteSpace(user)) return "No SimBrief name is set. Enter it in this app's settings.";
        if (!Directory.Exists(RoutesFolder)) return "The Maddog X Files folder was not found.";
        var (xml, error) = await SimBriefService.FetchLatestOfpXmlAsync(null, user, ct);
        if (xml == null) return error ?? "SimBrief did not answer.";
        var doc = new XmlDocument { XmlResolver = null };
        doc.LoadXml(xml);
        var files = Files(doc);
        if (files.Count == 0) return "SimBrief's latest plan has no Maddog files.";
        bool route = false, folder = false;
        foreach (var (link, name) in files)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, link);
                request.Headers.UserAgent.ParseAdd("MSFSBlindAssist/1.0");
                using var response = await Http.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode) continue;
                byte[] bytes = await response.Content.ReadAsByteArrayAsync(ct);
                // an error page comes back as HTML with status 200
                if (bytes.Length is 0 or > 8_000_000 || bytes[0] == (byte)'<') continue;
                await File.WriteAllBytesAsync(Path.Combine(RoutesFolder, name), bytes, ct);
                if (name.EndsWith(".mdr", StringComparison.Ordinal)) route = true; else folder = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException) { Log.Warn("maddog", $"SimBrief file {name}: {ex.Message}"); }
        }
        string pair = files[0].FileName[..8];
        return (route, folder) switch
        {
            (false, false) => "The SimBrief files could not be downloaded.",
            (true, true) => $"SimBrief plan {pair[..4]} to {pair[4..]} is ready. Load it into the tablet here, and in the FMS enter company route {pair}.",
            (true, false) => $"Only the route arrived. In the FMS enter company route {pair}.",
            _ => "Only the flight folder arrived. Load it into the tablet here.",
        };
    }
}
