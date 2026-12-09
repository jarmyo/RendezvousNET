using System.Diagnostics;
using System.Net;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Webkit;
using VrView.Core;
using Uri = Android.Net.Uri;

namespace VrView;

/// <summary>
/// Downloads the browser's files one after the other, straight into a library folder (Storage Access
/// Framework). It runs in the foreground with a notification, so a long video keeps downloading with the
/// screen off or in another app. The file is written as "name.part" and renamed when complete, so the
/// library never lists half a video. A dropped connection is resumed where it stopped.
/// </summary>
[Service(Exported = false, Name = "net.rendezvous.vrview.DownloadService", ForegroundServiceType = ForegroundService.TypeDataSync)]
public class DownloadService : Service
{
    private const string Channel = "downloads";
    private const int ProgressId = 41, DoneIdBase = 1000;
    private const int MaxAttempts = 6, MaxRedirects = 10;
    private readonly object _gate = new();
    /// <summary>Downloads that run at the same time; more wait in the queue.</summary>
    public const int MaxParallel = 3;
    private int _workers;
    private int _lastStartId;
    private PowerManager.WakeLock? _wake;
    private Android.Net.Wifi.WifiManager.WifiLock? _wifi;
    private NotificationManager _notifications = null!;
    private long _lastNotify;

