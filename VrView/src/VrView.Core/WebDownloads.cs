using System.Globalization;

namespace VrView.Core;

public enum DownloadState { Queued, Running, Done, Failed, Cancelled }

/// <summary>A file the browser downloads into a folder of the library.</summary>
public sealed class DownloadJob
{
    public int Id { get; init; }
    public string Url { get; init; } = "";
    public string PageUrl { get; init; } = "";
    /// <summary>The file's name in the folder (the download is written as <see cref="DownloadNames.PartName"/> until done).</summary>
    public string Name { get; set; } = "";
    public string MimeType { get; init; } = "";
    /// <summary>The library folder (a Storage Access Framework tree) it goes to, and its name.</summary>
    public string TreeUri { get; init; } = "";
    public string FolderName { get; init; } = "";
    /// <summary>Request headers (cookies, agent, referrer), see <see cref="AppLinks.EncodeHeaders"/>.</summary>
    public string Headers { get; init; } = "";
    public DownloadState State { get; set; }
    /// <summary>Total size in bytes, or -1 while unknown.</summary>
    public long Total { get; set; } = -1;
    public long Done { get; set; }
    public double BytesPerSecond { get; set; }
    public string Error { get; set; } = "";
    /// <summary>The finished file (document address), to play it.</summary>
    public string? Location { get; set; }

    public bool Active => State is DownloadState.Queued or DownloadState.Running;
    public float Fraction => Total > 0 ? Math.Clamp((float)Done / Total, 0f, 1f) : 0f;
}

/// <summary>File names for downloads: from the server's answer or the address, safe for any folder, never repeated.</summary>
public static class DownloadNames
{
    public const string PartSuffix = ".part";

    /// <summary>
    /// The name to save as: the server's (Content-Disposition), else the address's last part, else the page
    /// title; with an extension that matches the type.
    /// </summary>
    public static string FileName(string url, string? contentDisposition, string? mimeType, string? pageTitle = null)
    {
        string name = FromDisposition(contentDisposition) ?? "";
        if (name.Length == 0 && Uri.TryCreate(url, UriKind.Absolute, out var u))
        {
            string path = u.AbsolutePath.TrimEnd('/');
            name = path[(path.LastIndexOf('/') + 1)..];
            try { name = Uri.UnescapeDataString(name); }
            catch (UriFormatException) { }
        }
        // "get.php?id=3" says nothing: a video is named after its page.
        if (!HasRealExtension(name) && !string.IsNullOrWhiteSpace(pageTitle) && IsVideoType(mimeType))
            name = pageTitle!.Trim();
        name = Clean(name);
        if (name.Length == 0) name = "download";
        string ext = ExtensionFor(mimeType);
        string current = Path.GetExtension(name).ToLowerInvariant();
        if (ext.Length > 0 && !HasRealExtension(name))
            name = (ScriptExtensions.Contains(current) ? name[..^current.Length] : name) + ext;
        return name;
    }

    private static readonly string[] ScriptExtensions = [".php", ".asp", ".aspx", ".jsp", ".cgi", ".bin", ".html", ".htm"];

    private static bool HasRealExtension(string name)
    {
        string ext = Path.GetExtension(name).ToLowerInvariant();
        return ext.Length is > 1 and <= 6 && !ScriptExtensions.Contains(ext);
    }

