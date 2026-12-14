namespace VrView.Core;

/// <summary>Global viewer and control options (shown in Settings, used by the renderer).</summary>
public sealed record ViewSettings(
    bool StereoView = true,
    float Fov = 95f,
    float IpdShift = 0f,
    /// <summary>0 none, 1 mild, 2 strong, 3 from the scanned viewer profile.</summary>
    int LensLevel = 0,
    bool GazeClick = true,
    float DwellSeconds = 1.4f,
    int ControlsSize = 2,
    float Opacity = 0.9f,
    float MenuShift = 0f,
    bool HighQuality = true,
    bool DenseMesh = false,
    float EdgeButtonsAngle = 40f,
    bool EdgeButtonsOn = true,
    bool EdgeFollowHead = false,
    bool LookDownMenu = true,
    TrackingMode Tracking = TrackingMode.AntiDrift,
    bool AutoRecenter = true,
    float SubtitleSize = 100f,
    bool ShowFps = false,
    string? ViewerName = null,
    float ViewerK1 = 0f,
    float ViewerK2 = 0f)
{
    /// <summary>Scale of the VR windows (1 = the original size).</summary>
    public float MenuScale => ControlsSize switch { 0 => 0.6f, 1 => 0.8f, _ => 1f };

    public (float K1, float K2) LensCoefficients => LensLevel switch
    {
        1 => (0.22f, 0.24f),   // mild, for most plastic viewers
        2 => (0.34f, 0.55f),   // strong, close to Cardboard v2 lenses
        3 => (ViewerK1, ViewerK2),
        _ => (0f, 0f),
    };
}

/// <summary>The status line of the player.</summary>
public sealed record PlayerStatus(
    string Title,
    long PositionMs,
    long DurationMs,
    bool Playing,
    int VolumePercent,
    int Index,
    int Count,
    string FormatText,
    string SensorText,
    float Fps);

/// <summary>Everything the format editor shows.</summary>
public sealed record FormatEditorModel(
    string FileName,
    FormatChoice Choice,
    FormatScope Scope,
    string? FolderProfile,
    bool HasTags,
    float Pitch,
    float Roll,
    float Yaw,
    bool HasEmbeddedMesh)
{
    public VideoFormat Format => Choice.Format;
    public bool HasHorizon => Pitch != 0 || Roll != 0 || Yaw != 0;
}

/// <summary>
/// Spots of the current video. Arrays keep their instance until the spots change. <paramref name="Selected"/>:
/// the spot last jumped to from this window (-1 = none), which "Delete" removes.
/// </summary>
public sealed record SpotsModel(long[] Spots, string[] Names, int Page, int Selected, int ThumbsVersion)
{
    public const int PerPage = 5;
    public static SpotsModel Empty => new([], [], 0, -1, 0);
    public int PageCount => Math.Max(1, (Spots.Length + PerPage - 1) / PerPage);
}

/// <summary>
/// Edit mode: the parts of the current video marked for removal. Arrays keep their instance until the
/// cuts change. <paramref name="Ranges"/> are (from, to) fraction pairs for the seek bar.
/// </summary>
/// <param name="PendingStartMs">Start of the part being marked (negative = none).</param>
/// <param name="Stale">The cuts were marked on another version of the file (its duration changed).</param>
/// <param name="Selected">The cut last jumped to from the cuts window (-1 = none), which "Delete" removes.</param>
public sealed record EditModel(
    bool On,
    CutRange[] Cuts,
    float[] Ranges,
    long PendingStartMs,
    float PendingFraction,
    bool Skip,
    int Page,
    int Selected,
    long DurationMs,
    bool Stale,
    int ThumbsVersion)
{
    public const int PerPage = 5;
    public static EditModel Off => new(false, [], [], -1, -1, true, 0, -1, 0, false, 0);
    public bool Pending => PendingStartMs >= 0;
    public long RemovedMs => CutList.RemovedMs(Cuts);
    public int PageCount => Math.Max(1, (Cuts.Length + PerPage - 1) / PerPage);
}

