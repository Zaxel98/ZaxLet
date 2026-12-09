using System;
using System.IO;
using System.Security.Cryptography;

namespace ZaxLet;

/// <summary>SHA-256 check for add-on downloads (pinned in each pack) and unique temp names so a planted file cannot be reused.</summary>
static class PackHash
{
    public static string TempFile(string ext) => Path.Combine(Path.GetTempPath(), "zaxlet-" + Guid.NewGuid().ToString("N") + ext);

    public static void Verify(string file, string sha256Hex)
    {
        using var s = File.OpenRead(file);
        if (!Convert.ToHexString(SHA256.HashData(s)).Equals(sha256Hex, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Checksum unduhan tidak cocok.");
    }
}
