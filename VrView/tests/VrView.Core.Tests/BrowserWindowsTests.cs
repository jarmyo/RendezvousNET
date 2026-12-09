using VrView.Core;
using Xunit;

namespace VrView.Core.Tests;

public class BrowserWindowsTests
{
    private static List<SiteBookmark> Sites(int n) =>
        Enumerable.Range(0, n).Select(i => new SiteBookmark { Title = "Site " + i, Url = $"https://site{i}.example/" }).ToList();

    public static IEnumerable<object[]> Models()
    {
        var bar = new BrowserUiModel(BrowserPane.Bar, "Page", "https://example.com/", VideoCount: 2);
        yield return [bar];
        yield return [bar with { Progress = 40, CanGoBack = true, SiteSaved = true }];
        yield return [bar with { Fullscreen = true, Format = new VideoFormat(Projection.Dome180, StereoMode.SideBySide) }];
        yield return [bar with { Fullscreen = true, BigScreen = true, Playing = true }];
        yield return [bar with { Pane = BrowserPane.Formats, Fullscreen = true }];
        yield return [bar with { Pane = BrowserPane.Sites, Sites = Sites(0) }];
        yield return [bar with { Pane = BrowserPane.Sites, Sites = Sites(5) }];
        yield return [bar with { Pane = BrowserPane.Sites, Sites = Sites(20), SitesPage = 2 }];
        yield return [bar with { Pane = BrowserPane.Keyboard }];
        yield return [bar with { Pane = BrowserPane.Keyboard, Shift = true, Typed = new string('x', 200), FieldHint = "Search" }];
        yield return [bar with { Pane = BrowserPane.Keyboard, Layer = KeyboardLayer.Symbols, Password = true, Typed = "secret" }];
        yield return [bar with { Pane = BrowserPane.Keyboard, Target = KeyboardTarget.Address, Typed = "example.com" }];
        yield return [bar with { Pane = BrowserPane.Options, Options = Options(3, 1) }];
        yield return [bar with { Pane = BrowserPane.Dialog, DialogText = "Saved" }];
        yield return [bar with { Pane = BrowserPane.Dialog, DialogText = new string('x', 900), DialogAsks = true }];
        yield return [bar with { Pane = BrowserPane.Options, Options = Options(30, 20), OptionsPage = 1, MultipleChoice = true, FieldHint = "Country" }];
        yield return [bar with { Pane = BrowserPane.Videos, Media = Media(7), MediaPage = 1 }];
        yield return [bar with { Pane = BrowserPane.Videos, Media = Media(0) }];
        yield return [bar with { Pane = BrowserPane.Downloads, Downloads = Jobs(9), DownloadSelected = 2, DownloadFolder = "VR" }];
        yield return [bar with { Pane = BrowserPane.Downloads, Downloads = [] }];
        yield return [bar with { Pane = BrowserPane.DownloadAsk, AskName = "clip_180_LR.mp4", AskDetail = "1.2 GB", AskCanWatch = true, DownloadFolder = "VR" }];
        yield return [bar with { Pane = BrowserPane.Logins, LoginUsers = ["ana", "", "b", "c", "d"], Site = "example.com" }];
        yield return [bar with { Pane = BrowserPane.Logins, LoginUsers = [] }];
        yield return [bar with { Pane = BrowserPane.LoginSave, SaveUser = "ana", Site = "example.com" }];
        yield return [bar with { Pane = BrowserPane.Keyboard, Password = true, LoginUsers = ["ana"] }];
        yield return [bar with { Downloads = Jobs(3) }];
    }

    private static List<DetectedMedia> Media(int n) => Enumerable.Range(0, n).Select(i =>
        new DetectedMedia($"https://cdn.example/v{i}." + (i % 2 == 0 ? "mp4" : "m3u8"), i % 2 == 0 ? StreamKind.File : StreamKind.Hls,
            "https://example.com/", "Page")).ToList();

    private static List<DownloadJob> Jobs(int n) => Enumerable.Range(0, n).Select(i => new DownloadJob
    {
        Id = i + 1, Name = $"video{i}.mp4", FolderName = "VR", Total = 1000, Done = 400,
        State = (DownloadState)(i % 5),
    }).ToList();

