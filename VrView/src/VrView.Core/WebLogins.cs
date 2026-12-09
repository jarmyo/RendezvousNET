using System.Text.Json;
using System.Text.Json.Serialization;

namespace VrView.Core;

/// <summary>A login saved for a site. The password is kept encrypted (<see cref="Secret"/>), never as text.</summary>
public sealed class SavedLogin
{
    public string Host { get; set; } = "";
    public string User { get; set; } = "";
    /// <summary>The password, encrypted with a key that never leaves the phone.</summary>
    public string Secret { get; set; } = "";
    public long Saved { get; set; }
}

/// <summary>The saved logins, by site.</summary>
public sealed class LoginList
{
    public List<SavedLogin> Logins { get; set; } = [];

    /// <summary>The site a login belongs to: the address's host without "www.".</summary>
    public static string SiteOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return "";
        string host = u.Host.ToLowerInvariant();
        return host.StartsWith("www.") ? host[4..] : host;
    }

    public List<SavedLogin> For(string url)
    {
        string site = SiteOf(url);
        return site.Length == 0 ? [] : Logins.Where(l => l.Host == site).OrderByDescending(l => l.Saved).ToList();
    }

    /// <summary>Saves a login (the same user of the site is replaced). False when there is no site.</summary>
    public bool Save(string url, string user, string secret, long now)
    {
        string site = SiteOf(url);
        if (site.Length == 0) return false;
        Logins.RemoveAll(l => l.Host == site && l.User == user);
        Logins.Add(new SavedLogin { Host = site, User = user, Secret = secret, Saved = now });
        return true;
    }

    public void Remove(string host, string user) => Logins.RemoveAll(l => l.Host == host && l.User == user);

    public string ToJson() => JsonSerializer.Serialize(this, LoginListJson.Default.LoginList);

    public static LoginList Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new LoginList();
        try { return JsonSerializer.Deserialize(json, LoginListJson.Default.LoginList) ?? new LoginList(); }
        catch (JsonException) { return new LoginList(); }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LoginList))]
internal partial class LoginListJson : JsonSerializerContext;

/// <summary>Scripts that read and fill the login form of a page.</summary>
public static class LoginScripts
{
    // Visible inputs; the user field is the last text, e-mail or phone input before the password.
    private const string Common =
        "function vis(e){var r=e.getBoundingClientRect();return r.width>0&&r.height>0;}" +
        "function pws(){return [].slice.call(document.querySelectorAll('input[type=password]')).filter(vis);}" +
        "function userBefore(p){var s=p.form||document;var a=[].slice.call(s.querySelectorAll('input')).filter(vis);" +
        "for(var k=a.indexOf(p)-1;k>=0;k--){var t=(a[k].type||'text').toLowerCase();if(/^(text|email|tel)$/.test(t))return a[k];}return null;}" +
        "function userAlone(){var a=[].slice.call(document.querySelectorAll('input')).filter(vis);" +
        "for(var i=0;i<a.length;i++){var e=a[i],t=(e.type||'text').toLowerCase(),h=((e.name||'')+' '+(e.id||'')+' '+(e.autocomplete||'')).toLowerCase();" +
        "if(t==='email'||/user|mail|login|account|usuario|correo/.test(h)&&/^(text|email|tel)$/.test(t))return e;}return null;}";

    /// <summary>What the login form holds now: {u, p}, or null when no password has been typed.</summary>
    public const string ReadJs = "(function(){" + Common +
        "var p=pws().filter(function(e){return e.value;})[0];if(!p)return null;var u=userBefore(p);" +
        "return {u:u?String(u.value):'',p:String(p.value)};})()";

    /// <summary>True when the page asks for a login (a password field, or the user field of a two-step login).</summary>
    public const string HasFormJs = "(function(){" + Common + "return pws().length>0||!!userAlone();})()";

    /// <summary>Writes the user and the password into the page's login form, as typing would; returns how many fields it filled.</summary>
    public static string FillJs(string user, string password) => "(function(u,pw){" + Common +
        "function set(e,v){try{e.focus();}catch(x){}var d=Object.getOwnPropertyDescriptor(Object.getPrototypeOf(e),'value');" +
        "if(d&&d.set)d.set.call(e,v);else e.value=v;e.dispatchEvent(new Event('input',{bubbles:true}));" +
        "e.dispatchEvent(new Event('change',{bubbles:true}));}" +
        "var p=pws()[0],f=p?userBefore(p):userAlone(),n=0;if(f&&u){set(f,u);n++;}if(p&&pw){set(p,pw);n++;}return n;})(" +
        WebInput.JsString(user) + "," + WebInput.JsString(password) + ")";
}
