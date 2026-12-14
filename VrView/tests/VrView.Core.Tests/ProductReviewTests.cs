using VrView.Core;

namespace VrView.Core.Tests;

/// <summary>The changes from the product review: one-step recenter, safer gaze, "More", watched videos, pages.</summary>
public class ProductReviewTests
{
    private static IEnumerable<MenuAction> Actions(UiWindow w) => w.Elements.Select(e => e.Action);

    [Fact]
    public void Player_bar_has_recenter_and_bookmark_jumps_and_keeps_exit_one_window_away()
    {
        var bar = Windows.Build(WindowsTests.State(WindowKind.Player));
        // Recentering is done with the head (look at the new front and hold still).
        Assert.Contains(MenuAction.RecenterAim, Actions(bar));
        Assert.Contains(MenuAction.SpotPrev, Actions(bar));
        Assert.Contains(MenuAction.SpotNext, Actions(bar));
        Assert.DoesNotContain(MenuAction.Exit, Actions(bar));
        Assert.NotNull(bar.Find(MenuAction.Open, (int)WindowKind.More));

        var more = Windows.Build(WindowsTests.State(WindowKind.More));
        Assert.Contains(MenuAction.Exit, Actions(more));
        foreach (var w in new[] { WindowKind.Horizon, WindowKind.Tracks, WindowKind.Info, WindowKind.Settings })
            Assert.NotNull(more.Find(MenuAction.Open, (int)w));
    }

    [Fact]
    public void Touch_and_headset_use_the_same_transport_row()
    {
        var bar = Windows.Build(WindowsTests.State(WindowKind.Player));
        var row = Windows.TransportRow(WindowsTests.State(WindowKind.Player).Player).Select(e => e.Action).ToList();
        var inBar = bar.Elements.Select(e => e.Action).Where(row.Contains).Distinct().ToList();
        Assert.Equal(row, inBar);
    }

    [Fact]
    public void Red_targets_need_a_longer_gaze_and_never_repeat()
    {
        var d = new GazeDwell { DwellSeconds = 1f };
        d.Update(MenuAction.DeleteVideo, 0, repeatable: true, 0, danger: true);
        bool fired = false;
        for (int i = 0; i < 15; i++) fired |= d.Update(MenuAction.DeleteVideo, 0, true, 0.1f, danger: true);
        Assert.False(fired); // 1.5 s is not enough
        for (int i = 0; i < 6; i++) fired |= d.Update(MenuAction.DeleteVideo, 0, true, 0.1f, danger: true);
        Assert.True(fired);
        int again = 0;
        for (int i = 0; i < 50; i++) if (d.Update(MenuAction.DeleteVideo, 0, true, 0.1f, danger: true)) again++;
        Assert.Equal(0, again);
    }

    [Fact]
    public void Looking_at_bookmarks_never_deletes_them()
    {
        var none = WindowsTests.State(WindowKind.Spots);
        var w = Windows.Build(none);
        Assert.False(w.Find(MenuAction.SpotDelete)!.Enabled);
        Assert.All(w.Elements.Where(e => e.Action == MenuAction.SpotSlot), e => Assert.False(e.Danger));

        var selected = Windows.Build(none with { Spots = none.Spots with { Selected = 1 } });
        var delete = selected.Find(MenuAction.SpotDelete)!;
        Assert.True(delete.Enabled);
        Assert.True(delete.Danger);
        Assert.True(selected.Elements.Single(e => e.Action == MenuAction.SpotSlot && e.Arg == 1).Active);
    }

    [Fact]
    public void Confirmation_window_runs_nothing_by_itself()
    {
        var s = WindowsTests.State(WindowKind.Confirm);
        var w = Windows.Build(s);
        Assert.Equal(WindowKind.Confirm, w.Kind);
        Assert.NotNull(w.Find(MenuAction.ConfirmYes));
        Assert.NotNull(w.Find(MenuAction.Back));
    }

    [Fact]
    public void Look_down_menu_can_be_turned_off_in_settings()
    {
        var w = Windows.Build(WindowsTests.State(WindowKind.Settings, tab: 1));
        Assert.NotNull(w.Find(MenuAction.LookDownMenu));
        Assert.Equal(3, w.Elements.Count(e => e.Action == MenuAction.EdgeButtons));
    }

    [Fact]
    public void Library_pages_folders_and_offers_every_order_and_the_cuts_filter()
    {
        var s = WindowsTests.State(WindowKind.Library);
        var many = s with { Library = s.Library with { Folders = Enumerable.Range(1, 8).Select(i => $"F{i}").ToArray() } };
        var w = Windows.Build(many);
        Assert.Equal(LibraryModel.FoldersPerPage, w.Elements.Count(e => e.Action == MenuAction.LibraryFolder));
        Assert.Equal(1, w.Find(MenuAction.LibraryFolderPage, 1)!.Arg);
        var second = Windows.Build(many with { Library = many.Library with { FolderPage = 1 } });
        Assert.Equal(3, second.Elements.Count(e => e.Action == MenuAction.LibraryFolder));
        Assert.Equal(LibraryModel.SortLabels.Length, w.Elements.Count(e => e.Action == MenuAction.LibrarySort));
        Assert.NotNull(w.Find(MenuAction.LibraryFilter, LibraryModel.FilterWithCuts));
    }

    [Fact]
    public void Watched_and_last_played_are_remembered()
    {
        var st = new VideoState { Watched = true, LastPlayedMs = 1_765_000_000_000 };
        Assert.False(st.IsEmpty);
        Assert.False(st.IsNew);
        var back = VideoState.Parse(st.Serialize());
        Assert.True(back.Watched);
        Assert.Equal(st.LastPlayedMs, back.LastPlayedMs);

        var fs = new FolderSettings();
        fs.SetVideo("3d/a.mp4", st);
        var json = fs.ToJson();
        Assert.Contains("\"watched\": true", json);
        var read = FolderSettings.Parse(json).GetVideo("3d/a.mp4")!;
        Assert.True(read.Watched);
        Assert.Equal(st.LastPlayedMs, read.LastPlayedMs);
        Assert.True(new VideoState().IsNew);
    }
}
