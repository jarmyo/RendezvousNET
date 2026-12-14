using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using VrView.Core;
using Uri = Android.Net.Uri;

namespace VrView;

/// <summary>
/// Start screen: pick a folder, see its videos (thumbnail, detected format, resume position), filter and
/// sort them like the library inside the headset, toggle shuffle/repeat and start the playlist.
/// "Continue" is the first thing on it.
/// </summary>
[Activity(Label = "@string/app_name", MainLauncher = true, Exported = true,
    Name = "net.rendezvous.vrview.MainActivity",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout)]
public class MainActivity : Activity
{
    private const int RequestPickFolder = 1;
    private const int RequestQrImage = 2;

    private AppSettings _settings = null!;
    private VideoStore _store = null!;
    private readonly List<MediaItem> _all = new();   // everything in the folder
    private readonly List<MediaItem> _items = new(); // what the list shows (filtered and sorted)
    private LibraryThumbs _thumbs = null!;
    private Button _filterButton = null!, _sortButton = null!;
    private string _summary = "", _folderName = "";
    private VideoListAdapter _adapter = null!;
    private TextView _folderText = null!, _emptyText = null!;
    private Button _viewerButton = null!;
    private Button _playButton = null!, _shuffleButton = null!, _repeatButton = null!, _resumeButton = null!;
    private CheckBox _subfolders = null!;
    private ProgressBar _progress = null!;
    private CancellationTokenSource? _scan;
    private TipJar _tipJar = null!;
    private int _trashVersion, _downloadsSeen;

    private const string ExtraResumeLast = "vrview.resumeLast";
    /// <summary>Asked to play the last video as soon as the folder is read (from the VR browser).</summary>
    private bool _resumePending;

    /// <summary>Opens the list and plays the last video: the VR browser's "🎬 Video viewer".</summary>
    public static Intent ResumeIntent(Context context)
    {
        var intent = new Intent(context, typeof(MainActivity));
        intent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        intent.PutExtra(ExtraResumeLast, true);
        return intent;
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent?.GetBooleanExtra(ExtraResumeLast, false) != true) return;
        // The list is usually already read; otherwise it plays once it is.
        if (_progress.Visibility != ViewStates.Visible && _all.Count > 0) Resume();
        else _resumePending = true;
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _resumePending = Intent?.GetBooleanExtra(ExtraResumeLast, false) == true;
        AppLanguage.Apply(this);
        _settings = new AppSettings(this);
        _store = new VideoStore(this, _settings);
        _thumbs = new LibraryThumbs(this);
        _thumbs.Changed += () => RunOnUiThread(() => _adapter.NotifyDataSetChanged());
        SetContentView(SystemBarsPadding.Apply(BuildLayout()));
        UpdateToggleLabels();
        _tipJar = new TipJar(this);
        _ = _tipJar.FinishPendingAsync();

