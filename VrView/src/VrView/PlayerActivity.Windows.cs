using System.Globalization;
using Android.App;
using Android.Graphics;
using Android.Media;
using Android.Provider;
using Android.Views;
using Android.Widget;
using VrView.Core;
using Uri = Android.Net.Uri;

namespace VrView;

/// <summary>The windows (player, format editor, spots, info, settings, library, tracks, calibration) and their actions.</summary>
public partial class PlayerActivity
{
    // Open windows, innermost last. They are shown in the headset, or on the touch screen when
    // opened from the touch controls (or when not using a headset).
    private readonly List<WindowKind> _windows = [];
    private bool _touchWindows;
    private int _settingsTab, _calibrationStep = 1;
    private UiWindow? _ui;

    // Format
    private FormatChoice _choice = FormatResolver.Resolve(new FormatInputs(null, null, null, new Dictionary<string, VideoFormat>(), "", 0, 0, null));
    private FormatScope? _editScope;

    // Spots: snapshots for the windows, replaced only when the spots change.
    private long[] _spots = [];
    private string[] _spotNames = [];
    private float[] _spotTicks = [];
    private long _spotTicksDuration;
    private int _spotPage;
    private int _spotSelected = -1;

    // "Are you sure?" window, and the pages of the lists that do not fit at once.
    private ConfirmModel? _confirm;
    private int _profilePage, _tracksPage;

    // Tracks
    private (int Index, string Label)[] _audioTracks = [], _subtitleTracks = [];
    private int _selectedAudio = -1, _selectedSubtitle = -1;
    private List<(string Name, Uri Uri)> _subtitleFiles = [];
    private readonly List<string> _addedSubtitleFiles = [];
    private string? _subtitle;

    private VideoFormat CurrentFormat => _choice.Format;
    private FormatScope EditScope => _editScope ?? _choice.DefaultScope;

    // ---- Windows ----

    private void OpenWindow(WindowKind kind, Source source)
    {
        bool touch = source == Source.Touch || !_settings.StereoView;
        if (_windows.Count == 0 || touch != _touchWindows)
        {
            _windows.Clear();
            _touchWindows = touch;
        }
        if (_windows.Count > 0 && _windows[^1] == kind) return;
        _windows.Remove(kind);
        _windows.Add(kind);
        switch (kind)
        {
            case WindowKind.Format:
                _editScope = null;
                if (_stateItem is { IsRemote: false }) _frames.RequestRaw(Position);
                break;
            case WindowKind.Library:
                EnsureLibrary();
                break;
            case WindowKind.Calibration:
                _calibrationStep = 1;
                break;
        }
        if (touch) ShowOverlay(false);
        PushConfig();
        RefreshUi();
    }

    private void CloseWindow(bool all)
    {
        if (_windows.Count == 0) return;
        if (all) _windows.Clear();
        else _windows.RemoveAt(_windows.Count - 1);
        VideoStore.Flush();
        PushConfig();
        RefreshUi();
    }

    private WindowKind? TopWindow => _windows.Count > 0 ? _windows[^1] : null;

