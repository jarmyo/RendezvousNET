namespace VrView.Core;

/// <summary>
/// Keeps the browser on the page the user chose: requests to ad networks are not loaded (their scripts
/// open pop-unders and take over the first click), and new windows or scripted jumps to another site are
/// stopped. A link the user clicks still works, also to another site.
/// </summary>
public static class AdGuard
{
    /// <summary>Ad networks of video sites (pop-unders, click hijacking, banner frames).</summary>
    private static readonly string[] AdDomains =
    [
        "magsrv.com", "exoclick.com", "exosrv.com", "exdynsrv.com", "realsrv.com", "exoticads.com",
        "trafficjunky.com", "trafficjunky.net", "juicyads.com", "tsyndicate.com", "trafficstars.com",
        "popads.net", "popcash.net", "adsterra.com", "propellerads.com", "propellerclick.com", "clickadu.com",
        "hilltopads.net", "adnium.com", "adxpansion.com", "plugrush.com", "ero-advertising.com", "adspyglass.com",
        "onclickads.net", "onclkds.com", "popmyads.com", "a-ads.com", "adcash.com", "adskeeper.com", "mgid.com",
        "doubleclick.net", "googlesyndication.com", "adservice.google.com", "twinrdsrv.com", "twinrdengine.com", "chaturbate.com/in",
    ];

    /// <summary>True for a request to a known ad network.</summary>
    public static bool IsAd(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        string host = u.Host.ToLowerInvariant();
        foreach (var d in AdDomains)
        {
            int slash = d.IndexOf('/');
            string domain = slash < 0 ? d : d[..slash];
            if (host != domain && !host.EndsWith("." + domain, StringComparison.Ordinal)) continue;
            if (slash < 0 || u.AbsolutePath.StartsWith(d[slash..], StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>"eporner.com" for "static-ca-cdn.eporner.com" (two labels; three for "example.co.uk").</summary>
    public static string SiteOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "";
        var labels = u.Host.ToLowerInvariant().Split('.');
        if (labels.Length <= 2) return u.Host.ToLowerInvariant();
        bool shortSecond = labels[^2].Length <= 3 && labels[^1].Length == 2; // co.uk, com.mx, ne.jp
        int take = shortSecond ? 3 : 2;
        return string.Join('.', labels[^Math.Min(take, labels.Length)..]);
    }

    public static bool SameSite(string a, string b) => SiteOf(a) is { Length: > 0 } s && s == SiteOf(b);

    /// <summary>
    /// Whether a new window (a pop-up) may open, in the same view: only to the same site and after a tap.
    /// Pop-ups to other sites are ads (pop-unders) almost always on these pages.
    /// </summary>
    public static bool AllowPopup(string pageUrl, string popupUrl, bool userGesture) =>
        userGesture && !IsAd(popupUrl) && SameSite(pageUrl, popupUrl);

    /// <summary>
    /// Whether the page may go to <paramref name="url"/>: a link the user tapped always (unless it is an ad
    /// network); a jump made by a script only within the same site.
    /// </summary>
    public static bool AllowNavigation(string pageUrl, string url, bool userGesture) =>
        !IsAd(url) && (userGesture || string.IsNullOrEmpty(pageUrl) || SameSite(pageUrl, url));

    /// <summary>
    /// What to do with a link the page follows: go, stop it, or ask first. A tapped link to another site is
    /// asked about: ad banners are links like any other, and in the headset a look can tap one by chance.
    /// </summary>
    public static LinkDecision Decide(string pageUrl, string url, bool userGesture)
    {
        if (!AllowNavigation(pageUrl, url, userGesture)) return LinkDecision.Block;
        return userGesture && !string.IsNullOrEmpty(pageUrl) && !SameSite(pageUrl, url) ? LinkDecision.Ask : LinkDecision.Go;
    }
}

public enum LinkDecision { Go, Block, Ask }
