using Android.Content;
using VrView.Core;

namespace VrView;

/// <summary>Persistent preferences (global options, last folder, per-video state).</summary>
internal sealed class AppSettings
{
    private readonly ISharedPreferences _prefs;
    private readonly ISharedPreferences _videos;

    public AppSettings(Context context)
    {
        _prefs = context.GetSharedPreferences("vrview", FileCreationMode.Private)!;
        _videos = context.GetSharedPreferences("vrview_videos", FileCreationMode.Private)!;
    }

    public string? LastFolderUri
    {
        get => _prefs.GetString("folder", null);
        set => Edit(e => e.PutString("folder", value));
    }

    public string? LastVideoUri
    {
        get => _prefs.GetString("lastVideo", null);
        set => Edit(e => e.PutString("lastVideo", value));
    }

    public string? LastVideoName
    {
        get => _prefs.GetString("lastVideoName", null);
        set => Edit(e => e.PutString("lastVideoName", value));
    }

    /// <summary>The last video's page and state key (web videos keep their position under it).</summary>
    public (string? Page, string? Key) LastVideoWeb
    {
        get => (_prefs.GetString("lastVideoPage", null), _prefs.GetString("lastVideoKey", null));
        set => Edit(e => e.PutString("lastVideoPage", value.Page).PutString("lastVideoKey", value.Key));
    }

    /// <summary>The last video as an item to play again (with its page and key, so a web video resumes).</summary>
    public MediaItem? LastVideo(string fallbackName) => LastVideoUri is { } uri
        ? new MediaItem(uri, LastVideoName ?? fallbackName, 0, LastVideoWeb.Page, LastVideoWeb.Key)
        : null;

    /// <summary>Filter and order of the phone's list (indexes of LibraryModel.FilterLabels / SortLabels).</summary>
    public int ListFilter
    {
        get => _prefs.GetInt("listFilter", 0);
        set => Edit(e => e.PutInt("listFilter", value));
    }

    public int ListSort
    {
        get => _prefs.GetInt("listSort", 0);
        set => Edit(e => e.PutInt("listSort", value));
    }

    public bool IncludeSubfolders
    {
        get => _prefs.GetBoolean("subfolders", true);
        set => Edit(e => e.PutBoolean("subfolders", value));
    }

    public bool Shuffle
    {
        get => _prefs.GetBoolean("shuffle", false);
        set => Edit(e => e.PutBoolean("shuffle", value));
    }

    public RepeatMode Repeat
    {
        get => (RepeatMode)_prefs.GetInt("repeat", (int)RepeatMode.All);
        set => Edit(e => e.PutInt("repeat", (int)value));
    }

    /// <summary>True = split screen for a headset; false = single view ("magic window").</summary>
    public bool StereoView
    {
        get => _prefs.GetBoolean("stereo", true);
        set => Edit(e => e.PutBoolean("stereo", value));
    }

    /// <summary>Vertical field of view in degrees (zoom).</summary>
    public float Fov
    {
        get => _prefs.GetFloat("fov", 95f);
        set => Edit(e => e.PutFloat("fov", value));
    }

    /// <summary>Zoom of the screen view (no viewer), kept apart so pinching never changes the viewer's field of view.</summary>
    public float ScreenFov
    {
        get => _prefs.GetFloat("screen_fov", 95f);
        set => Edit(e => e.PutFloat("screen_fov", value));
    }

    /// <summary>The field of view of the view in use: the viewer's in VR, the screen zoom otherwise.</summary>
    public float ActiveFov
    {
        get => StereoView ? Fov : ScreenFov;
        set { if (StereoView) Fov = value; else ScreenFov = value; }
    }

    /// <summary>Horizontal lens-center offset per eye, in NDC units.</summary>
    public float IpdShift
    {
        get => _prefs.GetFloat("ipd", 0f);
        set => Edit(e => e.PutFloat("ipd", value));
    }

    public int LensLevel
    {
        get => _prefs.GetInt("lens", 0);
        set => Edit(e => e.PutInt("lens", value));
    }