    private void HandleAction(MenuAction action, float fraction, Source source, int arg = 0)
    {
        _overlayShownAt = Java.Lang.JavaSystem.CurrentTimeMillis();
        switch (action)
        {
            // Transport
            case MenuAction.Seek: SeekTo((long)(fraction * Duration)); break;
            case MenuAction.PlayPause: TogglePlay(); break;
            case MenuAction.Back10: SeekTo(Position - 10_000); break;
            case MenuAction.Fwd10: SeekTo(Position + 10_000); break;
            case MenuAction.Prev:
                if (Position > 5_000) SeekTo(0);
                else { SaveCurrentPosition(); _playlist.Previous(); OpenCurrent(); }
                break;
            case MenuAction.Next:
                SaveCurrentPosition();
                _playlist.Next();
                OpenCurrent();
                break;
            case MenuAction.VolDown:
            case MenuAction.VolUp:
                _audio?.AdjustStreamVolume(Android.Media.Stream.Music,
                    action == MenuAction.VolUp ? Adjust.Raise : Adjust.Lower,
                    source == Source.Touch ? VolumeNotificationFlags.ShowUi : 0);
                break;
            case MenuAction.Shuffle:
                _playlist.Shuffle = !_playlist.Shuffle;
                _settings.Shuffle = _playlist.Shuffle;
                break;
            case MenuAction.Repeat:
                _playlist.Repeat = Playlist.NextRepeatMode(_playlist.Repeat);
                _settings.Repeat = _playlist.Repeat;
                break;
            case MenuAction.Recenter:
                _renderer.TouchPitch = 0;
                _renderer.RequestRecenter();
                break;
            case MenuAction.OpenBrowser:
                // The browser in the headset, or the phone's one when the viewer is off.
                CloseWindow(all: true);
                StartActivity(_settings.StereoView ? VrBrowserActivity.CreateIntent(this, fromPlayer: true) : BrowserActivity.CreateIntent(this));
                return;
            case MenuAction.Exit:
                // In the headset the list is out of sight: ask first. A touch is deliberate.
                if (source == Source.Touch) { Finish(); return; }
                Ask(new ConfirmModel(T("Back to the list?"), T("The video list is on the phone's screen: you will have to take off the headset."),
                    T("← List"), MenuAction.Exit, Danger: false), source);
                return;
            case MenuAction.ConfirmYes:
                if (_confirm is not { } confirm) { CloseWindow(all: false); return; }
                _confirm = null;
                CloseWindow(all: false);
                RunConfirmed(confirm.Action, confirm.Arg);
                return;

            // Windows
            case MenuAction.Open: OpenWindow((WindowKind)arg, source); return;
            case MenuAction.Tab: _settingsTab = arg; break;
            case MenuAction.Hide: CloseWindow(all: true); return;
            case MenuAction.Back:
            case MenuAction.Done: CloseWindow(all: false); return;

            // Horizon
            case MenuAction.PitchUp: AdjustHorizon(0.5f, 0, 0); break;
            case MenuAction.PitchDown: AdjustHorizon(-0.5f, 0, 0); break;
            case MenuAction.RollLeft: AdjustHorizon(0, 0.5f, 0); break;
            case MenuAction.RollRight: AdjustHorizon(0, -0.5f, 0); break;
            case MenuAction.YawLeft: AdjustHorizon(0, 0, 5f); break;
            case MenuAction.YawRight: AdjustHorizon(0, 0, -5f); break;
            case MenuAction.ResetHorizon:
                _state.Pitch = _state.Roll = _state.Yaw = 0;
                SaveVideoState();
                break;
            case MenuAction.SetHorizon: StartHorizonCapture(); return;
            case MenuAction.RecenterAim: StartCenterCapture(); return;
            case MenuAction.DeleteVideo: AskDeleteCurrentVideo(source); return;
            case MenuAction.MoveVideo: AskMoveCurrentVideo(source); return;
            case MenuAction.MoveTo: MoveCurrentVideo(arg); return;
            case MenuAction.MovePage:
                if (_moveModel is { } mm) _moveModel = mm with { Page = Math.Clamp(mm.Page + arg, 0, mm.PageCount - 1) };
                break;
            case MenuAction.DeleteToTrash: DeleteCurrentVideo(toTrash: true); return;
            case MenuAction.DeletePermanently: DeleteCurrentVideo(toTrash: false); return;
            case MenuAction.AllowSilentTrash:
                if (VideoTrash.ManageMediaSettings(this) is { } settings)
                {
                    Notify(T("Take off the headset: allow VrView in the phone's settings, then come back"), longer: true);
                    try { StartActivity(settings); } catch (Android.Content.ActivityNotFoundException) { }
                }
                return;

            // Spots
            case MenuAction.SpotAdd: AddSpot(); break;
            case MenuAction.SpotPrev: JumpToSpot(SpotList.Previous(_state.Spots, Position), T("No bookmarks before this point")); break;
            case MenuAction.SpotNext: JumpToSpot(SpotList.Next(_state.Spots, Position), T("No bookmarks after this point")); break;
            case MenuAction.SpotPagePrev: _spotPage = Math.Max(0, _spotPage - 1); break;
            case MenuAction.SpotPageNext: _spotPage = Math.Min(SpotsModel().PageCount - 1, _spotPage + 1); break;
            case MenuAction.SpotDelete: DeleteSelectedSpot(); break;
            case MenuAction.SpotSlot: UseSpot(_spotPage * Core.SpotsModel.PerPage + arg); break;

            // Format editor
            case MenuAction.FormatProjection:
                EditFormat(f => f with { Projection = (Projection)arg });
                break;
            case MenuAction.FormatEyes:
                EditFormat(f => f with { Stereo = (StereoMode)arg, SwapEyes = (StereoMode)arg != StereoMode.Mono && f.SwapEyes });
                break;
            case MenuAction.FormatSwap: EditFormat(f => f with { SwapEyes = f.IsStereo && !f.SwapEyes }); break;
            case MenuAction.FormatLens: EditFormat(f => f with { Lens = (FisheyeLens)(((int)f.Lens + 1) % 3) }); break;
            case MenuAction.ParamSet:
            case MenuAction.ParamMinus:
            case MenuAction.ParamPlus:
            case MenuAction.ParamReset:
                ChangeParam((Param)arg, action, fraction);
                break;
            case MenuAction.NadirToggle: EditFormat(f => f with { NadirDeg = f.NadirDeg > 0 ? 0 : 30 }); break;
            case MenuAction.HorizonToggle:
                if (_state.HasHorizon)
                {
                    _state.Pitch = _state.Roll = _state.Yaw = 0;
                    SaveVideoState();
                }
                else { StartHorizonCapture(); return; }
                break;
            case MenuAction.FormatScope: SetScope((FormatScope)arg); break;
            case MenuAction.FormatAuto: FormatToAuto(); break;

            // Settings
            case MenuAction.StereoView: if ((arg == 0) != _settings.StereoView) ToggleStereoView(); break;
            case MenuAction.LensLevel: _settings.LensLevel = arg; break;
            case MenuAction.GazeClick: _settings.GazeClick = !_settings.GazeClick; break;
            case MenuAction.ControlsSize:
                _settings.ControlsSize = arg;
                ApplyOverlaySize();
                break;
            case MenuAction.EdgeButtons:
                _settings.EdgeButtonsOn = arg != 0;
                if (arg != 0) _settings.EdgeFollowHead = arg == 2;
                break;
            case MenuAction.LookDownMenu: _settings.LookDownMenu = !_settings.LookDownMenu; break;
            case MenuAction.TrackingMode:
                _settings.Tracking = (TrackingMode)arg;
                _tracker.Mode = (TrackingMode)arg;
                break;
            case MenuAction.Calibrate:
                _tracker.Calibrate();
                Notify(T("Keep the phone still for 5 seconds"));
                break;
            case MenuAction.AutoRecenter: _settings.AutoRecenter = !_settings.AutoRecenter; break;
            case MenuAction.Quality: _settings.HighQuality = arg == 0; break;
            case MenuAction.MeshDetail: _settings.DenseMesh = arg == 1; break;
            case MenuAction.ShowFps: _settings.ShowFps = !_settings.ShowFps; break;
            case MenuAction.ViewerReset:
                _settings.ViewerUrl = null;
                if (_settings.LensLevel == 3) _settings.LensLevel = 0;
                break;
            case MenuAction.ProfileUse: UseProfile(arg, source); break;
            case MenuAction.ProfileDelete:
                if (arg >= 0 && arg < ProfileNames().Length)
                    Ask(new ConfirmModel(F("Delete the profile “{0}”?", ProfileNames()[arg]),
                        T("Folders and videos that use it keep its format."), T("Delete"), MenuAction.ProfileDelete, arg), source);
                return;
            case MenuAction.ProfilePage: _profilePage = arg; break;
            case MenuAction.ClearVideo:
                Ask(new ConfirmModel(T("Forget this video's data?"),
                    T("Its position, bookmarks, cuts, format and horizon are deleted (the video itself stays)."), T("Forget"), MenuAction.ClearVideo), source);
                return;
            case MenuAction.ClearFolder:
                Ask(new ConfirmModel(T("Forget the folder's format?"),
                    T("Its videos go back to the format worked out from their names and files."), T("Forget"), MenuAction.ClearFolder), source);
                return;
            case MenuAction.CalibrationStep:
                if (arg > 3) { CloseWindow(all: false); return; }
                _calibrationStep = Math.Clamp(arg, 1, 3);
                break;

            // Library
            case MenuAction.LibraryFolder: LoadLibraryFolder(arg); break;
            case MenuAction.LibrarySubfolders:
                _settings.IncludeSubfolders = !_settings.IncludeSubfolders;
                if (_library is { Folder: >= 0 } sub) LoadLibraryFolder(sub.Folder);
                break;
            case MenuAction.LibraryFilter:
                if (_library is { } lf) { lf.Filter = arg; lf.Page = 0; RebuildLibraryView(); }
                break;
            case MenuAction.LibrarySort:
                if (_library is { } ls) { ls.Sort = Math.Clamp(arg, 0, LibraryModel.SortLabels.Length - 1); ls.Page = 0; RebuildLibraryView(); }
                break;
            case MenuAction.LibraryFolderPage: if (_library is { } lfp) lfp.FolderPage = arg; break;
            case MenuAction.LibraryPagePrev: if (_library is { } lp) lp.Page = Math.Max(0, lp.Page - 1); break;
            case MenuAction.LibraryPageNext: if (_library is { } ln) ln.Page++; break;
            case MenuAction.LibraryItem: PlayFromLibrary(arg); return;
            case MenuAction.LibraryContinue: ContinueLast(); return;

            // Tracks
            case MenuAction.AudioTrack: SelectAudio(arg); break;
            case MenuAction.SubtitleTrack: SelectSubtitle(arg); break;
            case MenuAction.TracksPage: _tracksPage = arg; break;

            // Edit mode and cuts
            default: HandleEditAction(action, arg); break;
        }
        PushConfig();
        RefreshUi();
    }

