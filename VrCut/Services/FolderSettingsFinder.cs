using Core = VrView.Core;

namespace VrCut.Services;

public static class FolderSettingsFinder
{
    /// <summary>The nearest vrview.json in the folder or above it, with the folder's path relative to it.</summary>
    public static async Task<(string Folder, string Relative, Core.FolderSettings Settings)?> FindAsync(string folder, bool onPhone, string tempDir)
    {
        var candidates = new List<(string Folder, string Relative)>();
        string relative = "";
        string? current = folder;
        for (int level = 0; current is not null && level < 8; level++)
        {
            candidates.Add((current, relative));
            string name;
            string? parent;
            if (onPhone)
            {
                string trimmed = current.TrimEnd('/');
                int slash = trimmed.LastIndexOf('/');
                name = trimmed[(slash + 1)..];
                parent = trimmed.Length == 0 ? null : slash > 0 ? trimmed[..slash] : "/";
            }
            else
            {
                string trimmed = Path.TrimEndingDirectorySeparator(current);
                name = Path.GetFileName(trimmed); // empty at the disk's root
                parent = name.Length == 0 ? null : Directory.GetParent(trimmed)?.FullName;
            }
            if (name.Length == 0) break;
            relative = relative.Length == 0 ? name : name + "/" + relative;
            current = parent;
        }

        string JsonOf(string dir) => onPhone
            ? dir.TrimEnd('/') + "/" + Core.FolderSettings.FileName
            : Path.Combine(dir, Core.FolderSettings.FileName);
        var existing = onPhone
            ? await AdbService.ExistingFilesAsync(candidates.Select(c => JsonOf(c.Folder)))
            : candidates.Select(c => JsonOf(c.Folder)).Where(File.Exists).ToHashSet();
        foreach (var (dir, rel) in candidates)
        {
            string json = JsonOf(dir);
            if (!existing.Contains(json))
                continue;
            string text = onPhone
                ? await AdbService.ReadTextAsync(json, tempDir)
                : await File.ReadAllTextAsync(json);
            return (dir, rel, Core.FolderSettings.Parse(text));
        }
        return null;
    }
}
