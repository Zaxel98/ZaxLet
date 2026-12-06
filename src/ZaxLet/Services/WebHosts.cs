using System;

namespace ZaxLet;

/// <summary>Where the YouTube/Spotify window may go: the two sites and the sign-in providers they offer. Subdomains count, look-alike hosts do not.</summary>
public static class WebHosts
{
    static readonly string[] Allowed =
    {
        "youtube.com", "google.com", "gstatic.com", "googleapis.com", "googlevideo.com", "ytimg.com", "ggpht.com",
        "spotify.com", "scdn.co", "spotifycdn.com", "apple.com", "facebook.com",
    };

    public static bool IsAllowed(string uri)
    {
        if (uri == null) return false;
        if (uri.StartsWith("about:", StringComparison.Ordinal)) return true;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        var h = u.Host;
        return Array.Exists(Allowed, d => h == d || h.EndsWith("." + d, StringComparison.Ordinal));
    }
}
