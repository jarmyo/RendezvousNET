using System.Diagnostics;

namespace VrCut.Services;

/// <summary>
/// VrCut's temporary folders: one per running window (<c>vrcut-&lt;process id&gt;</c> in the system's temp
/// folder), deleted when the window closes. A forced quit leaves its folder behind; those are found by
/// their process no longer running.
/// </summary>
public static class TempFiles
{
    private const string Prefix = "vrcut-";

    public static string FolderFor(int processId) => Path.Combine(Path.GetTempPath(), Prefix + processId);

    /// <summary>Folders of VrCut windows that are no longer open.</summary>
    public static List<string> Leftovers()
    {
        var result = new List<string>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(Path.GetTempPath(), Prefix + "*"))
            {
                if (!int.TryParse(Path.GetFileName(dir)[Prefix.Length..], out int pid) || pid == Environment.ProcessId)
                    continue;
                if (!IsRunning(pid))
                    result.Add(dir);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result;
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Total size of the files in a folder (0 when it does not exist).</summary>
    public static long SizeOf(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Deletes a folder; false when something in it could not be deleted (a file still in use).</summary>
    public static bool TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
