using Android.Content;
using Android.Provider;
using VrView.Core;
using Uri = Android.Net.Uri;

namespace VrView;

/// <summary>
/// Deletes a video picked through the Storage Access Framework. Videos that Android's media library
/// knows go to the system trash, where they can be restored for 30 days; Android asks the user to
/// confirm. Elsewhere (cloud folders, old Android) there is no trash, so the app asks before
/// deleting for good.
/// </summary>
internal static class VideoTrash
{
    public const int RequestCode = 40;

    /// <summary>Goes up on every deletion so the video list knows to read its folder again.</summary>
    public static int Version { get; private set; }

    private static (MediaItem Item, Action Done, Action<string> Notify)? _pending;

    /// <summary>What deleting this video can do: the trash (and whether Android asks first) or only for good.</summary>
    public static DeleteModel Options(Context context, MediaItem item)
    {
        bool trash = OperatingSystem.IsAndroidVersionAtLeast(30) && MediaUri(context, Uri.Parse(item.Location)!) is not null;
        bool silent = OperatingSystem.IsAndroidVersionAtLeast(31) && MediaStore.CanManageMedia(context);
        return new DeleteModel(System.IO.Path.GetFileName(item.Name), trash, trash && !silent, OperatingSystem.IsAndroidVersionAtLeast(31));
    }

    /// <summary>The phone's settings page that lets this app trash media without asking, or null before Android 12.</summary>
    public static Intent? ManageMediaSettings(Context context) => OperatingSystem.IsAndroidVersionAtLeast(31)
        ? new Intent(Settings.ActionRequestManageMedia, Uri.Parse("package:" + context.PackageName))
        : null;

    /// <summary>
    /// Moves the video to the system trash. Android asks on the phone's screen unless the app may manage
    /// media; <paramref name="deleted"/> runs once it is gone.
    /// </summary>
    public static void ToTrash(Activity activity, MediaItem item, Action<string> notify, Action deleted)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30) || MediaUri(activity, Uri.Parse(item.Location)!) is not { } media)
        {
            DeletePermanently(activity, item, notify, deleted);
            return;
        }
        try
        {
            var request = MediaStore.CreateTrashRequest(activity.ContentResolver!, [media], true);
            _pending = (item, deleted, notify);
#pragma warning disable CA1422 // The result arrives in OnActivityResult, like the folder picker's.
            activity.StartIntentSenderForResult(request.IntentSender, RequestCode, null, 0, 0, 0);
#pragma warning restore CA1422
        }
        catch (Java.Lang.Exception ex)
        {
            _pending = null;
            notify(F("Could not delete the video: {0}", ex.Message));
        }
    }

    /// <summary>Deletes the video for good, through the folder's write permission (Android does not ask).</summary>
    public static void DeletePermanently(Activity activity, MediaItem item, Action<string> notify, Action deleted)
    {
        string name = System.IO.Path.GetFileName(item.Name);
        try
        {
            if (!DocumentsContract.DeleteDocument(activity.ContentResolver!, Uri.Parse(item.Location)!))
                throw new Java.IO.IOException(name);
            Finished(F("Deleted: {0}", name), notify, deleted);
        }
        catch (Java.Lang.Exception ex)
        {
            notify(F("Could not delete the video: {0}", ex.Message));
        }
    }

    /// <param name="deleted">Runs on the UI thread once the video is gone.</param>
    public static void Delete(Activity activity, MediaItem item, Action deleted)
    {
        var document = Uri.Parse(item.Location)!;
        string name = System.IO.Path.GetFileName(item.Name);
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && MediaUri(activity, document) is { } media)
        {
            try
            {
                var request = MediaStore.CreateTrashRequest(activity.ContentResolver!, [media], true);
                _pending = (item, deleted, Toaster(activity));
#pragma warning disable CA1422 // The result arrives in OnActivityResult, like the folder picker's.
                activity.StartIntentSenderForResult(request.IntentSender, RequestCode, null, 0, 0, 0);
#pragma warning restore CA1422
                return;
            }
            catch (Java.Lang.Exception) { _pending = null; }
        }
        new AlertDialog.Builder(activity)
            .SetTitle(F("Delete “{0}”?", name))!
            .SetMessage(T("This folder has no trash, so the video will be deleted permanently."))!
            .SetPositiveButton(T("Delete permanently"), (_, _) => DeletePermanently(activity, item, Toaster(activity), deleted))!
            .SetNegativeButton(T("Cancel"), (_, _) => { })!
            .Show();
    }

    /// <summary>Call from OnActivityResult; true when the result was the trash confirmation.</summary>
    public static bool HandleResult(Activity activity, int requestCode, Result resultCode)
    {
        if (requestCode != RequestCode) return false;
        var pending = _pending;
        _pending = null;
        if (resultCode == Result.Ok && pending is { } p)
            Finished(F("Moved to the trash: {0}", System.IO.Path.GetFileName(p.Item.Name)), p.Notify, p.Done);
        return true;
    }

    /// <summary>A video of a folder was moved or renamed: the video list reads its folder again.</summary>
    public static void Changed() => Version++;

    private static void Finished(string message, Action<string> notify, Action deleted)
    {
        Version++;
        notify(message);
        deleted();
    }

    private static Action<string> Toaster(Context context) => text => Toast.MakeText(context, text, ToastLength.Short)!.Show();

    /// <summary>The media library's address of a picked document, or null when it is not indexed there.</summary>
    private static Uri? MediaUri(Context context, Uri document)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29)) return null;
        try { return MediaStore.GetMediaUri(context, document); }
        catch (Java.Lang.Exception) { return null; }
    }
}
