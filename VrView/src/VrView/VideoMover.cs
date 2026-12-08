using Android.Content;
using Android.Provider;
using VrView.Core;
using Uri = Android.Net.Uri;

namespace VrView;

/// <summary>
/// Moves a video to another folder of the chosen one: a rename on the phone (nothing is copied), and its data
/// in vrview.json goes along. Used by the player and by the phone's list.
/// </summary>
internal static class VideoMover
{
    /// <summary>Where <paramref name="item"/> can go: the chosen folder's name and its folders, without the video's own.</summary>
    public sealed record Options(string RootName, string SourceId, List<(string Path, string Id)> Folders);

    /// <summary>Null when the video is not inside a chosen folder (or its folder cannot be found).</summary>
    public static Options? For(ContentResolver resolver, MediaItem item)
    {
        if (MediaUtil.TreeOf(item.Location) is not { } tree) return null;
        var treeUri = Uri.Parse(tree)!;
        string here = FolderSettings.FolderOf(item.Name);
        var all = FolderScanner.Folders(resolver, treeUri);
        string? sourceId = all.FirstOrDefault(f => f.Path == here).Id;
        if (sourceId is null) return null;
        return new Options(FolderScanner.FolderName(resolver, treeUri), sourceId, all.Where(f => f.Path != here).ToList());
    }

    /// <summary>The folder's name as shown ("" is the chosen folder itself).</summary>
    public static string Label(Options o, string folder) => folder.Length == 0 ? o.RootName : folder;

    /// <summary>
    /// Moves the file and its remembered data. Returns the moved item; throws <see cref="InvalidOperationException"/>
    /// when the folder already has a file with that name, or a Java exception when the phone refuses.
    /// </summary>
    public static MediaItem Move(ContentResolver resolver, VideoStore store, AppSettings settings, MediaItem item, Options o, int index)
    {
        var (folder, folderId) = o.Folders[index];
        var treeUri = Uri.Parse(MediaUtil.TreeOf(item.Location)!)!;
        string name = System.IO.Path.GetFileName(item.Name);
        if (FolderScanner.HasChild(resolver, treeUri, folderId, name))
            throw new InvalidOperationException(F("There is already a video with that name in {0}", Label(o, folder)));
        var moved = DocumentsContract.MoveDocument(resolver, Uri.Parse(item.Location)!,
            DocumentsContract.BuildDocumentUriUsingTree(treeUri, o.SourceId)!,
            DocumentsContract.BuildDocumentUriUsingTree(treeUri, folderId)!) ?? throw new Java.IO.IOException(name);
        string newName = FolderSettings.JoinPath(folder, name);
        store.MoveVideo(item, newName);
        var newItem = item with { Location = moved.ToString()!, Name = newName };
        if (settings.LastVideoUri == item.Location)
        {
            settings.LastVideoUri = newItem.Location;
            settings.LastVideoName = newItem.Name;
        }
        VideoTrash.Changed();
        return newItem;
    }
}