    private void StartHorizonCapture()
    {
        CloseWindow(all: true);
        ShowOverlay(false);
        _glView.QueueEvent(() => _renderer.StartHorizonCapture());
        if (!_settings.StereoView)
            Notify(T("Tilt the phone until the line matches the horizon, then hold still"), longer: true);
    }

    private void StartCenterCapture()
    {
        CloseWindow(all: true);
        ShowOverlay(false);
        _renderer.TouchPitch = 0;
        _glView.QueueEvent(() => _renderer.StartCenterCapture());
        if (!_settings.StereoView)
            Notify(T("Point the phone at what should be in front and hold still"), longer: true);
    }

    /// <summary>Opens the "Are you sure?" window; the action runs only after "yes".</summary>
    private void Ask(ConfirmModel confirm, Source source)
    {
        _confirm = confirm;
        OpenWindow(WindowKind.Confirm, source);
    }

    private void RunConfirmed(MenuAction action, int arg)
    {
        switch (action)
        {
            case MenuAction.Exit: Finish(); return;
            case MenuAction.ProfileDelete: DeleteProfile(arg); break;
            case MenuAction.ClearVideo: ClearVideoData(); break;
            case MenuAction.ClearFolder:
                if (_stateItem is { } folderItem) _store.SetFolder(folderItem, null);
                RefreshFormat();
                Notify(T("Folder format forgotten"));
                break;
        }
        PushConfig();
        RefreshUi();
    }

    private DeleteModel? _deleteModel;
    private MoveModel? _moveModel;
    private VideoMover.Options? _moveOptions;

    /// <summary>Lists, in a window of the viewer, the folders the playing video can be moved to.</summary>
    private void AskMoveCurrentVideo(Source source)
    {
        if (Current is not { } item || VideoMover.For(ContentResolver!, item) is not { } options)
        {
            Notify(T("Only videos of a chosen folder can be moved"));
            return;
        }
        _moveOptions = options;
        _moveModel = new MoveModel(System.IO.Path.GetFileName(item.Name), options.RootName, options.Folders.Select(f => f.Path).ToList());
        OpenWindow(WindowKind.Move, source);
    }

    /// <summary>Moves the playing video to another folder of the chosen one, and goes on playing it from where it was.</summary>
    private void MoveCurrentVideo(int index)
    {
        if (Current is not { } item || _moveOptions is not { } options || index < 0 || index >= options.Folders.Count) return;
        string label = VideoMover.Label(options, options.Folders[index].Path);
        SaveCurrentPosition();
        ReleasePlayer(); // the position is saved; nothing more is written under the old name
        try
        {
            var newItem = VideoMover.Move(ContentResolver!, _store, _settings, item, options, index);
            if (_library is { } lib)
                lib.Items = lib.Items.Select(i => i.Location == item.Location ? newItem : i).ToList();
            var items = _playlist.Items.Select(i => i.Location == item.Location ? newItem : i).ToList();
            _playlist = new Playlist(items, Math.Max(0, _playlist.CurrentIndex), _settings.Shuffle, _settings.Repeat);
            Notify(F("Moved to {0}", label));
        }
        catch (InvalidOperationException ex)
        {
            Notify(ex.Message, longer: true);
        }
        catch (Java.Lang.Exception ex)
        {
            Notify(F("Could not move the video: {0}", ex.Message), longer: true);
        }
        CloseWindow(all: true);
        _stateItem = null; // the old name may be gone: OpenCurrent must not save under it
        OpenCurrent();
    }

    /// <summary>Asks, in a window of the viewer, before deleting the playing video.</summary>
    private void AskDeleteCurrentVideo(Source source)
    {
        if (Current is not { } item) return;
        if (_prepared && _player.IsPlaying) _player.Pause();
        _deleteModel = VideoTrash.Options(this, item) with { SizeBytes = Math.Max(0, item.SizeBytes), FolderBytes = FolderBytes(item) };
        OpenWindow(WindowKind.Delete, source);
    }

    /// <summary>All the videos of the folder the video is in (from the library when it is open on that folder).</summary>
    private long FolderBytes(MediaItem item)
    {
        var all = _library is { } lib && lib.Items.Any(i => i.Location == item.Location) ? lib.Items : _playlist.Items;
        return all.Where(i => !i.IsRemote).Sum(i => Math.Max(0, i.SizeBytes));
    }