    /// <summary>The file name a Content-Disposition header gives (filename* first, it carries any letter).</summary>
    public static string? FromDisposition(string? header)
    {
        if (string.IsNullOrWhiteSpace(header)) return null;
        string? plain = null;
        foreach (var raw in header.Split(';'))
        {
            string part = raw.Trim();
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            string key = part[..eq].Trim().ToLowerInvariant();
            string value = part[(eq + 1)..].Trim();
            if (key == "filename*")
            {
                // RFC 5987: charset'lang'percent-encoded
                int q = value.IndexOf('\'', value.IndexOf('\'') + 1);
                string encoded = q >= 0 ? value[(q + 1)..] : value;
                try { return Uri.UnescapeDataString(encoded.Trim('"')); }
                catch (UriFormatException) { return encoded.Trim('"'); }
            }
            if (key == "filename") plain = value.Trim('"');
        }
        if (string.IsNullOrWhiteSpace(plain)) return null;
        // Some sites percent-encode the plain name too ("My%20video.mp4"); browsers show it decoded.
        if (!plain.Contains(' ') && plain.Contains('%'))
        {
            try { return Uri.UnescapeDataString(plain); }
            catch (UriFormatException) { }
        }
        return plain;
    }

    /// <summary>A name any folder accepts: no path, no reserved characters, not too long.</summary>
    public static string Clean(string name)
    {
        name = name.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        var chars = name.Select(c => c < ' ' || "<>:\"|?*".Contains(c) ? '_' : c).ToArray();
        name = new string(chars).Trim().TrimStart('.').Trim();
        if (name.Length > 120)
        {
            string ext = Path.GetExtension(name);
            if (ext.Length > 8) ext = "";
            name = name[..(120 - ext.Length)].TrimEnd() + ext;
        }
        return name;
    }

    public static string ExtensionFor(string? mimeType) => (mimeType ?? "").Split(';')[0].Trim().ToLowerInvariant() switch
    {
        "video/mp4" => ".mp4",
        "video/x-m4v" => ".m4v",
        "video/webm" => ".webm",
        "video/quicktime" => ".mov",
        "video/x-matroska" => ".mkv",
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "application/pdf" => ".pdf",
        "application/zip" => ".zip",
        _ => "",
    };

    private static bool IsVideoType(string? mimeType) => (mimeType ?? "").StartsWith("video/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="name"/>, or "name (2).ext", "name (3).ext"… when the folder already has it (or its
    /// unfinished download).
    /// </summary>
    public static string Unique(string name, Func<string, bool> exists)
    {
        bool Taken(string n) => exists(n) || exists(PartName(n));
        if (!Taken(name)) return name;
        string ext = Path.GetExtension(name), stem = name[..^ext.Length];
        for (int i = 2; i < 1000; i++)
        {
            string candidate = $"{stem} ({i}){ext}";
            if (!Taken(candidate)) return candidate;
        }
        return $"{stem} ({Guid.NewGuid():N}){ext}";
    }

    /// <summary>The name while downloading: the library does not list it until it is complete.</summary>
    public static string PartName(string name) => name + PartSuffix;
}

/// <summary>Texts about downloads.</summary>
public static class DownloadText
{
    public static string Size(long bytes) => bytes switch
    {
        < 0 => "?",
        < 1024 * 1024 => string.Format(CultureInfo.InvariantCulture, "{0:0} KB", bytes / 1024.0),
        < 1L << 30 => string.Format(CultureInfo.InvariantCulture, "{0:0.#} MB", bytes / (1024.0 * 1024)),
        _ => string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", bytes / (1024.0 * 1024 * 1024)),
    };

    /// <summary>"45% · 120 MB of 800 MB · 3.2 MB/s", or what happened to it.</summary>
    public static string Status(DownloadJob job) => job.State switch
    {
        DownloadState.Queued => T("Waiting…"),
        DownloadState.Running => Running(job),
        DownloadState.Done => F("Done · {0}", Size(job.Done)),
        DownloadState.Failed => F("Failed: {0}", job.Error),
        _ => T("Cancelled"),
    };

    private static string Running(DownloadJob job)
    {
        string speed = job.BytesPerSecond > 0 ? " · " + Size((long)job.BytesPerSecond) + "/s" : "";
        return job.Total > 0
            ? $"{(int)(job.Fraction * 100)}% · " + F("{0} of {1}", Size(job.Done), Size(job.Total)) + speed
            : Size(job.Done) + speed;
    }
}
