using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace ZaxLet;

/// <summary>
/// Pure auto-update logic (no network/UI so it is testable): reads GitHub releases, compares versions, checks SHA-256,
/// and safely extracts archives. Releases must include "ZaxLet-update.zip" and its hash (GitHub "digest" field, or
/// "ZaxLet-update.zip.sha256" asset). Updates are only downloaded from github.com / githubusercontent.com.
/// </summary>
public static class UpdateCheck
{
    public const string AssetName = "ZaxLet-update.zip";

    /// <summary>Public half (ECCPUBLICBLOB: "ECS1", 32, X, Y) of the key that signs every update archive. The private half stays on the maintainer's PC (devkeys), so a hijacked release page alone cannot push code to installed copies.</summary>
    public const string PublicKeyB64 = "RUNTMSAAAABYw+llWrSdrg37b/0wQIrDc2zynU2vi0Q+jwq5tKpYel8lAPxugne9Yk+BiwEKLXzrGDj79uYwL9Hr68OltZdg";

    public sealed record Release(string Tag, Version Version, string Url, string Sha256, string Notes) { public string ShaUrl { get; init; } public string SigUrl { get; init; } }

    public static Version ParseVersion(string tag)
    {
        tag = (tag ?? "").Trim().TrimStart('v', 'V');
        int cut = tag.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut > 0) tag = tag[..cut];
        if (!tag.Contains('.')) tag += ".0";
        return Version.TryParse(tag, out var v) ? v : null;
    }

    public static bool HostAllowed(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        static bool Match(string h, string d) => h.Equals(d, StringComparison.OrdinalIgnoreCase) || h.EndsWith("." + d, StringComparison.OrdinalIgnoreCase);
        return Match(u.Host, "github.com") || Match(u.Host, "githubusercontent.com");
    }

    /// <summary>Latest release from GitHub JSON API; null if no update asset. Hash is empty if the release omits it (caller must reject).</summary>
    public static Release ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (!r.TryGetProperty("tag_name", out var tag) || ParseVersion(tag.GetString()) is not { } ver) return null;
        string url = null, sha = "", shaUrl = null, sigUrl = null;
        if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() : "";
                var dl = a.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                if (name == AssetName)
                {
                    url = dl;
                    if (a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String && dg.GetString() is { } s && s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = s[7..];
                }
                else if (name == AssetName + ".sha256") shaUrl = dl;
                else if (name == AssetName + ".sig") sigUrl = dl;
            }
        if (url == null) return null;
        var notes = r.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : "";
        return new Release(tag.GetString(), ver, url, sha.Trim().ToLowerInvariant(), notes) { ShaUrl = shaUrl, SigUrl = sigUrl };
    }

    public static bool IsNewer(Version latest, Version current) => latest != null && current != null && latest > current;

    /// <summary>.sha256 file contents ("hash  name" or hash only) -> 64 lowercase hex chars, or "".</summary>
    public static string ReadShaFile(string text)
    {
        var t = (text ?? "").Trim().Split(' ', '\t', '\r', '\n').FirstOrDefault() ?? "";
        return t.Length == 64 && t.All(Uri.IsHexDigit) ? t.ToLowerInvariant() : "";
    }

    /// <summary>ECDSA P-256 / SHA-256 signature (64 bytes, r then s) of the whole archive against the embedded public key (or <paramref name="blob"/> in tests).</summary>
    public static bool VerifySignature(string file, byte[] sig, byte[] blob = null)
    {
        blob ??= Convert.FromBase64String(PublicKeyB64);
        if (blob.Length != 72 || sig == null || sig.Length != 64) return false;
        using var ec = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = blob[8..40], Y = blob[40..72] } });
        using var fs = File.OpenRead(file);
        return ec.VerifyData(fs, sig, HashAlgorithmName.SHA256);
    }

    public static bool Verify(string file, string expectedSha256)
    {
        if (string.IsNullOrEmpty(expectedSha256) || expectedSha256.Length != 64) return false;
        using var fs = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(fs)).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Extract archive to a new folder; rejects entries escaping the target folder (zip-slip) and archives without ZaxLet.exe.</summary>
    public static void ExtractSafe(string zip, string destDir)
    {
        Directory.CreateDirectory(destDir);
        var root = Path.GetFullPath(destDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        using var za = ZipFile.OpenRead(zip);
        if (!za.Entries.Any(e => e.FullName.Equals("ZaxLet.exe", StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Arsip pembaruan tidak memuat ZaxLet.exe");
        foreach (var e in za.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(destDir, e.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Entri arsip tidak aman: " + e.FullName);
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            e.ExtractToFile(target, true);
        }
    }
}