    public bool GazeClick
    {
        get => _prefs.GetBoolean("gaze", true);
        set => Edit(e => e.PutBoolean("gaze", value));
    }

    /// <summary>0 = small, 1 = medium, 2 = large controls (VR panel and touch overlay).</summary>
    public int ControlsSize
    {
        // Large by default: text and gaze targets of the medium size were hard to read and hit in a viewer.
        get => _prefs.GetInt("controlsSize", 2);
        set => Edit(e => e.PutInt("controlsSize", value));
    }

    /// <summary>Format chosen by hand for a folder; used for its videos without format tags in the name.</summary>
    public VideoFormat? GetFolderFormat(string folderKey) =>
        VideoFormat.TryParse(_videos.GetString("folder:" + folderKey, null));

    public void SetFolderFormat(string folderKey, VideoFormat? format)
    {
        var e = _videos.Edit()!;
        if (format is { } f) e.PutString("folder:" + folderKey, f.Serialize());
        else e.Remove("folder:" + folderKey);
        e.Apply();
    }

    public VideoState GetVideo(string location) => VideoState.Parse(_videos.GetString(location, null));

    public void SaveVideo(string location, VideoState state) =>
        _videos.Edit()!.PutString(location, state.Serialize())!.Apply();

    public void RemoveVideo(string location)
    {
        if (_videos.Contains(location)) _videos.Edit()!.Remove(location)!.Apply();
    }

    /// <summary>
    /// Extra horizontal per-eye offset for the menu and buttons (NDC units), on top of the lens
    /// spacing, so they can be lined up independently of the video.
    /// </summary>
    public float MenuShift
    {
        get => _prefs.GetFloat("menuShift", 0f);
        set => Edit(e => e.PutFloat("menuShift", value));
    }

    /// <summary>Smoother rendering of high-resolution video (supersampling) and antialiased edges.</summary>
    public bool HighQuality
    {
        get => _prefs.GetBoolean("highQuality", true);
        set => Edit(e => e.PutBoolean("highQuality", value));
    }

    /// <summary>Angle (degrees from the front) of the always-visible previous/next buttons; 0 = hidden.</summary>
    public float EdgeButtonsAngle
    {
        get => _prefs.GetFloat("edgeButtons", 40f);
        set => Edit(e => e.PutFloat("edgeButtons", value));
    }

    /// <summary>Opacity of the VR menu and the touch controls (0.3 to 1).</summary>
    public float ControlsOpacity
    {
        get => _prefs.GetFloat("controlsOpacity", 0.9f);
        set => Edit(e => e.PutFloat("controlsOpacity", value));
    }

    public float DwellSeconds
    {
        get => _prefs.GetFloat("dwell", 1.4f);
        set => Edit(e => e.PutFloat("dwell", value));
    }

    public bool DenseMesh
    {
        get => _prefs.GetBoolean("denseMesh", false);
        set => Edit(e => e.PutBoolean("denseMesh", value));
    }

    public bool EdgeButtonsOn
    {
        get => _prefs.GetBoolean("edgeOn", _prefs.GetFloat("edgeButtons", 40f) > 0);
        set => Edit(e => e.PutBoolean("edgeOn", value));
    }

    /// <summary>Previous/next buttons stay at the edges of the view instead of fixed in the scene.</summary>
    public bool EdgeFollowHead
    {
        get => _prefs.GetBoolean("edgeFollow", false);
        set => Edit(e => e.PutBoolean("edgeFollow", value));
    }

    public bool LookDownMenu
    {
        get => _prefs.GetBoolean("lookDown", true);
        set => Edit(e => e.PutBoolean("lookDown", value));
    }

    public TrackingMode Tracking
    {
        get => (TrackingMode)_prefs.GetInt("tracking", (int)TrackingMode.AntiDrift);
        set => Edit(e => e.PutInt("tracking", (int)value));
    }

