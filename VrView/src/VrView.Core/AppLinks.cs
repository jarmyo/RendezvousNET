namespace VrView.Core;

/// <summary>
/// What a player intent carries: the videos to play and, for web videos, the HTTP headers (cookies, agent,
/// referrer) the browser used, so the sites accept the requests.
/// </summary>
public static class AppLinks
{
    // Player intent extras: one array entry per video.
    public const string ExtraLocations = "vrview.locations";
    public const string ExtraNames = "vrview.names";
    public const string ExtraSizes = "vrview.sizes";
    public const string ExtraStart = "vrview.start";
    /// <summary>Where to start the first video, in ms (a web video opened at the moment the browser was at).</summary>
    public const string ExtraStartMs = "vrview.startMs";
    public const string ExtraPages = "vrview.pages";
    public const string ExtraKeys = "vrview.keys";
    /// <summary>HTTP headers of each video (cookies, agent, referrer), see <see cref="EncodeHeaders"/>.</summary>
    public const string ExtraHeaders = "vrview.headers";

    /// <summary>Headers as "Name: value" lines (line breaks inside a value are dropped).</summary>
    public static string EncodeHeaders(IEnumerable<KeyValuePair<string, string>> headers) =>
        string.Join("\n", headers
            .Where(h => h.Key.Length > 0 && !h.Key.Contains(':'))
            .Select(h => $"{Clean(h.Key)}: {Clean(h.Value)}"));

    public static Dictionary<string, string> DecodeHeaders(string? text)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? "").Split('\n'))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return headers;
    }

    private static string Clean(string s) => s.Replace("\r", "").Replace("\n", " ").Trim();
}
