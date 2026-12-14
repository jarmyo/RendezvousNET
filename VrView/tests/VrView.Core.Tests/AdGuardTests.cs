using VrView.Core;
using Xunit;

namespace VrView.Core.Tests;

public class AdGuardTests
{
    private const string Page = "https://www.eporner.com/video-63p7g1fsKTi/jg/";

    [Theory]
    [InlineData("https://a.magsrv.com/ad-provider.js", true)]
    [InlineData("https://s.magsrv.com/v1/api.php?z=1", true)]
    [InlineData("https://syndication.exoclick.com/splash.php", true)]
    [InlineData("https://static-ca-cdn.eporner.com/x.js", false)]
    [InlineData("https://notmagsrv.com/x", false)]
    public void Ad_networks_are_recognized(string url, bool ad) => Assert.Equal(ad, AdGuard.IsAd(url));

    [Fact]
    public void Same_site_includes_subdomains_and_two_part_endings()
    {
        Assert.True(AdGuard.SameSite(Page, "https://static-ca-cdn.eporner.com/a.mp4"));
        Assert.True(AdGuard.SameSite("https://www.bbc.co.uk/a", "https://news.bbc.co.uk/b"));
        Assert.False(AdGuard.SameSite("https://www.bbc.co.uk/a", "https://evil.co.uk/b"));
        Assert.False(AdGuard.SameSite(Page, "https://some-casino.com/"));
    }

    [Fact]
    public void Pop_ups_open_only_to_the_same_site_after_a_tap()
    {
        Assert.True(AdGuard.AllowPopup(Page, "https://www.eporner.com/cams/", userGesture: true));
        Assert.False(AdGuard.AllowPopup(Page, "https://www.eporner.com/cams/", userGesture: false));
        Assert.False(AdGuard.AllowPopup(Page, "https://some-casino.com/", userGesture: true));
    }

    [Fact]
    public void Tapped_links_go_anywhere_but_scripts_stay_on_the_site()
    {
        Assert.True(AdGuard.AllowNavigation(Page, "https://en.wikipedia.org/", userGesture: true));
        Assert.False(AdGuard.AllowNavigation(Page, "https://some-casino.com/", userGesture: false));
        Assert.True(AdGuard.AllowNavigation(Page, "https://www.eporner.com/cat/vr/", userGesture: false));
        Assert.False(AdGuard.AllowNavigation(Page, "https://a.magsrv.com/click", userGesture: true));
    }

    [Fact]
    public void A_tapped_link_to_another_site_is_asked_about_first()
    {
        Assert.Equal(LinkDecision.Ask, AdGuard.Decide(Page, "https://candy.ai/es/characters/new4?affid=39", userGesture: true));
        Assert.Equal(LinkDecision.Go, AdGuard.Decide(Page, "https://www.eporner.com/cat/vr-porn/", userGesture: true));
        Assert.Equal(LinkDecision.Block, AdGuard.Decide(Page, "https://candy.ai/", userGesture: false));
        Assert.Equal(LinkDecision.Block, AdGuard.Decide(Page, "https://a.magsrv.com/click", userGesture: true));
    }
}
