using System;
using System.IO;

namespace ZaxLet;

/// <summary>Where the YouTube/Spotify/WhatsApp Web window may go: the three sites and the sign-in providers they offer. Subdomains count, look-alike hosts do not.</summary>
public static class WebHosts
{
    static readonly string[] Allowed =
    {
        "youtube.com", "google.com", "gstatic.com", "googleapis.com", "googlevideo.com", "ytimg.com", "ggpht.com",
        "spotify.com", "scdn.co", "spotifycdn.com", "apple.com", "facebook.com",
        "whatsapp.com", "whatsapp.net",
    };

    public static bool IsAllowed(string uri)
    {
        if (uri == null) return false;
        if (uri.StartsWith("about:", StringComparison.Ordinal)) return true;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        var h = u.Host;
        return Array.Exists(Allowed, d => h == d || h.EndsWith("." + d, StringComparison.Ordinal));
    }

    public static string FindExtensionManifestDir(string rootDir)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir)) return null;
        if (File.Exists(Path.Combine(rootDir, "manifest.json"))) return rootDir;
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(rootDir))
                if (File.Exists(Path.Combine(sub, "manifest.json"))) return sub;
        }
        catch { }
        return null;
    }
}