    public bool AutoRecenter
    {
        get => _prefs.GetBoolean("autoRecenter", true);
        set => Edit(e => e.PutBoolean("autoRecenter", value));
    }

    public float SubtitleSize
    {
        get => _prefs.GetFloat("subtitleSize", 100f);
        set => Edit(e => e.PutFloat("subtitleSize", value));
    }

    public bool ShowFps
    {
        get => _prefs.GetBoolean("showFps", false);
        set => Edit(e => e.PutBoolean("showFps", value));
    }

    /// <summary>Edit mode: skip the parts marked for removal while playing (to preview the result).</summary>
    public bool SkipCuts
    {
        get => _prefs.GetBoolean("skipCuts", true);
        set => Edit(e => e.PutBoolean("skipCuts", value));
    }

    /// <summary>Saved web sites and web videos.</summary>
    public WebBookmarks Bookmarks
    {
        get => WebBookmarks.Parse(_prefs.GetString("webBookmarks", null));
        set => Edit(e => e.PutString("webBookmarks", value.ToJson()));
    }

    /// <summary>Last page open in the browser.</summary>
    public string? LastWebUrl
    {
        get => _prefs.GetString("lastWebUrl", null);
        set => Edit(e => e.PutString("lastWebUrl", value));
    }

    /// <summary>Format last chosen for videos of a site in the VR browser's fullscreen.</summary>
    public VideoFormat? WebFormat(string host) => VideoFormat.TryParse(_prefs.GetString("webFormat." + host, null));

    public void SetWebFormat(string host, VideoFormat format) => Edit(e => e.PutString("webFormat." + host, format.Serialize()));

    /// <summary>Cardboard URL of the scanned viewer, or null.</summary>
    public string? ViewerUrl
    {
        get => _prefs.GetString("viewerUrl", null);
        set => Edit(e => e.PutString("viewerUrl", value));
    }

    /// <summary>Library folder (tree URI) the browser downloads into; null: the folder last opened.</summary>
    public string? DownloadFolderUri
    {
        get => _prefs.GetString("downloadFolder", null);
        set => Edit(e => e.PutString("downloadFolder", value));
    }

    /// <summary>Saved site logins (encrypted, see <see cref="LoginVault"/>).</summary>
    public string? Logins
    {
        get => _prefs.GetString("webLogins", null);
        set => Edit(e => e.PutString("webLogins", value));
    }

    /// <summary>Folders picked so far (tree URIs), most recent first.</summary>
    public List<string> RecentFolders
    {
        get => (_prefs.GetString("recentFolders", "") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        set => Edit(e => e.PutString("recentFolders", string.Join('\n', value.Distinct().Take(8))));
    }

    public void AddRecentFolder(string tree)
    {
        var list = RecentFolders;
        list.Remove(tree);
        list.Insert(0, tree);
        RecentFolders = list;
    }

    /// <summary>Snapshot of the global options for the windows and the renderer.</summary>
    public ViewSettings View(float screenWidthM, float screenHeightM)
    {
        var viewer = ViewerUrl is { } url ? ViewerProfile.FromUrl(url) : null;
        float k1 = 0, k2 = 0;
        if (viewer is not null)
            (_, _, k1, k2) = viewer.ToRenderParams(screenWidthM, screenHeightM);
        int lens = LensLevel;
        if (lens == 3 && viewer is null) lens = 0;
        return new ViewSettings(StereoView, ActiveFov, IpdShift, lens, GazeClick, DwellSeconds, ControlsSize, ControlsOpacity,
            MenuShift, HighQuality, DenseMesh, EdgeButtonsAngle > 0 ? EdgeButtonsAngle : 40f, EdgeButtonsOn, EdgeFollowHead,
            LookDownMenu, Tracking, AutoRecenter, SubtitleSize, ShowFps,
            viewer is null ? null : $"{viewer.Vendor} {viewer.Model}".Trim(), k1, k2);
    }

    private void Edit(Action<ISharedPreferencesEditor> change)
    {
        var e = _prefs.Edit()!;
        change(e);
        e.Apply();
    }
}
