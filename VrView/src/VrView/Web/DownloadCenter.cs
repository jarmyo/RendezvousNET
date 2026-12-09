using Android.App;
using Android.Content;
using Android.Webkit;
using VrView.Core;
using Uri = Android.Net.Uri;

namespace VrView;

/// <summary>
/// The browser's downloads, several at a time (<see cref="DownloadService.MaxParallel"/>), kept while the app runs. They are written straight into a folder
/// of the library by <see cref="DownloadService"/>, so the viewer lists them when they are done.
/// Safe from any thread; <see cref="Changed"/> is raised on the downloading thread.
/// </summary>
internal static class DownloadCenter
{
    private static readonly object Lock = new();
    private static readonly List<DownloadJob> Jobs = [];
    private static readonly Dictionary<int, CancellationTokenSource> Cancels = [];
    private static int _nextId;

    /// <summary>Changes each time a download finishes, so the lists know to read their folder again.</summary>
    public static int Version { get; private set; }

    /// <summary>A download started, moved on or ended.</summary>
    public static event Action? Changed;

    /// <summary>Copies of the downloads, newest first.</summary>
    public static List<DownloadJob> All()
    {
        lock (Lock) return Jobs.AsEnumerable().Reverse().ToList();
    }

    /// <summary>Downloads waiting for a free slot.</summary>
    public static int QueuedCount
    {
        get { lock (Lock) return Jobs.Count(j => j.State == DownloadState.Queued); }
    }

    public static int ActiveCount
    {
        get { lock (Lock) return Jobs.Count(j => j.Active); }
    }

    /// <summary>The running download, for a short line in the browser's bar.</summary>
    public static DownloadJob? Running
    {
        get { lock (Lock) return Jobs.FirstOrDefault(j => j.State == DownloadState.Running); }
    }

    /// <summary>Adds a download into <paramref name="folder"/> and starts the service that does it.</summary>
    public static DownloadJob Enqueue(Context context, string url, string pageUrl, string name, string? mimeType,
        DownloadFolders.Folder folder)
    {
        string headers = AppLinks.EncodeHeaders(WebHeaders.For(context, url, pageUrl));
        DownloadJob job;
        lock (Lock)
        {
            job = new DownloadJob
            {
                Id = ++_nextId, Url = url, PageUrl = pageUrl, Name = name, MimeType = mimeType ?? "",
                TreeUri = folder.Tree, FolderName = folder.Name, Headers = headers,
            };
            Jobs.Add(job);
            Cancels[job.Id] = new CancellationTokenSource();
            // Only the last finished ones are kept in the list.
            var old = Jobs.Where(j => !j.Active).SkipLast(12).ToList();
            foreach (var j in old) Jobs.Remove(j);
        }
        CookieManager.Instance?.Flush();
        DownloadService.Start(context);
        RaiseChanged();
        return job;
    }

    public static void Cancel(int id)
    {
        lock (Lock)
        {
            var job = Jobs.FirstOrDefault(j => j.Id == id);
            if (job is null || !job.Active) return;
            if (job.State == DownloadState.Queued)
            {
                job.State = DownloadState.Cancelled;
                if (Cancels.Remove(id, out var queued)) queued.Dispose();
            }
            else if (Cancels.TryGetValue(id, out var cts)) cts.Cancel();
        }
        RaiseChanged();
    }

    /// <summary>Takes a finished download off the list (the file stays).</summary>
    public static void Forget(int id)
    {
        lock (Lock) Jobs.RemoveAll(j => j.Id == id && !j.Active);
        RaiseChanged();
    }

    internal static (DownloadJob Job, CancellationToken Token)? Next()
    {
        lock (Lock)
        {
            var job = Jobs.FirstOrDefault(j => j.State == DownloadState.Queued);
            if (job is null) return null;
            job.State = DownloadState.Running;
            return (job, Cancels[job.Id].Token);
        }
    }

    internal static void Finished(DownloadJob job)
    {
        lock (Lock)
        {
            if (job.State == DownloadState.Done) Version++;
            if (Cancels.Remove(job.Id, out var cts)) cts.Dispose();
        }
        RaiseChanged();
    }

    internal static void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { Android.Util.Log.Warn("VrView", "Download listener: " + ex.Message); }
    }
}

/// <summary>Library folders the browser can download into: the chosen ones the app may write to.</summary>
internal static class DownloadFolders
{
    public sealed record Folder(string Tree, string Name);

    public static List<Folder> Writable(Context context, AppSettings settings)
    {
        var resolver = context.ContentResolver!;
        var writable = resolver.PersistedUriPermissions.Where(p => p.IsWritePermission).Select(p => p.Uri!.ToString()!).ToHashSet();
        var trees = new List<string>();
        if (settings.LastFolderUri is { } last) trees.Add(last);
        trees.AddRange(settings.RecentFolders);
        return trees.Distinct().Where(writable.Contains)
            .Select(t => new Folder(t, FolderScanner.FolderName(resolver, Uri.Parse(t)!))).ToList();
    }

    /// <summary>Where downloads go now: the folder chosen for them, else the one last opened; null when there is none.</summary>
    public static Folder? Current(Context context, AppSettings settings)
    {
        var all = Writable(context, settings);
        return all.FirstOrDefault(f => f.Tree == settings.DownloadFolderUri) ?? all.FirstOrDefault();
    }

    /// <summary>Makes the next writable folder the download folder; returns it.</summary>
    public static Folder? Cycle(Context context, AppSettings settings)
    {
        var all = Writable(context, settings);
        if (all.Count == 0) return null;
        int i = all.FindIndex(f => f.Tree == (Current(context, settings)?.Tree));
        var next = all[(i + 1) % all.Count];
        settings.DownloadFolderUri = next.Tree;
        return next;
    }
}

/// <summary>Starts downloads from either browser, with the same rules.</summary>
internal static class WebDownloads
{
    /// <summary>
    /// Downloads <paramref name="url"/> into the library's download folder. Returns the message to show, or null when
    /// it cannot be downloaded at all.
    /// </summary>
    public static string Start(Context context, AppSettings settings, string url, string pageUrl, string pageTitle,
        string? contentDisposition, string? mimeType)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return T("This download is made by the page itself and cannot be saved; look for a direct link");
        string name = DownloadNames.FileName(url, contentDisposition, mimeType, pageTitle);
        if (DownloadFolders.Current(context, settings) is not { } folder)
            return T("Choose a folder in VrView's list first: downloads are saved there");
        DownloadCenter.Enqueue(context, url, pageUrl, name, mimeType, folder);
        return F("Downloading “{0}” to {1}", name, folder.Name);
    }
}
