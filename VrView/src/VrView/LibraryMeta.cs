using System.Collections.Concurrent;
using Android.Content;
using Android.Media;
using VrView.Core;
using Uri = Android.Net.Uri;

namespace VrView;

/// <summary>
/// Frame size and spherical metadata of library videos, read once in the background and kept in the app
/// cache, so the list, its filters and the library in the headset show the format the player will use —
/// also for files whose name has no tags, such as videos downloaded from the web.
/// </summary>
internal static class LibraryMeta
{
    public readonly record struct Facts(int Width, int Height, VideoFormat? Metadata);

    private static readonly ConcurrentDictionary<string, Facts> Known = new();
    private static string? _dir;
    private static readonly object LoadGate = new();

    /// <summary>What is known about the video, or null when it has not been read yet.</summary>
    public static Facts? Get(string location)
    {
        EnsureLoaded(Android.App.Application.Context);
        return Known.TryGetValue(location, out var f) ? f : null;
    }

    /// <summary>Reads the facts of a local video if not known yet. Slow: call it off the UI thread.</summary>
    /// <returns>True when the facts were read now (so the format shown may change).</returns>
    public static bool Read(Context context, string location)
    {
        EnsureLoaded(context);
        if (Known.ContainsKey(location)) return false;
        int width = 0, height = 0;
        try
        {
            using var r = new MediaMetadataRetriever();
            r.SetDataSource(context, Uri.Parse(location)!);
            int.TryParse(r.ExtractMetadata(MetadataKey.VideoWidth), out width);
            int.TryParse(r.ExtractMetadata(MetadataKey.VideoHeight), out height);
            // Rotated phone videos report the stored size.
            if (r.ExtractMetadata(MetadataKey.VideoRotation) is "90" or "270") (width, height) = (height, width);
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or ArgumentException) { }
        var metadata = MediaInfoReader.FormatOf(MediaInfoReader.ReadSpherical(context, location), width, height);
        var facts = new Facts(width, height, metadata);
        Known[location] = facts;
        try
        {
            File.WriteAllText(PathFor(location), $"{width};{height};{metadata?.Serialize() ?? ""}\n{location}");
        }
        catch (IOException) { }
        return true;
    }

    private static void EnsureLoaded(Context context)
    {
        if (_dir is not null) return;
        lock (LoadGate)
        {
            if (_dir is not null) return;
            string dir = Path.Combine(context.CacheDir!.AbsolutePath, "library", "meta");
            try
            {
                Directory.CreateDirectory(dir);
                foreach (var file in Directory.EnumerateFiles(dir, "*.txt"))
                {
                    // "<location hash>.txt" holds "width;height;format" and the location on the second line.
                    var lines = File.ReadAllLines(file);
                    if (lines.Length < 2) continue;
                    var parts = lines[0].Split(';', 3);
                    if (parts.Length < 3 || !int.TryParse(parts[0], out int w) || !int.TryParse(parts[1], out int h)) continue;
                    Known[lines[1]] = new Facts(w, h, VideoFormat.TryParse(parts[2]));
                }
            }
            catch (IOException) { }
            _dir = dir;
        }
    }

    private static string PathFor(string location) =>
        Path.Combine(_dir!, Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(location))) + ".txt");
}