    /// <summary>Deletes the playing video (to the trash or for good); once it is gone, plays the next one.</summary>
    private void DeleteCurrentVideo(bool toTrash)
    {
        if (Current is not { } item) return;
        long size = Math.Max(0, item.SizeBytes), left = Math.Max(0, FolderBytes(item) - size);
        CloseWindow(all: true);
        if (_prepared && _player.IsPlaying) _player.Pause();
        Action deleted = () =>
        {
            if (_settings.LastVideoUri == item.Location) _settings.LastVideoUri = null;
            _library?.Items.RemoveAll(i => i.Location == item.Location);
            var rest = _playlist.Items.Where(i => i.Location != item.Location).ToList();
            ReleasePlayer(); // so no position is saved for a video that is gone
            if (rest.Count == 0) { Finish(); return; }
            int index = Math.Min(_playlist.CurrentIndex, rest.Count - 1);
            _playlist = new Playlist(rest, index, _settings.Shuffle, _settings.Repeat);
            OpenCurrent();
            // How much space it gave back (the trash frees it only once it empties, after 30 days).
            if (size > 0)
                Notify(toTrash
                    ? F("{0} moved to the trash (freed when it empties) · the folder now has {1}", DownloadText.Size(size), DownloadText.Size(left))
                    : F("{0} freed · the folder now has {1}", DownloadText.Size(size), DownloadText.Size(left)), longer: true);
        };
        Action<string> notify = text => Notify(text);
        if (toTrash) VideoTrash.ToTrash(this, item, notify, deleted);
        else VideoTrash.DeletePermanently(this, item, notify, deleted);
    }

    private void AdjustHorizon(float pitch, float roll, float yaw)
    {
        _state.Pitch = Math.Clamp(_state.Pitch + pitch, -90f, 90f);
        _state.Roll = VideoState.NormalizeAngle(_state.Roll + roll);
        _state.Yaw = VideoState.NormalizeAngle(_state.Yaw + yaw);
        SaveVideoState();
    }

    private void ToggleStereoView()
    {
        _settings.StereoView = !_settings.StereoView;
        _renderer.TouchYaw = 0;
        _renderer.TouchPitch = 0;
        _renderer.RequestRecenter();
        if (_windows.Count > 0) _touchWindows = !_settings.StereoView || _touchWindows;
        PushConfig();
        RefreshUi();
    }

    // ---- Format ----

    /// <summary>Works out the format again from this video, its folder, the file and its name.</summary>
    private void RefreshFormat()
    {
        if (_stateItem is not { } item) return;
        _choice = FormatResolver.Resolve(new FormatInputs(_state.FormatOverride, _state.Profile, _store.GetFolder(item),
            _store.Profiles(item), item.Name, _videoWidth, _videoHeight, MediaInfoReader.FormatOf(_spherical, _videoWidth, _videoHeight)));
        PushConfig();
    }

    /// <summary>Applies a change to the format where the editor saves (this video, the folder or a profile).</summary>
    private void EditFormat(Func<VideoFormat, VideoFormat> change, bool flush = true)
    {
        if (_stateItem is not { } item) return;
        var f = change(CurrentFormat);
        if (f.Projection == Projection.Mesh && _spherical?.LeftMesh is null) return;
        bool tags = FormatDetector.HasTags(item.Name);
        switch (EditScope)
        {
            case FormatScope.Folder:
                _store.SetFolder(item, new FolderEntry { Format = f }, flush);
                // The folder does not apply to names with format tags: keep this video in step.
                _state.FormatOverride = tags ? f : null;
                _state.Profile = null;
                break;
            case FormatScope.Profile when _store.CanUseProfiles(item):
                {
                    string name = _store.GetFolder(item)?.Profile ?? _state.Profile ?? _store.NewProfileName(item, f.ShortLabel);
                    _store.SetProfile(item, name, f, flush);
                    if (_store.GetFolder(item)?.Profile != name) _store.SetFolder(item, new FolderEntry { Profile = name }, flush);
                    _state.FormatOverride = null;
                    _state.Profile = tags ? name : null;
                    break;
                }
            default:
                _state.FormatOverride = f;
                _state.Profile = null;
                break;
        }
        _store.Save(item, _state, flush);
        RefreshFormat();
        SpotsChanged();
    }

    private void SetScope(FormatScope scope)
    {
        if (_stateItem is { } item && scope == FormatScope.Profile && !_store.CanUseProfiles(item))
        {
            Notify(T("Profiles are saved in vrview.json: choose the folder in the list so it can be written to."), longer: true);
            return;
        }
        _editScope = scope;
        // Moves the format as it is now to the chosen place.
        EditFormat(f => f);
        Notify(scope switch
        {
            FormatScope.Folder => T("Format saved for the whole folder"),
            FormatScope.Profile => F("Format saved in the profile “{0}”", _choice.Profile),
            _ => T("Format saved for this video only"),
        });
    }

    /// <summary>"Back to automatic": forgets the format where the editor saves.</summary>
    private void FormatToAuto()
    {
        if (_stateItem is not { } item) return;
        if (EditScope is FormatScope.Folder or FormatScope.Profile) _store.SetFolder(item, null);
        _state.FormatOverride = null;
        _state.Profile = null;
        _store.Save(item, _state, flush: true);
        _editScope = null;
        RefreshFormat();
        SpotsChanged();
        Notify(F("Format: {0} ({1})", CurrentFormat.Label, _choice.Note));
    }

    private void ChangeParam(Param p, MenuAction action, float fraction)
    {
        var spec = Core.Params.Spec(p);
        if (Core.Params.IsFormatParam(p))
        {
            // Sliders and auto-repeating − / + write the file later (periodic flush / closing the window).
            bool flush = action == MenuAction.ParamReset;
            EditFormat(f => action switch
            {
                MenuAction.ParamSet => Core.Params.Set(f, p, spec.FromFraction(fraction)),
                MenuAction.ParamMinus => Core.Params.Step(f, p, -1),
                MenuAction.ParamPlus => Core.Params.Step(f, p, +1),
                _ => Core.Params.Reset(f, p),
            }, flush);
            return;
        }
        float value = GetSetting(p);
        value = action switch
        {
            MenuAction.ParamSet => spec.FromFraction(fraction),
            MenuAction.ParamMinus => spec.Clamp(value - spec.Step),
            MenuAction.ParamPlus => spec.Clamp(value + spec.Step),
            _ => spec.Standard,
        };
        switch (p)
        {
            case Param.Ipd: _settings.IpdShift = value / 100f; break;
            case Param.Zoom: _settings.ActiveFov = value; break;
            case Param.MenuShift: _settings.MenuShift = value / 100f; break;
            case Param.Opacity:
                _settings.ControlsOpacity = value / 100f;
                ApplyOverlaySize();
                break;
            case Param.DwellTime: _settings.DwellSeconds = value; break;
            case Param.EdgeAngle: _settings.EdgeButtonsAngle = value; break;
            case Param.SubtitleSize: _settings.SubtitleSize = value; break;
        }
    }