    public static void Start(Context context)
    {
        var intent = new Intent(context, typeof(DownloadService));
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26)) context.StartForegroundService(intent);
            else context.StartService(intent);
        }
        catch (Java.Lang.Exception ex)
        {
            // Not allowed now (the app is in the background): the download waits for the next start.
            Android.Util.Log.Warn("VrView", "Download service: " + ex.Message);
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        _notifications = (NotificationManager)GetSystemService(NotificationService)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            _notifications.CreateNotificationChannel(new NotificationChannel(Channel, T("Downloads"), NotificationImportance.Low));
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        // Starting and stopping are decided under one lock, so a download added just as the last one ends is not lost.
        lock (_gate)
        {
            _lastStartId = startId;
            var note = Progress();
            if (OperatingSystem.IsAndroidVersionAtLeast(29)) StartForeground(ProgressId, note, ForegroundService.TypeDataSync);
            else StartForeground(ProgressId, note);
            // One worker per waiting download, up to MaxParallel; each takes downloads until the queue is empty.
            int wanted = Math.Min(MaxParallel, _workers + DownloadCenter.QueuedCount);
            if (_workers == 0 && wanted > 0) HoldLocks(true);
            while (_workers < wanted)
            {
                _workers++;
                Task.Run(Work);
            }
            if (_workers == 0) Stop();
        }
        return StartCommandResult.NotSticky;
    }

    /// <summary>Called under <see cref="_gate"/> when no worker is left.</summary>
    private void Stop()
    {
        HoldLocks(false);
        if (OperatingSystem.IsAndroidVersionAtLeast(24)) StopForeground(StopForegroundFlags.Remove);
        StopSelfResult(_lastStartId);
    }

    public override void OnDestroy()
    {
        HoldLocks(false);
        base.OnDestroy();
    }

    private void Work()
    {
        while (true)
        {
            (DownloadJob Job, CancellationToken Token)? next;
            lock (_gate)
            {
                next = DownloadCenter.Next();
                if (next is null)
                {
                    // The last worker to find the queue empty ends the service.
                    if (--_workers == 0) Stop();
                    return;
                }
            }
            try
            {
                Run(next.Value.Job, next.Value.Token);
            }
            catch (Exception ex)
            {
                // Never leave the queue stuck: anything unexpected fails only this download.
                Android.Util.Log.Error("VrView", "Download: " + ex);
                next.Value.Job.State = DownloadState.Failed;
                next.Value.Job.Error = ex.Message;
            }
            DownloadCenter.Finished(next.Value.Job);
            NotifyDone(next.Value.Job);
        }
    }

    private void Run(DownloadJob job, CancellationToken token)
    {
        var resolver = ContentResolver!;
        Uri? part = null;
        try
        {
            var tree = Uri.Parse(job.TreeUri)!;
            string rootId = DocumentsContract.GetTreeDocumentId(tree)!;
            var names = FolderScanner.ChildNames(resolver, tree, rootId);
            job.Name = DownloadNames.Unique(job.Name, n => names.Contains(n) || names.Contains(DownloadNames.PartName(n)));
            part = DocumentsContract.CreateDocument(resolver, DocumentsContract.BuildDocumentUriUsingTree(tree, rootId)!,
                "application/octet-stream", DownloadNames.PartName(job.Name))
                ?? throw new IOException(T("The folder does not accept new files"));
            string? served = Fetch(job, part, token);
            if (served is { Length: > 0 } && Path.HasExtension(served) && !string.Equals(served, job.Name, StringComparison.Ordinal))
            {
                // The server named the file (as Chrome would save it): use that name instead of the link's.
                var others = FolderScanner.ChildNames(resolver, tree, rootId);
                job.Name = DownloadNames.Unique(served, n => others.Contains(n) || others.Contains(DownloadNames.PartName(n)));
            }
            var done = DocumentsContract.RenameDocument(resolver, part, job.Name) ?? part;
            job.Location = done.ToString();
            job.State = DownloadState.Done;
        }
        catch (System.OperationCanceledException)
        {
            job.State = DownloadState.Cancelled;
            Delete(part);
        }
        catch (Exception ex)
        {
            // Any failure, expected or not, must remove the half-written ".part" file from the folder.
            Android.Util.Log.Warn("VrView", $"Download {job.Url}: {ex}");
            job.State = DownloadState.Failed;
            job.Error = ex.Message;
            Delete(part);
        }
    }

    private void Delete(Uri? doc)
    {
        if (doc is null) return;
        try { DocumentsContract.DeleteDocument(ContentResolver!, doc); }
        catch (Java.Lang.Exception) { }
    }

    /// <summary>Writes the file into <paramref name="part"/>, picking up where it stopped when the connection drops.</summary>
    /// <returns>The file name the server gave (Content-Disposition), if any.</returns>
    private string? Fetch(DownloadJob job, Uri part, CancellationToken token)
    {
        var headers = AppLinks.DecodeHeaders(job.Headers);
        using var handler = new Xamarin.Android.Net.AndroidMessageHandler
        {
            AllowAutoRedirect = false, // followed here, so each site gets its own cookies and no other
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(30),
            ReadTimeout = TimeSpan.FromSeconds(60),
            AutomaticDecompression = DecompressionMethods.None,
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        Exception? last = null;
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (attempt > 0) Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 2 << attempt)), token).Wait(token);
            try
            {
                using var response = Send(client, job.Url, job.PageUrl, headers, job.Done, token);
                bool resumed = response.StatusCode == HttpStatusCode.PartialContent && job.Done > 0;
                if (!resumed) job.Done = 0;
                long length = response.Content.Headers.ContentLength ?? -1;
                job.Total = length >= 0 ? job.Done + length : -1;
                if (response.Content.Headers.ContentType?.MediaType is { } type && type.StartsWith("text/html") &&
                    MediaSniffer.Classify(job.Url, job.MimeType) is not null)
                    throw new InvalidOperationException(T("The site answered with a web page instead of the video (the link expired or needs a login)"));
                using var output = ContentResolver!.OpenOutputStream(part, resumed ? "wa" : "wt")
                                   ?? throw new IOException(T("The folder does not accept new files"));
                using var input = response.Content.ReadAsStreamAsync(token).GetAwaiter().GetResult();
                Copy(job, input, output, token);
                if (job.Total > 0 && job.Done < job.Total) throw new IOException(T("The connection was cut"));
                return response.Content.Headers.TryGetValues("Content-Disposition", out var disposition) &&
                       DownloadNames.FromDisposition(string.Join(", ", disposition)) is { } served
                    ? DownloadNames.Clean(served) : null;
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or Java.IO.IOException ||
                                       ex is TaskCanceledException && !token.IsCancellationRequested)
            {
                last = ex;
                job.BytesPerSecond = 0;
                Android.Util.Log.Info("VrView", $"Download retry {attempt + 1}: {ex.Message}");
                DownloadCenter.RaiseChanged();
            }
        }
        throw last ?? new IOException(T("The connection was cut"));
    }

    /// <summary>The request, following redirects with the cookies of each address.</summary>
    private static HttpResponseMessage Send(HttpClient client, string url, string pageUrl, Dictionary<string, string> headers,
        long from, CancellationToken token)
    {
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            foreach (var (k, v) in headers)
                if (!k.Equals("Cookie", StringComparison.OrdinalIgnoreCase)) request.Headers.TryAddWithoutValidation(k, v);
            if (Cookies(url) is { Length: > 0 } cookies) request.Headers.TryAddWithoutValidation("Cookie", cookies);
            if (!request.Headers.Contains("Referer") && pageUrl.Length > 0) request.Headers.TryAddWithoutValidation("Referer", pageUrl);
            if (from > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, null);
            // AndroidMessageHandler has no synchronous Send; this runs on a worker thread, so waiting here is safe.
            var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).GetAwaiter().GetResult();
            int code = (int)response.StatusCode;
            if (code is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                url = (location.IsAbsoluteUri ? location : new System.Uri(new System.Uri(url), location)).ToString();
                response.Dispose();
                continue;
            }
            if (code == 416 && from > 0)
            {
                // Asked to resume past the end: start over.
                response.Dispose();
                from = 0;
                continue;
            }
            if (!response.IsSuccessStatusCode)
            {
                response.Dispose();
                throw new InvalidOperationException(F("The site refused the download (error {0})", code));
            }
            return response;
        }
        throw new InvalidOperationException(T("Too many redirects"));
    }

    private static string? Cookies(string url)
    {
        try { return CookieManager.Instance?.GetCookie(url); }
        catch (Exception ex) when (ex is Java.Lang.Exception or Android.Util.AndroidRuntimeException) { return null; }
    }

    private void Copy(DownloadJob job, Stream input, Stream output, CancellationToken token)
    {
        var buffer = new byte[256 * 1024];
        var clock = Stopwatch.StartNew();
        long windowStart = 0, windowBytes = job.Done;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
            job.Done += read;
            long now = clock.ElapsedMilliseconds;
            if (now - windowStart >= 1000)
            {
                job.BytesPerSecond = (job.Done - windowBytes) * 1000.0 / (now - windowStart);
                windowStart = now;
                windowBytes = job.Done;
                DownloadCenter.RaiseChanged();
                UpdateProgress();
            }
        }
        output.Flush();
    }

    // ---- Notifications ----

    private void UpdateProgress()
    {
        // Several workers report; one of them updates the shared notification each second.
        long now = SystemClock.UptimeMillis();
        lock (_gate)
        {
            if (now - _lastNotify < 1000) return;
            _lastNotify = now;
        }
        _notifications.Notify(ProgressId, Progress());
    }

    /// <summary>One notification for all downloads: the running one, or how many run and their total progress.</summary>
    private Notification Progress()
    {
        var running = DownloadCenter.All().Where(j => j.State == DownloadState.Running).ToList();
        int waiting = DownloadCenter.QueuedCount;
        var b = Builder()
            .SetSmallIcon(Android.Resource.Drawable.StatSysDownload)!
            .SetOngoing(true)!
            .SetOnlyAlertOnce(true)!;
        if (running.Count == 1)
        {
            var job = running[0];
            b.SetContentTitle(job.Name)!.SetContentText(DownloadText.Status(job) + " · " + job.FolderName);
        }
        else
        {
            b.SetContentTitle(running.Count == 0 ? T("Downloads") : F("{0} downloads", running.Count))!
             .SetContentText(running.Count == 0 ? T("Waiting…") : string.Join(" · ", running.Select(j => DownloadText.Status(j))));
        }
        if (waiting > 0) b.SetSubText(F("{0} waiting", waiting));
        long total = running.All(j => j.Total > 0) ? running.Sum(j => j.Total) : 0;
        if (running.Count > 0 && total > 0) b.SetProgress(1000, (int)(running.Sum(j => j.Done) * 1000 / total), false);
        else b.SetProgress(0, 0, true);
        return b.Build()!;
    }

    private void NotifyDone(DownloadJob job)
    {
        if (job.State == DownloadState.Cancelled) return;
        var open = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var b = Builder()
            .SetSmallIcon(job.State == DownloadState.Done ? Android.Resource.Drawable.StatSysDownloadDone : Android.Resource.Drawable.StatNotifyError)!
            .SetContentTitle(job.Name)!
            .SetContentText(job.State == DownloadState.Done ? F("Downloaded to {0}", job.FolderName) : DownloadText.Status(job))!
            .SetContentIntent(open)!
            .SetAutoCancel(true)!;
        _notifications.Notify(DoneIdBase + job.Id, b.Build());
    }

    private Notification.Builder Builder() => OperatingSystem.IsAndroidVersionAtLeast(26)
        ? new Notification.Builder(this, Channel)
#pragma warning disable CA1422
        : new Notification.Builder(this);
#pragma warning restore CA1422

    private void HoldLocks(bool hold)
    {
        lock (this)
        {
            if (hold)
            {
                _wake ??= ((PowerManager)GetSystemService(PowerService)!).NewWakeLock(WakeLockFlags.Partial, "VrView:download");
                if (!_wake!.IsHeld) _wake.Acquire(6 * 60 * 60 * 1000L);
#pragma warning disable CA1422 // still the way to keep Wi-Fi at full speed for a long transfer
                _wifi ??= ((Android.Net.Wifi.WifiManager)ApplicationContext!.GetSystemService(WifiService)!)
                    .CreateWifiLock(Android.Net.WifiMode.FullHighPerf, "VrView:download");
#pragma warning restore CA1422
                if (!_wifi!.IsHeld) _wifi.Acquire();
            }
            else
            {
                if (_wake is { IsHeld: true }) _wake.Release();
                if (_wifi is { IsHeld: true }) _wifi.Release();
            }
        }
    }
}
