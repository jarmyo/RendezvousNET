using VrView.Core;

namespace VrView;

/// <summary>
/// Filtering and sorting of a folder's videos, the same for the phone's list and the library inside the
/// headset (<see cref="LibraryModel.FilterLabels"/>, <see cref="LibraryModel.SortLabels"/>).
/// </summary>
internal static class LibraryQuery
{
    /// <summary>The format a video would play with (its own, its folder's, or worked out from its name).</summary>
    public static VideoFormat FormatOf(VideoStore store, MediaItem item, VideoState st) => Choice(store, item, st).Format;

    /// <summary>The format choice, using the frame size and file metadata once they were read (<see cref="LibraryMeta"/>).</summary>
    public static FormatChoice Choice(VideoStore store, MediaItem item, VideoState st)
    {
        var facts = item.IsRemote ? null : LibraryMeta.Get(item.Location);
        return FormatResolver.Resolve(new FormatInputs(st.FormatOverride, st.Profile, store.GetFolder(item), store.Profiles(item),
            item.Name, facts?.Width ?? 0, facts?.Height ?? 0, facts?.Metadata));
    }

    /// <param name="progress">How far each video was watched (0..1); for the "progress" order.</param>
    public static List<(MediaItem Item, VideoState State)> Apply(IEnumerable<MediaItem> items, int filter, int sort,
        VideoStore store, Func<MediaItem, VideoState, float> progress)
    {
        var rows = items.Select(i => (Item: i, State: store.Get(i))).Where(r => filter switch
        {
            1 => FormatOf(store, r.Item, r.State).Projection is Projection.Dome180 or Projection.Fisheye or Projection.Mesh,
            2 => FormatOf(store, r.Item, r.State).Projection is Projection.Sphere360 or Projection.Eac or Projection.Cubemap,
            3 => FormatOf(store, r.Item, r.State).Projection == Projection.Flat,
            4 => !r.State.Watched && r.State.PositionMs == 0,
            5 => r.State.Spots.Count > 0,
            LibraryModel.FilterWithCuts => r.State.Cuts.Count > 0,
            _ => true,
        });
        var byName = NaturalStringComparer.Instance;
        return (sort switch
        {
            1 => rows.OrderByDescending(r => r.State.LastPlayedMs).ThenBy(r => r.Item.Name, byName),
            2 => rows.OrderByDescending(r => r.Item.ModifiedMs).ThenBy(r => r.Item.Name, byName),
            3 => rows.OrderByDescending(r => progress(r.Item, r.State)).ThenBy(r => r.Item.Name, byName),
            4 => rows.OrderByDescending(r => r.Item.SizeBytes),
            _ => rows.OrderBy(r => r.Item.Name, byName),
        }).ToList();
    }

    /// <summary>With the cuts filter: what is waiting for VrCut on the computer ("" otherwise).</summary>
    public static string Summary(int filter, IReadOnlyCollection<(MediaItem Item, VideoState State)> rows) =>
        filter == LibraryModel.FilterWithCuts && rows.Count > 0
            ? F("{0} to remove with VrCut", MediaUtil.FormatTime(rows.Sum(r => CutList.RemovedMs(r.State.Cuts))))
            : "";
}