    private float GetSetting(Param p) => p switch
    {
        Param.Ipd => _settings.IpdShift * 100f,
        Param.Zoom => _settings.ActiveFov,
        Param.MenuShift => _settings.MenuShift * 100f,
        Param.Opacity => _settings.ControlsOpacity * 100f,
        Param.DwellTime => _settings.DwellSeconds,
        Param.EdgeAngle => _settings.EdgeButtonsAngle,
        Param.SubtitleSize => _settings.SubtitleSize,
        _ => 0,
    };

    private string[] ProfileNames() => _stateItem is { } item ? [.. _store.Profiles(item).Keys] : [];

    private void UseProfile(int index, Source source)
    {
        var names = ProfileNames();
        if (_stateItem is not { } item || index < 0 || index >= names.Length) return;
        string name = names[index];
        if (source == Source.Touch)
        {
            // On the touch screen a profile can also be renamed.
            new AlertDialog.Builder(this)
                .SetTitle(F("Profile “{0}”", name))!
                .SetItems([T("Use in this folder"), T("Rename…")], (_, e) =>
                {
                    if (e.Which == 0) ApplyProfileToFolder(item, name);
                    else RenameProfile(item, name);
                })!
                .Show();
            return;
        }
        ApplyProfileToFolder(item, name);
    }

    private void ApplyProfileToFolder(MediaItem item, string name)
    {
        _store.SetFolder(item, new FolderEntry { Profile = name });
        Notify(F("The folder uses the profile “{0}” (videos without tags in their name)", name));
        RefreshFormat();
        RefreshUi();
    }

    private void RenameProfile(MediaItem item, string name)
    {
        var input = new EditText(this) { Text = name };
        input.SetSingleLine(true);
        new AlertDialog.Builder(this)
            .SetTitle(T("New profile name"))!
            .SetView(input)!
            .SetPositiveButton(T("Save"), (_, _) =>
            {
                if (!_store.RenameProfile(item, name, input.Text ?? ""))
                    Notify(T("That name already exists or is empty"));
                RefreshFormat();
                RefreshUi();
            })!
            .SetNegativeButton(T("Cancel"), (_, _) => { })!
            .Show();
    }

    private void DeleteProfile(int index)
    {
        var names = ProfileNames();
        if (_stateItem is not { } item || index < 0 || index >= names.Length) return;
        _store.DeleteProfile(item, names[index]);
        _state = _store.Get(item);
        RefreshFormat();
        Notify(F("Profile “{0}” deleted (whatever used it keeps its format)", names[index]));
    }

    private void ClearVideoData()
    {
        if (_stateItem is not { } item) return;
        _state = new VideoState();
        _store.Save(item, _state, flush: true);
        RefreshFormat();
        SpotsChanged();
        Notify(T("This video's data deleted"));
    }

    // ---- Spots ----

    private void AddSpot()
    {
        if (!_prepared) return;
        long pos = Position;
        if (!SpotList.Add(_state.Spots, pos))
        {
            Notify(T("There is already a bookmark here"));
            return;
        }
        SaveVideoState();
        SpotsChanged();
        // Show the page that contains the new spot.
        _spotPage = Array.IndexOf(_spots, pos) / Core.SpotsModel.PerPage;
        Notify(F("Bookmark at {0}", MediaUtil.FormatTime(pos)));
    }

    private void JumpToSpot(long? spot, string noneMessage)
    {
        if (spot is { } ms) SeekTo(ms);
        else Notify(_state.Spots.Count == 0 ? T("No bookmarks yet") : noneMessage);
    }

    /// <summary>
    /// A spot thumbnail was chosen: jump to it and select it (the window stays open, so it can be deleted).
    /// Looking at thumbnails never deletes anything.
    /// </summary>
    private void UseSpot(int index)
    {
        if (index < 0 || index >= _state.Spots.Count) return;
        _spotSelected = index;
        SeekTo(_state.Spots[index]);
    }

    private void DeleteSelectedSpot()
    {
        int index = _spotSelected;
        if (index < 0 || index >= _state.Spots.Count) return;
        long ms = _state.Spots[index];
        _state.Spots.RemoveAt(index);
        _state.SpotNames.Remove(ms);
        _spotSelected = -1;
        SaveVideoState();
        SpotsChanged();
        _spotPage = Math.Min(_spotPage, SpotsModel().PageCount - 1);
        Notify(F("Bookmark deleted ({0})", MediaUtil.FormatTime(ms)));
    }

    /// <summary>Touch only: names the spot at the current position (creating it if needed).</summary>
    private void NameSpot()
    {
        if (!_prepared) return;
        long pos = Position;
        long? near = _state.Spots.Cast<long?>().FirstOrDefault(s => Math.Abs(s!.Value - pos) < 3000);
        long at = near ?? pos;
        var input = new EditText(this) { Text = _state.SpotNames.GetValueOrDefault(at, "") };
        input.SetSingleLine(true);
        new AlertDialog.Builder(this)
            .SetTitle(F("Bookmark name at {0}", MediaUtil.FormatTime(at)))!
            .SetView(input)!
            .SetPositiveButton(T("Save"), (_, _) =>
            {
                if (near is null) SpotList.Add(_state.Spots, at);
                string name = (input.Text ?? "").Trim();
                if (name.Length > 0) _state.SpotNames[at] = name;
                else _state.SpotNames.Remove(at);
                SaveVideoState();
                SpotsChanged();
                RefreshUi();
            })!
            .SetNegativeButton(T("Cancel"), (_, _) => { })!
            .Show();
    }

    /// <summary>Refreshes the spot snapshots and asks for any missing thumbnails.</summary>
    private void SpotsChanged()
    {
        if (_spotSelected >= 0 && (_spotSelected >= _state.Spots.Count ||
            _spots.Length <= _spotSelected || _state.Spots[_spotSelected] != _spots[_spotSelected])) _spotSelected = -1;
        _spots = _state.Spots.ToArray();
        _spotNames = _spots.Select(s => _state.SpotNames.GetValueOrDefault(s, "")).ToArray();
        _spotTicksDuration = -1;
        CutsChanged();
        if (_stateItem is { } item)
        {
            // Also for web videos, so no picture of the previous video is shown; their frames are not decoded.
            _frames.SetVideo(item.Location, CurrentFormat);
            if (item.IsRemote) return;
            _frames.Request(_spots);
            _frames.Request(_cuts.Select(c => c.FromMs));
        }
    }