/// <summary>One video in the library grid.</summary>
public sealed record LibraryEntry(int Index, string Name, string FormatLabel, string Detail, float Progress, bool Current);

public sealed record LibraryModel(
    string[] Folders,
    int Folder,
    int Filter,
    int Sort,
    int Page,
    int PageCount,
    int Total,
    LibraryEntry[] Items,
    string? ContinueName,
    bool Shuffle,
    RepeatMode Repeat,
    bool Loading,
    int ThumbsVersion,
    bool Subfolders = false,
    int FolderPage = 0,
    string Summary = "",
    long TotalBytes = 0)
{
    public const int PerPage = 8;
    public const int FoldersPerPage = 5;
    public const int FilterWithCuts = 6;
    public static string[] FilterLabels => [T("All"), "180°", "360°", T("Flat"), T("Unwatched"), "🔖 " + T("Marked"), "✂ " + T("Cuts")];
    public static string[] SortLabels => [T("name"), T("recent"), T("date"), T("progress"), T("size")];
    public static LibraryModel Empty => new([], 0, 0, 0, 0, 1, 0, [], null, false, RepeatMode.All, false, 0);
    public int FolderPageCount => Math.Max(1, (Folders.Length + FoldersPerPage - 1) / FoldersPerPage);
}

public sealed record TracksModel(string[] Audio, int SelectedAudio, string[] Subtitles, int SelectedSubtitle, int Page = 0)
{
    /// <summary>Tracks of each kind shown at a time.</summary>
    public const int PerPage = 5;
    public static TracksModel Empty => new([], -1, [], -1);
    public int PageCount => Math.Max(1, (Math.Max(Audio.Length, Subtitles.Length) + PerPage - 1) / PerPage);
}

/// <summary>
/// "Are you sure?" inside the headset, for actions that cannot be undone: <paramref name="Action"/> with
/// <paramref name="Arg"/> runs when the user says yes.
/// </summary>
public sealed record ConfirmModel(string Title, string Detail, string YesText, MenuAction Action, int Arg = 0, bool Danger = true);

/// <summary>Everything the windows are built from.</summary>
public sealed record UiState(
    WindowKind Window,
    int Tab,
    PlayerStatus Player,
    float[] SpotTicks,
    FormatEditorModel? Format,
    SpotsModel Spots,
    ViewSettings Settings,
    TrackingStatus Tracking,
    string[] Info,
    LibraryModel Library,
    TracksModel Tracks,
    string[] Profiles,
    string Storage,
    int CalibrationStep,
    EditModel? Edit = null,
    DeleteModel? Delete = null,
    MoveModel? Move = null,
    ConfirmModel? Confirm = null,
    int ProfilePage = 0)
{
    public const int ProfilesPerPage = 4;
    public EditModel EditOrOff => Edit ?? EditModel.Off;
}

/// <summary>
/// Where the playing video can be moved: the folders of the chosen folder ("" = the chosen folder itself,
/// shown as <paramref name="RootName"/>), without the one it is in.
/// </summary>
public sealed record MoveModel(string Name, string RootName, IReadOnlyList<string> Folders, int Page = 0)
{
    public const int PerPage = 10;
    public int PageCount => Math.Max(1, (Folders.Count + PerPage - 1) / PerPage);
}

/// <summary>
/// The confirmation to delete the playing video. <paramref name="Trash"/>: it can go to the phone's trash;
/// <paramref name="TrashAsks"/>: Android then asks on the phone's screen (outside the headset), unless the app
/// may manage media (<paramref name="CanAllow"/>: that permission can be given in the phone's settings).
/// </summary>
/// <param name="SizeBytes">The video's size, and <paramref name="FolderBytes"/> all the folder's videos (0: unknown).</param>
public sealed record DeleteModel(string Name, bool Trash, bool TrashAsks, bool CanAllow, long SizeBytes = 0, long FolderBytes = 0);