        var folder = _settings.LastFolderUri;
        if (folder is not null && HasPermission(folder))
        {
            _settings.AddRecentFolder(folder);
            LoadFolder(Uri.Parse(folder)!);
        }
        else ShowEmpty(T("Choose a folder with your VR videos to build the playlist."));
    }

    protected override void OnResume()
    {
        base.OnResume();
        // vrview.json may have been rewritten by VrCut while the app was in the background.
        FolderSettingsFile.CheckAllForExternalChanges();
        if ((_trashVersion != VideoTrash.Version || _downloadsSeen != DownloadCenter.Version) &&
            _settings.LastFolderUri is { } f && HasPermission(f))
            LoadFolder(Uri.Parse(f)!); // a video was deleted in the player, or downloaded in the browser
        _trashVersion = VideoTrash.Version;
        _downloadsSeen = DownloadCenter.Version;
        ApplyView(); // positions, "watched" and the order may have changed while playing
        UpdateResumeButton();
        UpdateToggleLabels();
    }

    protected override void OnDestroy()
    {
        _scan?.Cancel();
        _tipJar.Close();
        base.OnDestroy();
    }

    // ---- UI ----

    private int Dp(float v) => (int)(v * Resources!.DisplayMetrics!.Density + 0.5f);

    private View BuildLayout()
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(16), Dp(16), Dp(16), Dp(8));
        root.SetBackgroundColor(Color.Rgb(18, 24, 32));

        var title = new TextView(this) { Text = "VrView" };
        title.SetTextSize(Android.Util.ComplexUnitType.Sp, 26);
        title.SetTypeface(null, TypefaceStyle.Bold);
        title.SetTextColor(Color.White);
        root.AddView(title);

        _folderText = new TextView(this) { Text = T("No folder") };
        _folderText.SetTextColor(Color.Rgb(176, 190, 197));
        _folderText.SetPadding(0, 0, 0, Dp(8));
        root.AddView(_folderText);

        // What you were watching comes first.
        _resumeButton = MakeButton("", (_, _) => Resume());
        _resumeButton.Visibility = ViewStates.Gone;
        _resumeButton.SetTextSize(Android.Util.ComplexUnitType.Sp, 17);
        _resumeButton.SetTypeface(null, TypefaceStyle.Bold);
        root.AddView(_resumeButton);

        var row1 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var pick = MakeButton(T("Choose folder"), (_, _) => PickFolder());
        var recent = MakeButton(T("📁 Recent"), (_, _) => RecentFolders());
        _playButton = MakeButton(T("▶ Play"), (_, _) => PlayAll());
        row1.AddView(pick, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row1.AddView(recent, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row1.AddView(_playButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        root.AddView(row1);

        var row2 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _shuffleButton = MakeButton("", (_, _) =>
        {
            _settings.Shuffle = !_settings.Shuffle;
            UpdateToggleLabels();
        });
        _repeatButton = MakeButton("", (_, _) =>
        {
            _settings.Repeat = Playlist.NextRepeatMode(_settings.Repeat);
            UpdateToggleLabels();
        });
        row2.AddView(_shuffleButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row2.AddView(_repeatButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row2.AddView(MakeButton(T("🌐 Web"), (_, _) => StartActivity(BrowserActivity.CreateIntent(this))),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        root.AddView(row2);

        _viewerButton = MakeButton("", (_, _) => ViewerMenu());
        root.AddView(_viewerButton);

        _subfolders = new CheckBox(this) { Text = T("Include subfolders"), Checked = _settings.IncludeSubfolders };
        _subfolders.SetTextColor(Color.White);
        _subfolders.CheckedChange += (_, e) =>
        {
            _settings.IncludeSubfolders = e.IsChecked;
            if (_settings.LastFolderUri is { } f && HasPermission(f)) LoadFolder(Uri.Parse(f)!);
        };
        root.AddView(_subfolders);

        var row3 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _filterButton = MakeButton("", (_, _) => Choose(T("Show"), LibraryModel.FilterLabels, _settings.ListFilter, i => _settings.ListFilter = i));
        _sortButton = MakeButton("", (_, _) => Choose(T("Sort"), LibraryModel.SortLabels, _settings.ListSort, i => _settings.ListSort = i));
        row3.AddView(_filterButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row3.AddView(_sortButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        root.AddView(row3);

        _progress = new ProgressBar(this) { Indeterminate = true, Visibility = ViewStates.Gone };
        root.AddView(_progress);

        _emptyText = new TextView(this);
        _emptyText.SetTextColor(Color.Rgb(176, 190, 197));
        _emptyText.SetPadding(0, Dp(24), 0, 0);
        _emptyText.Gravity = GravityFlags.CenterHorizontal;
        root.AddView(_emptyText);

        var list = new ListView(this);
        _adapter = new VideoListAdapter(this, _items, _store, _thumbs);
        list.Adapter = _adapter;
        list.ItemClick += (_, e) => Play(e.Position);
        list.ItemLongClick += (_, e) => VideoMenu(e.Position);
        root.AddView(list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        var help = new TextView(this)
        {
            Text = T("In the viewer: tap the screen (viewer button) or look down to open the menu; aim with the center dot and wait, or tap again, to press."),
        };
        help.SetTextColor(Color.Rgb(120, 134, 140));
        help.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
        root.AddView(help);

        root.AddView(MakeButton(T("🍺 Buy me a beer"), (_, _) => TipMenu()));
        return root;
    }

    private Button MakeButton(string text, EventHandler onClick)
    {
        var b = new Button(this) { Text = text };
        b.SetAllCaps(false);
        b.Click += onClick;
        return b;
    }

    private void UpdateToggleLabels()
    {
        var viewer = _settings.ViewerUrl is { } url ? ViewerProfile.FromUrl(url) : null;
        _viewerButton.Text = viewer is null ? T("Viewer: generic · scan its QR code")
            : F("Viewer: {0} · change", $"{viewer.Vendor} {viewer.Model}".Trim());
        _shuffleButton.Text = _settings.Shuffle ? T("Shuffle: on") : T("Shuffle: off");
        _repeatButton.Text = Playlist.RepeatLabel(_settings.Repeat);
        var filters = LibraryModel.FilterLabels;
        var sorts = LibraryModel.SortLabels;
        _filterButton.Text = F("Show: {0}", filters[Math.Clamp(_settings.ListFilter, 0, filters.Length - 1)]);
        _sortButton.Text = F("Sort: {0}", sorts[Math.Clamp(_settings.ListSort, 0, sorts.Length - 1)]);
    }

    /// <summary>A list of options with the current one marked; choosing one applies it to the list.</summary>
    private void Choose(string title, string[] options, int selected, Action<int> set)
    {
        AlertDialog? dialog = null;
        dialog = new AlertDialog.Builder(this)
            .SetTitle(title)!
            .SetSingleChoiceItems(options, Math.Clamp(selected, 0, options.Length - 1), (_, e) =>
            {
                set(e.Which);
                UpdateToggleLabels();
                ApplyView();
                dialog?.Dismiss();
            })!
            .Show();
    }

    /// <summary>The folders chosen before (that the app may still read), to switch quickly.</summary>
    private void RecentFolders()
    {
        var trees = _settings.RecentFolders.Where(HasPermission).ToList();
        if (trees.Count == 0) { PickFolder(); return; }
        var names = trees.Select(t => FolderScanner.FolderName(ContentResolver!, Uri.Parse(t)!)).ToList();
        names.Add(T("Choose another folder…"));
        new AlertDialog.Builder(this)
            .SetTitle(T("📁 Recent"))!
            .SetItems(names.ToArray(), (_, e) =>
            {
                if (e.Which >= trees.Count) { PickFolder(); return; }
                _settings.LastFolderUri = trees[e.Which];
                _settings.AddRecentFolder(trees[e.Which]);
                LoadFolder(Uri.Parse(trees[e.Which])!);
            })!
            .Show();
    }

    /// <summary>Filters and sorts the folder's videos into the list, like the library in the headset.</summary>
    private void ApplyView()
    {
        var rows = LibraryQuery.Apply(_all, _settings.ListFilter, _settings.ListSort, _store,
            (item, st) => _thumbs.Duration(item.Location) is > 0 and var d ? Math.Clamp((float)st.PositionMs / d, 0f, 1f) : st.PositionMs > 0 ? 0.01f : 0f);
        _items.Clear();
        _items.AddRange(rows.Select(r => r.Item));
        _summary = LibraryQuery.Summary(_settings.ListFilter, rows);
        _adapter.NotifyDataSetChanged();
        if (_folderName.Length > 0)
        {
            string count = _items.Count == _all.Count ? VideoCount(_all.Count) : F("{0} of {1}", _items.Count, VideoCount(_all.Count));
            long bytes = _all.Where(i => !i.IsRemote).Sum(i => Math.Max(0, i.SizeBytes));
            _folderText.Text = F("Folder: {0}", _folderName) + " · " + count + (bytes > 0 ? " · " + DownloadText.Size(bytes) : "") +
                               (_summary.Length > 0 ? " · " + _summary : "");
        }
        if (_progress.Visibility != ViewStates.Visible && _all.Count > 0)
        {
            if (_items.Count == 0) ShowEmpty(T("No videos match this filter"));
            else _emptyText.Visibility = ViewStates.Gone;
        }
    }

    private void UpdateResumeButton()
    {
        string? uri = _settings.LastVideoUri;
        if (uri is null) { _resumeButton.Visibility = ViewStates.Gone; return; }
        string name = _settings.LastVideoName ?? T("last video");
        var state = _store.Get(new MediaItem(uri, name));
        name = System.IO.Path.GetFileNameWithoutExtension(name[(name.LastIndexOf('/') + 1)..]);
        _resumeButton.Text = "▶ " + (state.PositionMs > 0
            ? F("Continue: {0} ({1})", name, MediaUtil.FormatTime(state.PositionMs))
            : F("Continue: {0}", name));
        _resumeButton.Visibility = ViewStates.Visible;
    }

    private void ShowEmpty(string message)
    {
        _emptyText.Text = message;
        _emptyText.Visibility = ViewStates.Visible;
    }

    // ---- Folder handling ----

    private void PickFolder()
    {
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        // Write access lets the app keep its settings in vrview.json inside the folder.
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission |
                        ActivityFlags.GrantPersistableUriPermission);
        try
        {
#pragma warning disable CA1422 // StartActivityForResult is fine for this simple flow.
            StartActivityForResult(intent, RequestPickFolder);
#pragma warning restore CA1422
        }
        catch (ActivityNotFoundException)
        {
            Toast.MakeText(this, T("This device has no folder picker."), ToastLength.Long)!.Show();
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (VideoTrash.HandleResult(this, requestCode, resultCode)) return;
        if (requestCode == RequestQrImage && resultCode == Result.Ok && data?.Data is { } image)
        {
            ReadQrImage(image);
            return;
        }
        if (requestCode != RequestPickFolder || resultCode != Result.Ok || data?.Data is not { } tree) return;
        try
        {
            ContentResolver!.TakePersistableUriPermission(tree, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        }
        catch (Java.Lang.SecurityException)
        {
            // Some providers do not offer persistable grants; the folder still works this session.
        }
        _settings.LastFolderUri = tree.ToString();
        _settings.AddRecentFolder(tree.ToString()!);
        LoadFolder(tree);
    }

    private bool HasPermission(string treeUri) =>
        ContentResolver!.PersistedUriPermissions.Any(p => p.IsReadPermission && p.Uri?.ToString() == treeUri);

    private void LoadFolder(Uri tree)
    {
        _scan?.Cancel();
        var cts = _scan = new CancellationTokenSource();
        bool recursive = _settings.IncludeSubfolders;
        _progress.Visibility = ViewStates.Visible;
        _emptyText.Visibility = ViewStates.Gone;
        _folderName = FolderScanner.FolderName(ContentResolver!, tree);
        _folderText.Text = F("Folder: {0}", _folderName);

        Task.Run(() =>
        {
            List<MediaItem>? found = null;
            string? error = null;
            try
            {
                // Read vrview.json again: it may have been edited or copied in from another device.
                FolderSettingsFile.Reload(ContentResolver!, tree.ToString()!);
                found = FolderScanner.Scan(ContentResolver!, tree, recursive, cts.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { error = ex.Message; }

            RunOnUiThread(() =>
            {
                if (cts.IsCancellationRequested) return;
                _progress.Visibility = ViewStates.Gone;
                _all.Clear();
                if (found is not null) _all.AddRange(found);
                ApplyView();
                if (_resumePending)
                {
                    _resumePending = false;
                    Resume();
                }
                if (error is not null) ShowEmpty(F("Could not read the folder: {0}", error));
                else if (_all.Count == 0)
                    ShowEmpty(recursive ? T("No videos in this folder.")
                        : T("No videos in this folder.") + " " + T("Turn on “Include subfolders” to see the ones inside its folders."));
            });
        });
    }

    private void VideoMenu(int position)
    {
        if (position < 0 || position >= _items.Count) return;
        var item = _items[position];
        new AlertDialog.Builder(this)
            .SetTitle(item.Name)!
            .SetItems([T("▶ Play"), T("📁 Move"), T("🗑 Delete video")], (_, e) =>
            {
                if (e.Which == 0) { Play(position); return; }
                if (e.Which == 1) { MoveMenu(item); return; }
                VideoTrash.Delete(this, item, () =>
                {
                    _trashVersion = VideoTrash.Version;
                    _all.RemoveAll(i => i.Location == item.Location);
                    if (_settings.LastVideoUri == item.Location) _settings.LastVideoUri = null;
                    UpdateResumeButton();
                    ApplyView();
                });
            })!
            .Show();
    }

    /// <summary>Moves a video to another folder of the chosen one (with its bookmarks, cuts and position).</summary>
    private void MoveMenu(MediaItem item)
    {
        if (VideoMover.For(ContentResolver!, item) is not { } options)
        {
            Toast.MakeText(this, T("Only videos of a chosen folder can be moved"), ToastLength.Short)!.Show();
            return;
        }
        if (options.Folders.Count == 0)
        {
            Toast.MakeText(this, T("Create folders inside the chosen one (with the phone's Files app) to sort the videos."), ToastLength.Long)!.Show();
            return;
        }
        new AlertDialog.Builder(this)
            .SetTitle(T("Move to…"))!
            .SetItems(options.Folders.Select(f => "📁 " + VideoMover.Label(options, f.Path)).ToArray(), (_, e) =>
            {
                try
                {
                    var moved = VideoMover.Move(ContentResolver!, _store, _settings, item, options, e.Which);
                    int i = _all.FindIndex(x => x.Location == item.Location);
                    if (i >= 0) _all[i] = moved;
                    _trashVersion = VideoTrash.Version;
                    UpdateResumeButton();
                    ApplyView();
                    Toast.MakeText(this, F("Moved to {0}", VideoMover.Label(options, options.Folders[e.Which].Path)), ToastLength.Short)!.Show();
                }
                catch (InvalidOperationException ex) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); }
                catch (Java.Lang.Exception ex) { Toast.MakeText(this, F("Could not move the video: {0}", ex.Message), ToastLength.Long)!.Show(); }
            })!
            .Show();
    }

    private void TipMenu()
    {
        new AlertDialog.Builder(this)
            .SetTitle(T("🍺 Buy me a beer"))!
            .SetMessage(T("The app is free and fully unlocked. If you enjoy it, you can buy the developer a beer."))!
            .SetPositiveButton(T("🍺 Buy me a beer"), (_, _) => _ = _tipJar.BuyAsync())!
            .SetNegativeButton(T("Cancel"), (_, _) => { })!
            .Show();
    }

    // ---- Viewer profile (Cardboard QR code) ----

    private void ViewerMenu()
    {
        new AlertDialog.Builder(this)
            .SetTitle(T("Viewer profile"))!
            .SetMessage(T("The QR code printed on many viewers holds their lenses and field of view. Take a photo of it (or find it online) and choose it here."))!
            .SetItems([T("Choose a photo of the QR code"), T("Type the code's address"), T("Remove the profile")], (_, e) =>
            {
                switch (e.Which)
                {
                    case 0:
                        var intent = new Intent(Intent.ActionGetContent);
                        intent.SetType("image/*");
                        intent.AddCategory(Intent.CategoryOpenable);
#pragma warning disable CA1422
                        StartActivityForResult(Intent.CreateChooser(intent, T("Photo of the QR code")), RequestQrImage);
#pragma warning restore CA1422
                        break;
                    case 1: AskViewerUrl(); break;
                    default:
                        _settings.ViewerUrl = null;
                        if (_settings.LensLevel == 3) _settings.LensLevel = 0;
                        UpdateToggleLabels();
                        break;
                }
            })!
            .Show();
    }

    private void AskViewerUrl()
    {
        var input = new EditText(this) { Hint = "https://google.com/cardboard/cfg?p=…" };
        input.SetSingleLine(true);
        new AlertDialog.Builder(this)
            .SetTitle(T("QR code address"))!
            .SetView(input)!
            .SetPositiveButton(T("Use"), (_, _) => ApplyViewerUrl(input.Text ?? ""))!
            .SetNegativeButton(T("Cancel"), (_, _) => { })!
            .Show();
    }

    private void ReadQrImage(Uri image)
    {
        Toast.MakeText(this, T("Reading the code…"), ToastLength.Short)!.Show();
        Task.Run(() =>
        {
            string? text = null;
            try
            {
                using var stream = ContentResolver!.OpenInputStream(image);
                var options = new BitmapFactory.Options { InJustDecodeBounds = true };
                BitmapFactory.DecodeStream(stream, null, options);
                int sample = 1;
                while (Math.Max(options.OutWidth, options.OutHeight) / sample > 2000) sample *= 2;
                using var stream2 = ContentResolver!.OpenInputStream(image);
                using var bmp = BitmapFactory.DecodeStream(stream2, null, new BitmapFactory.Options { InSampleSize = sample });
                if (bmp is not null)
                {
                    var pixels = new int[bmp.Width * bmp.Height];
                    bmp.GetPixels(pixels, 0, bmp.Width, 0, 0, bmp.Width, bmp.Height);
                    text = QrDecoder.Decode(pixels, bmp.Width, bmp.Height);
                }
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or IOException) { }
            RunOnUiThread(() =>
            {
                if (text is null) Toast.MakeText(this, T("No QR code found in the photo"), ToastLength.Long)!.Show();
                else ApplyViewerUrl(text);
            });
        });
    }

    private void ApplyViewerUrl(string url)
    {
        url = url.Trim();
        Task.Run(async () =>
        {
            // Old viewers print short links (goo.gl/…) that redirect to the real address.
            if (ViewerProfile.IsShortLink(url))
            {
                try
                {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                    using var response = await http.GetAsync(url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : "https://" + url);
                    url = response.RequestMessage?.RequestUri?.ToString() ?? url;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            }
            var profile = ViewerProfile.FromUrl(url);
            RunOnUiThread(() =>
            {
                if (profile is null)
                {
                    Toast.MakeText(this, T("That code is not from a Cardboard viewer (or the short link no longer works)"), ToastLength.Long)!.Show();
                    return;
                }
                var m = Resources!.DisplayMetrics!;
                float w = Math.Max(m.WidthPixels, m.HeightPixels) / m.Xdpi * 0.0254f, h = Math.Min(m.WidthPixels, m.HeightPixels) / m.Ydpi * 0.0254f;
                var (fov, ipd, _, _) = profile.ToRenderParams(w, h);
                _settings.ViewerUrl = profile.ToUrl();
                _settings.LensLevel = 3;
                _settings.Fov = Math.Clamp(MathF.Round(fov), 40f, 130f);
                _settings.IpdShift = Math.Clamp(MathF.Round(ipd, 2), -0.3f, 0.3f);
                UpdateToggleLabels();
                Toast.MakeText(this, F("Viewer set up: {0} {1}", profile.Vendor, profile.Model), ToastLength.Long)!.Show();
            });
        });
    }

    // ---- Playback ----

    private void PlayAll()
    {
        if (_items.Count == 0) { if (_all.Count == 0) PickFolder(); return; }
        int start = _settings.Shuffle ? Random.Shared.Next(_items.Count) : 0;
        Play(start);
    }

    private void Play(int index)
    {
        if (index < 0 || index >= _items.Count) return;
        StartActivity(PlayerActivity.CreateIntent(this, _items, index));
    }

    private void Resume()
    {
        string? uri = _settings.LastVideoUri;
        if (uri is null) return;
        int idx = _items.FindIndex(i => i.Location == uri);
        if (idx >= 0) { Play(idx); return; }
        var single = new List<MediaItem> { new(uri, _settings.LastVideoName ?? T("video")) };
        StartActivity(PlayerActivity.CreateIntent(this, single, 0));
    }
}

/// <summary>List rows: thumbnail, then file name and detected format / length / size / resume point / marks.</summary>
internal sealed class VideoListAdapter : BaseAdapter<MediaItem>
{
    private readonly Context _context;
    private readonly List<MediaItem> _items;
    private readonly VideoStore _store;
    private readonly LibraryThumbs _thumbs;

    public VideoListAdapter(Context context, List<MediaItem> items, VideoStore store, LibraryThumbs thumbs)
    {
        _context = context;
        _items = items;
        _store = store;
        _thumbs = thumbs;
    }

    public override MediaItem this[int position] => _items[position];
    public override int Count => _items.Count;
    public override long GetItemId(int position) => position;

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        var row = convertView as LinearLayout;
        ImageView picture;
        TextView title, detail;
        if (row is null)
        {
            float d = _context.Resources!.DisplayMetrics!.Density;
            row = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding((int)(4 * d), (int)(8 * d), (int)(4 * d), (int)(8 * d));
            picture = new ImageView(_context);
            picture.SetScaleType(ImageView.ScaleType.CenterCrop);
            picture.SetBackgroundColor(Color.Rgb(38, 50, 56));
            row.AddView(picture, new LinearLayout.LayoutParams((int)(96 * d), (int)(54 * d)) { RightMargin = (int)(10 * d) });
            var texts = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            title = new TextView(_context);
            title.SetTextColor(Color.White);
            title.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
            detail = new TextView(_context);
            detail.SetTextColor(Color.Rgb(130, 177, 255));
            detail.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
            texts.AddView(title);
            texts.AddView(detail);
            row.AddView(texts, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }
        else
        {
            picture = (ImageView)row.GetChildAt(0)!;
            var texts = (LinearLayout)row.GetChildAt(1)!;
            title = (TextView)texts.GetChildAt(0)!;
            detail = (TextView)texts.GetChildAt(1)!;
        }

        var item = _items[position];
        var state = _store.Get(item);
        var choice = LibraryQuery.Choice(_store, item, state);
        _thumbs.Request(item, choice.Format);
        picture.SetImageBitmap(_thumbs.Get(item.Location));
        // The same short format label as the library in the headset.
        var parts = new List<string> { choice.Format.ShortLabel };
        long duration = _thumbs.Duration(item.Location);
        if (duration > 0) parts.Add(MediaUtil.FormatTime(duration));
        if (item.SizeBytes > 0) parts.Add($"{item.SizeBytes / (1024.0 * 1024.0):0} MB");
        if (state.PositionMs > 0) parts.Add(F("continue at {0}", MediaUtil.FormatTime(state.PositionMs)));
        else if (state.IsNew) parts.Add(T("new"));
        else if (state.Watched) parts.Add(T("✓ watched"));
        if (state.Spots.Count > 0) parts.Add(BookmarkCount(state.Spots.Count));
        if (state.Cuts.Count > 0) parts.Add("✂ " + MediaUtil.FormatTime(CutList.RemovedMs(state.Cuts)));
        title.Text = item.Name;
        detail.Text = string.Join(" · ", parts);
        return row;
    }
}
