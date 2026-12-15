namespace VrCut.Services;

public sealed record RemoteEntry(string Name, string FullPath, bool IsFolder, long Size, DateTime Modified);

public static class AdbService
{
    public static bool IsAvailable => ProcessRunner.Find("adb") is not null;

    /// <summary>Returns the serial of the first authorized device, or null.</summary>
    public static async Task<string?> GetDeviceAsync()
    {
        string text = await ProcessRunner.RunAsync("adb", ["devices"]);
        foreach (var line in text.Split('\n').Skip(1))
        {
            var parts = line.Split('\t', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[1] == "device")
                return parts[0];
        }
        return null;
    }

    public static async Task<List<RemoteEntry>> ListAsync(string folder)
    {
        folder = folder.TrimEnd('/');
        // stat with a glob gives type, size, mtime and name in one round-trip; an empty folder just returns nothing.
        string cmd = $"stat -c '%F|%s|%Y|%n' {Quote(folder)}/*";
        string text = await ProcessRunner.RunAsync("adb", ["shell", cmd], allowFailure: true);

        return ParseStat(text).ToList();
    }

    /// <summary>Type, size and date of the given files (missing ones are left out), a few at a time.</summary>
    public static async Task<List<RemoteEntry>> StatAsync(IEnumerable<string> paths)
    {
        var result = new List<RemoteEntry>();
        foreach (var chunk in paths.Chunk(40))
        {
            string cmd = "stat -c '%F|%s|%Y|%n' " + string.Join(' ', chunk.Select(Quote));
            string text = await ProcessRunner.RunAsync("adb", ["shell", cmd], allowFailure: true);
            result.AddRange(ParseStat(text));
        }
        return result;
    }

    private static IEnumerable<RemoteEntry> ParseStat(string text)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('|', 4);
            if (parts.Length != 4 || !long.TryParse(parts[1], out var size) || !long.TryParse(parts[2], out var mtime))
                continue;
            string path = parts[3];
            var modified = DateTimeOffset.FromUnixTimeSeconds(mtime).LocalDateTime;
            yield return new RemoteEntry(path[(path.LastIndexOf('/') + 1)..], path, parts[0] == "directory", size, modified);
        }
    }

    public static async Task RenameAsync(string path, string newName)
    {
        string target = path[..(path.LastIndexOf('/') + 1)] + newName;
        string exists = await ProcessRunner.RunAsync("adb", ["shell", $"[ -e {Quote(target)} ] && echo yes"], allowFailure: true);
        if (exists.Trim() == "yes")
            throw new IOException($"Ya existe un archivo llamado '{newName}' en el teléfono.");
        await ProcessRunner.RunAsync("adb", ["shell", $"mv {Quote(path)} {Quote(target)}"]);
        await ScanAsync(path);
        await ScanAsync(target);
    }

    public static async Task DeleteAsync(string path)
    {
        await ProcessRunner.RunAsync("adb", ["shell", $"rm -f {Quote(path)}"]);
        await ScanAsync(path);
    }

    /// <summary>Brings a file from the phone and checks that it arrived whole.</summary>
    public static async Task PullAsync(string remote, string local, CancellationToken ct)
    {
        await ProcessRunner.RunAsync("adb", ["pull", remote, local], ct: ct);
        await CheckSameSizeAsync(remote, local, "La copia del teléfono llegó incompleta");
    }

    private static async Task CheckSameSizeAsync(string remote, string local, string problem)
    {
        long there = (await StatAsync([remote])).FirstOrDefault()?.Size ?? -1, here = new FileInfo(local).Length;
        if (there != here)
            throw new IOException($"{problem} ({here} bytes en la computadora, {there} en el teléfono).");
    }

    public static async Task PushAsync(string local, string remote, CancellationToken ct)
    {
        await ProcessRunner.RunAsync("adb", ["push", local, remote], ct: ct);
        await ScanAsync(remote);
    }

    /// <summary>
    /// Replaces a file on the phone: sends the new one next to it under a hidden name and then renames it over
    /// the original, so an interrupted transfer never leaves a broken video.
    /// </summary>
    public static async Task ReplaceAsync(string local, string remote, CancellationToken ct)
    {
        int slash = remote.LastIndexOf('/');
        string part = remote[..(slash + 1)] + ".vrcut-" + remote[(slash + 1)..] + ".part";
        try
        {
            await ProcessRunner.RunAsync("adb", ["push", local, part], ct: ct);
            await CheckSameSizeAsync(part, local, "El video no llegó completo al teléfono");
            await ProcessRunner.RunAsync("adb", ["shell", $"mv -f {Quote(part)} {Quote(remote)}"]);
        }
        catch
        {
            await ProcessRunner.RunAsync("adb", ["shell", $"rm -f {Quote(part)}"], allowFailure: true);
            throw;
        }
        await ScanAsync(remote);
    }

    /// <summary>Free space where <paramref name="folder"/> is, in bytes, or -1 when unknown.</summary>
    public static async Task<long> FreeBytesAsync(string folder)
    {
        string text = await ProcessRunner.RunAsync("adb", ["shell", $"df -k {Quote(folder)}"], allowFailure: true);
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault();
        var parts = line?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts is { Length: >= 4 } && long.TryParse(parts[3], out var kb) ? kb * 1024 : -1;
    }

    /// <summary>Which of the given files exist on the phone (one round-trip).</summary>
    public static async Task<HashSet<string>> ExistingFilesAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        if (list.Count == 0)
            return [];
        string cmd = "for f in " + string.Join(' ', list.Select(Quote)) + "; do [ -f \"$f\" ] && echo \"$f\"; done";
        string text = await ProcessRunner.RunAsync("adb", ["shell", cmd], allowFailure: true);
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToHashSet();
    }

    /// <summary>Reads a small text file from the phone.</summary>
    public static async Task<string> ReadTextAsync(string remote, string tempDir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(tempDir);
        string local = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            await ProcessRunner.RunAsync("adb", ["pull", remote, local], ct: ct);
            return await File.ReadAllTextAsync(local, ct);
        }
        finally
        {
            File.Delete(local);
        }
    }

    /// <summary>Writes a small text file on the phone (UTF-8 without BOM).</summary>
    public static async Task WriteTextAsync(string remote, string text, string tempDir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(tempDir);
        string local = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            await File.WriteAllTextAsync(local, text, new System.Text.UTF8Encoding(false), ct);
            await ProcessRunner.RunAsync("adb", ["push", local, remote], ct: ct);
        }
        finally
        {
            File.Delete(local);
        }
    }

    // Keeps the phone's media index (used by many VR players) in sync with added, renamed or removed files.
    private static Task ScanAsync(string remote) =>
        ProcessRunner.RunAsync("adb",
            ["shell", $"am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d {Quote("file://" + remote)}"],
            allowFailure: true);

    private static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";
}