    private static List<PageOption> Options(int count, int selected) =>
        Enumerable.Range(0, count).Select(i => new PageOption($"Option {i}", i == selected, i != 2)).ToList();

    [Fact]
    public void Options_list_shows_the_page_of_the_selected_choice()
    {
        var options = Options(30, 20);
        int page = BrowserUiModel.PageOfSelected(options);
        Assert.Equal(1, page);
        var win = Windows.Browser(new BrowserUiModel(BrowserPane.Options, "Page", "https://example.com/", Options: options, OptionsPage: page));
        var choices = win.Elements.Where(e => e.Action == MenuAction.WebOption).ToList();
        Assert.Equal(BrowserUiModel.OptionsPerPage, choices.Count);
        Assert.Single(choices, e => e.Active);
        Assert.Equal(20, choices.Single(e => e.Active).Arg);
        Assert.Equal(0, BrowserUiModel.PageOfSelected(Options(5, -1)));
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void Browser_windows_fit_and_do_not_overlap(BrowserUiModel m)
    {
        var win = Windows.Browser(m);
        Assert.Equal(WindowKind.Browser, win.Kind);
        foreach (var e in win.Elements)
            Assert.True(e.Rect.X0 >= 0 && e.Rect.X1 <= 1 && e.Rect.Y0 >= 0 && e.Rect.Y1 <= 1 && e.Rect.X1 > e.Rect.X0, $"{e.Action} {e.Text}");
        var clickable = win.Elements.Where(e => e.Action != MenuAction.None).ToList();
        for (int i = 0; i < clickable.Count; i++)
            for (int j = i + 1; j < clickable.Count; j++)
            {
                var a = clickable[i].Rect; var c = clickable[j].Rect;
                Assert.False(a.X0 < c.X1 - 1e-4 && c.X0 < a.X1 - 1e-4 && a.Y0 < c.Y1 - 1e-4 && c.Y0 < a.Y1 - 1e-4,
                    $"{clickable[i].Text} overlaps {clickable[j].Text}");
            }
    }

    [Fact]
    public void Fullscreen_offers_every_format_and_marks_the_current_one()
    {
        var current = new VideoFormat(Projection.Sphere360, StereoMode.TopBottom);
        var win = Windows.Browser(new BrowserUiModel(BrowserPane.Formats, "", "", Fullscreen: true, Format: current));
        var tiles = win.Elements.Where(e => e.Action == MenuAction.WebFormat).ToList();
        Assert.Equal(BrowserUiModel.Formats.Count, tiles.Count);
        Assert.Single(tiles, t => t.Active);
        Assert.Equal(current, BrowserUiModel.Formats[tiles.Single(t => t.Active).Arg]);
    }

    [Fact]
    public void Sites_are_paged_and_point_to_their_index()
    {
        var m = new BrowserUiModel(BrowserPane.Sites, "", "", Sites: Sites(11), SitesPage: 1);
        var cells = Windows.Browser(m).Elements.Where(e => e.Action == MenuAction.WebSite).ToList();
        Assert.Equal(3, cells.Count);
        Assert.Equal(8, cells[0].Arg);
        Assert.Equal("Site 10", cells[2].Text);
    }

    [Fact]
    public void Videos_button_needs_a_detected_video_and_the_bar_cannot_be_closed()
    {
        var none = Windows.Browser(new BrowserUiModel(BrowserPane.Bar, "", ""));
        Assert.False(none.Find(MenuAction.WebVideos)!.Enabled);
        Assert.DoesNotContain(none.Elements, e => e.Action == MenuAction.Hide);
        var some = Windows.Browser(new BrowserUiModel(BrowserPane.Bar, "", "", VideoCount: 1));
        Assert.True(some.Find(MenuAction.WebVideos)!.Enabled);
        Assert.Contains("(1)", some.Find(MenuAction.WebVideos)!.Text);
    }

    [Fact]
    public void Only_whole_files_can_be_downloaded_from_the_videos_list()
    {
        var win = Windows.Browser(new BrowserUiModel(BrowserPane.Videos, "", "", Media: Media(2)));
        var downloads = win.Elements.Where(e => e.Action == MenuAction.WebVideoDownload).ToList();
        Assert.True(downloads[0].Enabled);  // .mp4
        Assert.False(downloads[1].Enabled); // HLS stream
        Assert.All(win.Elements.Where(e => e.Action == MenuAction.WebVideo), e => Assert.True(e.Enabled));
    }

    [Fact]
    public void Download_buttons_follow_the_chosen_download()
    {
        var jobs = Jobs(5); // queued, running, done, failed, cancelled
        BrowserUiModel M(int id) => new(BrowserPane.Downloads, "", "", Downloads: jobs, DownloadSelected: id, DownloadFolder: "VR");
        var running = Windows.Browser(M(2));
        Assert.True(running.Find(MenuAction.WebDownloadCancel)!.Enabled);
        Assert.False(running.Find(MenuAction.WebDownloadPlay)!.Enabled);
        Assert.False(running.Find(MenuAction.WebDownloadForget)!.Enabled);
        var done = Windows.Browser(M(3));
        Assert.True(done.Find(MenuAction.WebDownloadPlay)!.Enabled);
        Assert.True(done.Find(MenuAction.WebDownloadForget)!.Enabled);
        Assert.False(done.Find(MenuAction.WebDownloadCancel)!.Enabled);
        Assert.Single(done.Elements, e => e.Action == MenuAction.WebDownloadSelect && e.Active);
        // The bar counts the downloads in progress and shows the running one.
        var bar = Windows.Browser(new BrowserUiModel(BrowserPane.Bar, "", "https://x.example/", Downloads: jobs));
        Assert.Contains("(2)", bar.Find(MenuAction.WebDownloads)!.Text);
        Assert.StartsWith("⬇ 40%", bar.Subtitle);
    }

    [Fact]
    public void Nothing_downloads_without_a_folder()
    {
        var win = Windows.Browser(new BrowserUiModel(BrowserPane.DownloadAsk, "", "", AskName: "a.mp4"));
        Assert.False(win.Find(MenuAction.WebDownloadConfirm)!.Enabled);
        Assert.False(win.Find(MenuAction.WebDownloadWatch)!.Enabled);
    }

    [Fact]
    public void Keyboard_offers_the_saved_login_only_for_page_fields()
    {
        var page = Windows.Browser(new BrowserUiModel(BrowserPane.Keyboard, "", "", LoginUsers: ["ana"]));
        Assert.NotNull(page.Find(MenuAction.WebLogins));
        var address = Windows.Browser(new BrowserUiModel(BrowserPane.Keyboard, "", "", Target: KeyboardTarget.Address, LoginUsers: ["ana"]));
        Assert.Null(address.Find(MenuAction.WebLogins));
    }

    [Fact]
    public void Keyboard_types_every_key_of_its_layer_with_shift()
    {
        foreach (var layer in Enum.GetValues<KeyboardLayer>())
        {
            var win = Windows.Browser(new BrowserUiModel(BrowserPane.Keyboard, "", "", Layer: layer, Shift: true));
            var keys = win.Elements.Where(e => e.Action == MenuAction.WebKey).ToList();
            foreach (char c in string.Concat(BrowserUiModel.KeyRows(layer)))
                Assert.Contains(keys, k => k.Arg == c && k.Text == char.ToUpperInvariant(c).ToString());
            Assert.Contains(keys, k => k.Arg == ' ');
            Assert.NotNull(win.Find(MenuAction.WebBackspace));
            Assert.NotNull(win.Find(MenuAction.WebEnter));
            Assert.NotNull(win.Find(MenuAction.Hide));
        }
    }

    [Fact]
    public void Keyboard_hides_passwords_and_offers_dot_com_for_addresses()
    {
        var page = Windows.Browser(new BrowserUiModel(BrowserPane.Keyboard, "", "", Typed: "secret", Password: true));
        Assert.DoesNotContain(page.Elements, e => e.Text.Contains("secret"));
        Assert.Null(page.Find(MenuAction.WebKeyText));
        var address = Windows.Browser(new BrowserUiModel(BrowserPane.Keyboard, "", "", Target: KeyboardTarget.Address, Typed: "abc"));
        Assert.Equal(".com", address.Find(MenuAction.WebKeyText)!.Text);
        Assert.Contains(address.Elements, e => e.Text.StartsWith("abc"));
    }
}
