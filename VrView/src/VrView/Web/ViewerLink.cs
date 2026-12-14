using Android.App;
using VrView.Core;

namespace VrView;

/// <summary>Plays web videos in the player, with the browser's cookies, agent and page, so the sites accept them.</summary>
internal static class ViewerLink
{
    /// <summary>Plays web videos in the player, from <paramref name="startIndex"/>.</summary>
    /// <param name="startMs">Where to start the first video (ms), or -1 for where it was left.</param>
    public static void Play(Activity activity, IList<MediaItem> items, int startIndex, long startMs = -1)
    {
        var intent = PlayerActivity.CreateIntent(activity, items, startIndex);
        if (startMs >= 0) intent.PutExtra(AppLinks.ExtraStartMs, startMs);
        intent.PutExtra(AppLinks.ExtraHeaders,
            items.Select(i => AppLinks.EncodeHeaders(WebHeaders.For(activity, i.Location, i.PageUrl))).ToArray());
        activity.StartActivity(intent);
    }
}
