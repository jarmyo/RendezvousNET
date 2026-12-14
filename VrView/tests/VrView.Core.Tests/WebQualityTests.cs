using VrView.Core;
using Xunit;

namespace VrView.Core.Tests;

public class WebQualityTests
{
    private static DetectedMedia File(string url) => new(url, StreamKind.File, "https://site/video/1", "Video");

    [Theory]
    [InlineData("https://cdn/19160577-1080p-av1.mp4", 1080)]
    [InlineData("https://cdn/19160577-2160p.mp4?t=1", 2160)]
    [InlineData("https://cdn/clip_720.mp4", 720)]
    [InlineData("https://cdn/movie-4k.mp4", 2160)]
    [InlineData("https://cdn/17201234.mp4", 0)]
    [InlineData("https://cdn/get.mp4", 0)]
    public void HeightOf_reads_the_quality_in_the_name(string url, int height) =>
        Assert.Equal(height, VideoQuality.HeightOf(url));

    [Fact]
    public void Options_are_best_first_one_per_label_and_only_of_the_playing_video()
    {
        var media = new[]
        {
            File("https://cdn/19160577-720p.mp4"), File("https://cdn/19160577-1080p-av1.mp4"),
            File("https://cdn/19160577-1080p.mp4"), File("https://cdn/19160577-2160p.mp4"),
            File("https://cdn/55555555-240p.mp4"), // a preview of another video
            new DetectedMedia("https://cdn/master-1080p.m3u8", StreamKind.Hls, "", ""),
        };
        var options = VideoQuality.Options(media, "https://cdn/19160577-720p.mp4");
        Assert.Equal(["2160p", "1080p", "1080p AV1", "720p"], options.Select(o => o.Label));
        // Playing from a stream: the files of the video with the most qualities, not the other video's preview.
        Assert.Equal(["2160p", "1080p", "1080p AV1", "720p"], VideoQuality.Options(media, "blob:https://site/abc").Select(o => o.Label));
    }

    [Fact]
    public void Fullscreen_bar_has_a_timeline_quality_and_head_recenter()
    {
        var qualities = VideoQuality.Options([File("https://cdn/v-1080p.mp4"), File("https://cdn/v-480p.mp4")]);
        var m = new BrowserUiModel(BrowserPane.Bar, "Video", "https://site/", Fullscreen: true,
            PositionMs: 30_000, DurationMs: 120_000, Qualities: qualities, QualityUrl: "https://cdn/v-480p.mp4");
        var bar = Windows.Browser(m);
        var seek = bar.Elements.Single(e => e.Action == MenuAction.WebSeek);
        Assert.Equal(0.25f, seek.Value, 3);
        Assert.Contains(bar.Elements, e => e.Action == MenuAction.WebQualities && e.Text!.Contains("480p") && e.Enabled);
        Assert.Contains(bar.Elements, e => e.Action == MenuAction.RecenterAim);
        Assert.Contains("0:30", bar.Subtitle);

        var pane = Windows.Browser(m with { Pane = BrowserPane.Qualities });
        var tiles = pane.Elements.Where(e => e.Action == MenuAction.WebQuality).ToList();
        Assert.Equal(2, tiles.Count);
        Assert.True(tiles[1].Active);
    }

    [Fact]
    public void Browser_bar_goes_back_to_the_video_viewer()
    {
        var bar = Windows.Browser(new BrowserUiModel(BrowserPane.Bar, "Page", "https://example.com/"));
        Assert.Contains(bar.Elements, e => e.Action == MenuAction.WebViewer);
        Assert.Contains(bar.Elements, e => e.Action == MenuAction.RecenterAim);
    }

    [Fact]
    public void A_window_opened_under_the_gaze_does_not_click_what_happens_to_be_in_the_middle()
    {
        var dwell = new GazeDwell { DwellSeconds = 1f };
        dwell.ResetUntilMoved();
        // The bar opens centered on the gaze, right on "10 s ▶▶": staying there does nothing.
        for (int i = 0; i < 50; i++) Assert.False(dwell.Update(MenuAction.WebFwd10, 0, repeatable: true, dt: 0.1f));
        // Looking at another button works as usual…
        Assert.False(dwell.Update(MenuAction.WebQualities, 0, false, 0.1f));
        bool clicked = false;
        for (int i = 0; i < 12; i++) clicked |= dwell.Update(MenuAction.WebQualities, 0, false, 0.1f);
        Assert.True(clicked);
        // …and so does coming back to the first one.
        clicked = false;
        for (int i = 0; i < 12; i++) clicked |= dwell.Update(MenuAction.WebFwd10, 0, true, 0.1f);
        Assert.True(clicked);
    }
}