    private SpotsModel SpotsModel() => new(_spots, _spotNames, _spotPage, _spotSelected, _frames.Version);

    // ---- Pictures ----

    private Bitmap? Picture(UiElement e) => e.Kind switch
    {
        UiKind.Preview => _frames.Raw,
        UiKind.Thumb when e.Action is MenuAction.SpotSlot or MenuAction.CutSlot => _frames.Get(e.Ms),
        UiKind.Thumb when e.Action == MenuAction.LibraryItem && _library is { } lib && e.Ms >= 0 && e.Ms < lib.View.Count =>
            _libThumbs.Get(lib.View[(int)e.Ms].Location),
        _ => null,
    };

    /// <summary>Frame for the preview above the seek bar (GL thread; decoding is started if needed).</summary>
    private Bitmap? SeekPreview(long ms)
    {
        if (_stateItem is not { IsRemote: false }) return null;
        var bmp = _frames.Get(ms);
        if (bmp is null) _frames.Request([ms]);
        return bmp;
    }

    private void PicturesChanged()
    {
        _renderer.PicturesVersion++;
        _windowView.Repaint();
        if (_library is not null) RefreshUi();
    }

    // ---- Tracks ----

    private void ReadTracks()
    {
        if (_player is null || !_prepared) return;
        try
        {
            var infos = _player.GetTrackInfo() ?? [];
            var audio = new List<(int, string)>();
            var subs = new List<(int, string)>();
            for (int i = 0; i < infos.Length; i++)
            {
                var t = infos[i];
                string lang = t.Language is { Length: > 0 } l && l != "und" ? new CultureInfo(l).NativeName : "";
                if (t.TrackType == MediaTrackType.Audio) audio.Add((i, lang.Length > 0 ? lang : F("Track {0}", audio.Count + 1)));
                else if (t.TrackType == MediaTrackType.Timedtext) subs.Add((i, lang.Length > 0 ? lang : F("Subtitles {0}", subs.Count + 1)));
            }
            // Files added with AddTimedTextSource come last, in the order they were added.
            int embedded = subs.Count - _addedSubtitleFiles.Count;
            for (int k = Math.Max(0, embedded); k < subs.Count; k++)
                subs[k] = (subs[k].Item1, _addedSubtitleFiles[k - embedded]);
            _audioTracks = audio.Count > 1 ? audio.ToArray() : [];
            _subtitleTracks = subs.ToArray();
            if (OperatingSystem.IsAndroidVersionAtLeast(21) && _audioTracks.Length > 0)
            {
                int selected = _player.GetSelectedTrack(MediaTrackType.Audio);
                _selectedAudio = Array.FindIndex(_audioTracks, a => a.Index == selected);
            }
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or CultureNotFoundException)
        {
            Android.Util.Log.Warn("VrView", "Track info failed: " + ex.Message);
        }
    }

    /// <summary>Subtitle files next to the video become selectable tracks.</summary>
    private void AddSubtitleFiles()
    {
        if (_player is null || !_prepared) return;
        bool added = false;
        foreach (var (name, uri) in _subtitleFiles)
        {
            if (_addedSubtitleFiles.Contains(name)) continue;
            _addedSubtitleFiles.Add(name);
            try
            {
                _player.AddTimedTextSource(this, uri, "application/x-subrip");
                added = true;
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or ArgumentException)
            {
                _addedSubtitleFiles.Remove(name);
                Android.Util.Log.Warn("VrView", $"Subtitle {name} failed: {ex.Message}");
            }
        }
        if (added) ReadTracks();
    }

    private void SelectAudio(int index)
    {
        if (_player is null || index < 0 || index >= _audioTracks.Length) return;
        try
        {
            _player.SelectTrack(_audioTracks[index].Index);
            _selectedAudio = index;
        }
        catch (Java.Lang.Exception ex) { Notify(F("Could not change the audio: {0}", ex.Message)); }
    }

    private void SelectSubtitle(int index)
    {
        if (_player is null) return;
        try
        {
            if (_selectedSubtitle >= 0 && _selectedSubtitle < _subtitleTracks.Length)
                _player.DeselectTrack(_subtitleTracks[_selectedSubtitle].Index);
            _selectedSubtitle = -1;
            _subtitle = null;
            if (index >= 0 && index < _subtitleTracks.Length)
            {
                _player.SelectTrack(_subtitleTracks[index].Index);
                _selectedSubtitle = index;
            }
        }
        catch (Java.Lang.Exception ex) { Notify(F("Could not change the subtitles: {0}", ex.Message)); }
    }

    private void OnTimedText(string? text)
    {
        _subtitle = string.IsNullOrWhiteSpace(text) ? null : text;
        PushConfig();
    }

    // ---- Library ----

    private sealed class LibraryState
    {
        public List<string> Trees = [];
        public string[] Names = [];
        public int Folder;
        public List<MediaItem> Items = [];
        public List<MediaItem> View = [];
        public bool Loading;
        public int Filter, Sort, Page, FolderPage;
        public CancellationTokenSource? Scan;
        public string Summary = "";
    }

    private LibraryState? _library;
    private int _downloadsSeen;

    private void EnsureLibrary()
    {
        if (_library is not null) return;
        var lib = _library = new LibraryState();
        var allowed = ContentResolver!.PersistedUriPermissions.Where(p => p.IsReadPermission).Select(p => p.Uri!.ToString()!).ToHashSet();
        lib.Trees = _settings.RecentFolders.Where(allowed.Contains).ToList();
        string? currentTree = Current is { } c ? MediaUtil.TreeOf(c.Location) : null;
        if (currentTree is not null && !lib.Trees.Contains(currentTree)) lib.Trees.Insert(0, currentTree);
        lib.Names = lib.Trees.Select(t => FolderScanner.FolderName(ContentResolver!, Uri.Parse(t)!)).ToArray();
        // Start with the playing list itself.
        lib.Folder = currentTree is not null ? lib.Trees.IndexOf(currentTree) : -1;
        lib.FolderPage = Math.Max(0, lib.Folder) / LibraryModel.FoldersPerPage;
        lib.Items = _playlist.Items.ToList();
        RebuildLibraryView();
    }

