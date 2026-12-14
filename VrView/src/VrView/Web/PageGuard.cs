using Android.Content;
using Android.OS;
using Android.Webkit;
using VrView.Core;

namespace VrView;

/// <summary>
/// The browsers' protection against ads that take the user elsewhere (<see cref="AdGuard"/>): ad network
/// requests answered empty, pop-up windows to other sites closed, scripted jumps to other sites stopped.
/// </summary>
internal static class PageGuard
{
    /// <summary>The answer to an ad network request: empty, as if it had nothing to show.</summary>
    public static WebResourceResponse? Intercept(string url) =>
        AdGuard.IsAd(url) ? new WebResourceResponse("text/plain", "utf-8", 204, "No Content", null, new MemoryStream([])) : null;

    /// <summary>
    /// A link or script goes to <paramref name="request"/>'s address: go, stop it (an ad network, a script
    /// jumping to another site) or ask (a tapped link to another site). Redirects of an allowed load pass.
    /// </summary>
    public static LinkDecision Decide(IWebResourceRequest request, string pageUrl)
    {
        string url = request.Url?.ToString() ?? "";
        if (!request.IsForMainFrame || request.IsRedirect) return AdGuard.IsAd(url) ? LinkDecision.Block : LinkDecision.Go;
        return AdGuard.Decide(pageUrl, url, request.HasGesture);
    }

    /// <summary>
    /// A page asked for a new window (target=_blank, window.open). Its address is learnt with a throwaway
    /// view; same-site windows opened by a tap load in the browser, the rest are dropped.
    /// </summary>
    /// <param name="open">Loads an allowed window's address in the browser.</param>
    /// <param name="blocked">Tells the user a window to that address was stopped.</param>
    public static bool OnCreateWindow(Context context, Message? resultMsg, bool userGesture, string pageUrl,
        Action<string> open, Action<string> blocked)
    {
        if (resultMsg?.Obj is not WebView.WebViewTransport transport) return false;
        var probe = new WebView(context);
        probe.SetWebViewClient(new Probe(probe, url =>
        {
            if (AdGuard.AllowPopup(pageUrl, url, userGesture)) open(url);
            else blocked(url);
        }));
        transport.WebView = probe;
        resultMsg.SendToTarget();
        return true;
    }

    /// <summary>Learns the first address the new window goes to, then goes away without loading it.</summary>
    private sealed class Probe(WebView view, Action<string> found) : WebViewClient
    {
        private bool _done;

        public override bool ShouldOverrideUrlLoading(WebView? v, IWebResourceRequest? request)
        {
            Report(request?.Url?.ToString());
            return true;
        }

        public override void OnPageStarted(WebView? v, string? url, Android.Graphics.Bitmap? favicon)
        {
            // Pages that set the address without a navigation the client sees (window.open(url)).
            Report(url);
            v?.StopLoading();
        }

        private void Report(string? url)
        {
            if (_done || string.IsNullOrEmpty(url) || url == "about:blank") return;
            _done = true;
            found(url);
            view.Post(() => view.Destroy());
        }
    }

    /// <summary>Short host of an address for the "blocked" notice.</summary>
    public static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;
}
