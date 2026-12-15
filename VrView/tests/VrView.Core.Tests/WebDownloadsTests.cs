using VrView.Core;
using Xunit;

namespace VrView.Core.Tests;

public class WebDownloadsTests
{
    [Theory]
    [InlineData("https://cdn.example/v/playa_180_LR.mp4?token=abc", null, "video/mp4", "playa_180_LR.mp4")]
    [InlineData("https://cdn.example/get.php?id=3", "attachment; filename=\"Beach 360.mp4\"", "video/mp4", "Beach 360.mp4")]
    [InlineData("https://cdn.example/get?id=3", "attachment; filename*=UTF-8''Pla%C3%B1a%20VR.mp4", null, "Plaña VR.mp4")]
    [InlineData("https://cdn.example/get.php?id=3", null, "video/mp4", "Page title.mp4")]
    [InlineData("https://cdn.example/download", null, "video/webm", "Page title.webm")]
    [InlineData("https://cdn.example/a/b/", null, null, "b")]
    [InlineData("https://cdn.example/files/manual.pdf", null, "application/pdf", "manual.pdf")]
    public void Names_come_from_the_server_the_address_or_the_page(string url, string? disposition, string? mime, string expected) =>
        Assert.Equal(expected, DownloadNames.FileName(url, disposition, mime, "Page title"));

    [Theory]
    [InlineData("attachment; filename=\"SITE.COM%20-%20[rTVL]%20My%20Video%20(1080).mp4\"", "SITE.COM - [rTVL] My Video (1080).mp4")]
    [InlineData("attachment; filename=\"100% real.mp4\"", "100% real.mp4")]
    public void A_percent_encoded_plain_name_is_decoded(string header, string name) =>
        Assert.Equal(name, DownloadNames.FromDisposition(header));

    [Fact]
    public void Names_are_safe_for_any_folder()
    {
        Assert.Equal("a_b_.mp4", DownloadNames.Clean("a:b?.mp4"));
        Assert.Equal("evil.mp4", DownloadNames.Clean("../../evil.mp4"));
        Assert.Equal("x.mp4", DownloadNames.Clean("..\\x.mp4"));
        string longName = DownloadNames.Clean(new string('a', 300) + ".mp4");
        Assert.True(longName.Length <= 120);
        Assert.EndsWith(".mp4", longName);
        Assert.Equal("download", DownloadNames.FileName("https://cdn.example/", null, null));
    }

    [Fact]
    public void A_name_already_in_the_folder_gets_a_number()
    {
        var existing = new HashSet<string> { "clip.mp4", "clip (2).mp4.part" };
        Assert.Equal("clip (3).mp4", DownloadNames.Unique("clip.mp4", existing.Contains));
        Assert.Equal("other.mp4", DownloadNames.Unique("other.mp4", existing.Contains));
        Assert.Equal("clip.mp4.part", DownloadNames.PartName("clip.mp4"));
        Assert.False(MediaUtil.IsVideo("clip.mp4.part")); // the library does not list unfinished downloads
    }

    [Fact]
    public void Status_tells_progress_and_speed()
    {
        var job = new DownloadJob { State = DownloadState.Running, Total = 800L << 20, Done = 200L << 20, BytesPerSecond = 3 << 20 };
        Assert.Equal("25% · 200 MB of 800 MB · 3 MB/s", DownloadText.Status(job));
        Assert.Equal(0.25f, job.Fraction);
        job.Total = -1;
        Assert.Equal("200 MB · 3 MB/s", DownloadText.Status(job));
        Assert.Equal("1.50 GB", DownloadText.Size(3L << 29));
        Assert.True(new DownloadJob { State = DownloadState.Queued }.Active);
        Assert.False(new DownloadJob { State = DownloadState.Failed }.Active);
    }
}

public class WebLoginsTests
{
    [Fact]
    public void Logins_belong_to_the_site_without_www()
    {
        var list = new LoginList();
        Assert.True(list.Save("https://www.example.com/login", "ana", "s1", 1));
        Assert.True(list.Save("https://example.com/", "bob", "s2", 2));
        Assert.True(list.Save("https://example.com/", "ana", "s3", 3)); // replaces ana's
        Assert.False(list.Save("file:///x", "x", "s", 4));
        var mine = list.For("https://example.com/account");
        Assert.Equal(["ana", "bob"], mine.Select(l => l.User));
        Assert.Equal("s3", mine[0].Secret);
        Assert.Empty(list.For("https://other.example/"));
        Assert.Empty(list.For("https://evil-example.com/"));

        var back = LoginList.Parse(list.ToJson());
        Assert.Equal(2, back.Logins.Count);
        back.Remove("example.com", "bob");
        Assert.Single(back.Logins);
        Assert.Empty(LoginList.Parse("not json").Logins);
    }

    [Fact]
    public void Fill_script_carries_the_values_as_safe_strings()
    {
        string js = LoginScripts.FillJs("ana\"</script>", "p\\w\n");
        Assert.Contains("\"ana\\\"\\u003c/script>\"", js);
        Assert.Contains("\"p\\\\w\\n\"", js);
        Assert.DoesNotContain("</script>", js);
    }
}