    private void LoadLibraryFolder(int index)
    {
        if (_library is not { } lib || index < 0 || index >= lib.Trees.Count) return;
        lib.Scan?.Cancel();
        var cts = lib.Scan = new CancellationTokenSource();
        lib.Folder = index;
        lib.Page = 0;
        lib.Loading = true;
        lib.Items = [];
        RebuildLibraryView();
        var tree = Uri.Parse(lib.Trees[index])!;
        bool recursive = _settings.IncludeSubfolders;
        Task.Run(() =>
        {
            List<MediaItem> found;
            try
            {
                FolderSettingsFile.Reload(ContentResolver!, tree.ToString()!);
                found = FolderScanner.Scan(ContentResolver!, tree, recursive, cts.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is Java.Lang.Exception or IOException) { found = []; }
            RunOnUiThread(() =>
            {
                if (cts.IsCancellationRequested || _library != lib) return;
                lib.Loading = false;
                lib.Items = found;
                RebuildLibraryView();
                RefreshUi();
            });
        });
    }

    private VideoFormat LibraryFormat(MediaItem item, VideoState st) => LibraryQuery.FormatOf(_store, item, st);

    private void RebuildLibraryView()
    {
        if (_library is not { } lib) return;
        var rows = LibraryQuery.Apply(lib.Items, lib.Filter, lib.Sort, _store, Progress);
        lib.Summary = LibraryQuery.Summary(lib.Filter, rows);
        lib.View = rows.Select(r => r.Item).ToList();
        int pages = Math.Max(1, (lib.View.Count + LibraryModel.PerPage - 1) / LibraryModel.PerPage);
        lib.Page = Math.Clamp(lib.Page, 0, pages - 1);
    }

    private float Progress(MediaItem item, VideoState st)
    {
        long d = _libThumbs.Duration(item.Location);
        return d > 0 ? Math.Clamp((float)st.PositionMs / d, 0f, 1f) : st.PositionMs > 0 ? 0.01f : 0f;
    }

    private LibraryModel BuildLibraryModel()
    {
        if (_library is not { } lib) return LibraryModel.Empty;
        int pages = Math.Max(1, (lib.View.Count + LibraryModel.PerPage - 1) / LibraryModel.PerPage);
        var page = lib.View.Skip(lib.Page * LibraryModel.PerPage).Take(LibraryModel.PerPage).ToList();
        var entries = page.Select((item, i) =>
        {
            var st = _store.Get(item);
            var f = LibraryFormat(item, st);
            _libThumbs.Request(item, f);
            long d = _libThumbs.Duration(item.Location);
            var parts = new List<string>();
            if (d > 0) parts.Add(MediaUtil.FormatTime(d));
            if (st.Spots.Count > 0) parts.Add(BookmarkCount(st.Spots.Count));
            if (st.IsNew) parts.Add(T("new"));
            else if (st.Watched && st.PositionMs == 0) parts.Add(T("✓ watched"));
            if (st.Cuts.Count > 0) parts.Add("✂ " + st.Cuts.Count);
            if (item.IsRemote) parts.Add("web");
            string name = item.Name[(item.Name.LastIndexOf('/') + 1)..];
            return new LibraryEntry(lib.Page * LibraryModel.PerPage + i, System.IO.Path.GetFileNameWithoutExtension(name),
                f.ShortLabel, string.Join(" · ", parts), Progress(item, st), item.Location == Current?.Location);
        }).ToArray();
        return new LibraryModel(lib.Names, Math.Max(0, lib.Folder), lib.Filter, lib.Sort, lib.Page, pages, lib.View.Count,
            entries, _settings.LastVideoName, _playlist.Shuffle, _playlist.Repeat, lib.Loading, _libThumbs.Version,
            _settings.IncludeSubfolders, lib.FolderPage, lib.Summary, lib.Items.Where(i => !i.IsRemote).Sum(i => Math.Max(0, i.SizeBytes)));
    }

    private void PlayFromLibrary(int slot)
    {
        if (_library is not { } lib) return;
        int index = lib.Page * LibraryModel.PerPage + slot;
        if (index < 0 || index >= lib.View.Count) return;
        CloseWindow(all: true);
        PlayItems(lib.View, index);
    }

    private void ContinueLast()
    {
        string? uri = _settings.LastVideoUri;
        if (uri is null) return;
        CloseWindow(all: true);
        int idx = _playlist.Items.ToList().FindIndex(i => i.Location == uri);
        if (idx >= 0)
        {
            if (idx != _playlist.CurrentIndex) { SaveCurrentPosition(); _playlist.JumpTo(idx); OpenCurrent(); }
            return;
        }
        PlayItems([new MediaItem(uri, _settings.LastVideoName ?? T("video"))], 0);
    }

    // ---- Info ----

    private string[] BuildInfo()
    {
        var item = _stateItem;
        var f = _facts;
        var rows = new List<string>();
        void Row(string key, string value) { rows.Add(key); rows.Add(value); }
        string name = item?.Name ?? "";
        Row(T("File"), name);
        if (item is { IsRemote: true })
        {
            Row(T("Source"), F("web video · {0}", System.Uri.TryCreate(item.Location, UriKind.Absolute, out var u) ? u.Host : ""));
            if (item.PageUrl is { } page) Row(T("Page"), page);
            Row(T("Video"), $"{_videoWidth}×{_videoHeight} · {MediaUtil.FormatTime(Duration)}");
        }
        else if (f is null) Row(T("Reading"), T("file information…"));
        else
        {
            Row(T("Size"), $"{FormatBytes(f.SizeBytes)} · {MediaUtil.FormatTime(f.DurationMs > 0 ? f.DurationMs : Duration)}");
            string depth = f.BitDepth > 8 ? $" {f.BitDepth} bit" : "";
            int w = f.Width > 0 ? f.Width : _videoWidth, h = f.Height > 0 ? f.Height : _videoHeight;
            Row(T("Video"), $"{w}×{h} · {(f.FrameRate > 0 ? f.FrameRate.ToString("0.##", CultureInfo.InvariantCulture) + " fps" : "? fps")} · {f.Codec}{depth}");
            if (f.Bitrate > 0) Row(T("Bitrate"), $"{f.Bitrate / 1e6:0.0} Mb/s");
            Row(T("Decoder"), f.Decoder.Length == 0 ? T("none found: this phone may not be able to play this video")
                : f.HardwareDecoder ? F("hardware ✓ ({0})", f.Decoder) : F("software, may be slow ({0})", f.Decoder));
            Row(T("Frames shown"), f.FrameRate > 0 ? F("{0:0.#} per second of {1:0.#}", _renderer.VideoFps, f.FrameRate) : F("{0:0.#} per second", _renderer.VideoFps));
            Row(T("VR metadata"), f.Spherical is { } s ? SphericalText(s) : T("none"));
        }
        var cf = CurrentFormat;
        string coverage = cf.IsEquirect ? F(", coverage {0:0}°×{1:0}°", cf.EquirectHFov, cf.EquirectVFov)
            : cf.Projection == Projection.Fisheye ? F(", lens {0:0}° {1}", cf.FisheyeFov, Core.Params.LensLabel(cf.Lens)) : "";
        Row(T("Format"), $"{cf.ShortLabel}{coverage}" + (cf.NadirDeg > 0 ? F(", cover {0:0}°", cf.NadirDeg) : ""));
        Row(T("Comes from"), _choice.Candidates.First(c => c.Used).Text);
        Row(T("Horizon"), _state.HasHorizon ? F("level {0:+0.0;-0.0}°, tilt {1:+0.0;-0.0}°, turn {2:+0;-0}°", _state.Roll, _state.Pitch, _state.Yaw) : T("no correction"));
        Row(T("Bookmarks"), _spots.Length == 0 ? T("no bookmarks") : $"{_spots.Length} · " + string.Join(", ", _spots.Take(6).Select(MediaUtil.FormatTime)));
        if (_cuts.Length > 0)
            Row(T("Cuts"), F("{0} · {1} removed", _cuts.Length, MediaUtil.FormatTime(CutList.RemovedMs(_cuts))) + " · " +
                (_cutsStale ? T("⚠ from another version of the file") : _settings.SkipCuts ? T("skipped") : T("shown")));
        Row(T("Saved in"), item is null ? "" : _store.StorageText(item));
        Row(T("Sensor"), Windows.TrackingText(_tracker.Status));
        return rows.ToArray();
    }

    private static string SphericalText(SphericalInfo s)
    {
        string stereo = s.Stereo switch { StereoMode.SideBySide => T("side by side"), StereoMode.TopBottom => T("top-bottom"), StereoMode.Mono => "2D", _ => "?" };
        string projection = s.Projection switch
        {
            SphericalProjection.Equirect => $"equirectangular {s.HorizontalCoverageDeg:0}°×{s.VerticalCoverageDeg:0}°",
            SphericalProjection.Cubemap => "cubemap",
            SphericalProjection.Mesh => s.LeftMesh is null ? T("mesh (could not be read)") : T("embedded mesh (VR180)"),
            _ => T("stereo only"),
        };
        return $"{projection}, {stereo}";
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        <= 0 => "?",
        < 1L << 30 => $"{bytes / (1024.0 * 1024):0} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.00} GB",
    };

    // ---- Publishing state ----

    private void PushConfig()
    {
        var (sw, sh) = ScreenMeters();
        var view = _settings.View(sw, sh);
        bool calibrating = TopWindow == WindowKind.Calibration && !_touchWindows;
        var mesh = CurrentFormat.Projection == Projection.Mesh ? _spherical : null;
        _renderer.Config = new RenderConfig(CurrentFormat, _videoWidth, _videoHeight,
            _state.Pitch, _state.Roll, _state.Yaw, view, calibrating ? _calibrationStep : 0,
            mesh?.LeftMesh, mesh?.RightMesh, _subtitle);
        _renderer.DurationMsForPreview = (int)Math.Min(int.MaxValue, Duration);
    }

    private void RefreshUi()
    {
        if (_overlay is null || _renderer is null) return;
        var (sw, sh) = ScreenMeters();
        var view = _settings.View(sw, sh);
        int vol = 0;
        if (_audio is not null)
        {
            int max = _audio.GetStreamMaxVolume(Android.Media.Stream.Music);
            vol = max > 0 ? _audio.GetStreamVolume(Android.Media.Stream.Music) * 100 / max : 0;
        }
        var tracking = _tracker.Status;
        long duration = Duration;
        if (duration != _spotTicksDuration)
        {
            _spotTicksDuration = duration;
            _spotTicks = duration > 0 ? _spots.Select(s => Math.Clamp((float)s / duration, 0f, 1f)).ToArray() : [];
        }
        // Rounded to whole seconds so the window is only repainted when the text changes.
        var player = new PlayerStatus(Current?.Name ?? "", Position / 1000 * 1000, duration, IsPlaying, vol,
            Math.Max(0, _playlist.Order.ToList().IndexOf(_playlist.CurrentIndex)), _playlist.Count,
            $"{CurrentFormat.Label} ({_choice.Note})", Windows.SensorProblem(tracking), MathF.Round(_renderer.VideoFps));
        UpdateOverlay(player);
        UpdateSessionState();

        var top = TopWindow;
        if (top is null)
        {
            _ui = null;
            _renderer.Window = null;
            _windowView.Window = null;
            _windowView.Visibility = ViewStates.Gone;
            return;
        }
        var item = _stateItem;
        var editor = item is null ? null : new FormatEditorModel(item.Name, _choice, EditScope, _store.GetFolder(item)?.Profile,
            FormatDetector.HasTags(item.Name), _state.Pitch, _state.Roll, _state.Yaw, _spherical?.LeftMesh is not null);
        var state = new UiState(top.Value, _settingsTab, player, _spotTicks, editor, SpotsModel(), view, tracking,
            top == WindowKind.Info ? BuildInfo() : [],
            top == WindowKind.Library ? BuildLibraryModel() : LibraryModel.Empty,
            new TracksModel(_audioTracks.Select(a => a.Label).ToArray(), _selectedAudio,
                _subtitleTracks.Select(s => s.Label).ToArray(), _selectedSubtitle, _tracksPage),
            ProfileNames(), item is null ? "" : _store.StorageText(item), _calibrationStep, BuildEditModel(duration),
            top == WindowKind.Delete ? _deleteModel : null,
            top == WindowKind.Move ? _moveModel : null,
            top == WindowKind.Confirm ? _confirm : null, _profilePage);
        var window = Windows.Build(state);
        if (!Windows.SameContent(window, _ui)) _ui = window;
        if (_touchWindows)
        {
            _renderer.Window = null;
            _windowView.SetPreviewFormat(CurrentFormat);
            _windowView.Window = _ui;
            _windowView.Visibility = ViewStates.Visible;
        }
        else
        {
            _renderer.Window = _ui;
            _windowView.Window = null;
            _windowView.Visibility = ViewStates.Gone;
        }
    }
}
