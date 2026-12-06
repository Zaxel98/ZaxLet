using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace ZaxLet;

/// <summary>The pure decisions of the phone server (who may connect, what a name or frame may be), kept apart from the sockets so they can be tested.</summary>
public static class ShareRules
{
    /// <summary>Tailscale's 100.64.0.0/10 range.</summary>
    public static bool IsTailscale(IPAddress a) { var b = a.GetAddressBytes(); return b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127; }

    /// <summary>This PC, the home network (10/8, 172.16/12, 192.168/16, link-local) or Tailscale. Everything else is refused before any request is read.</summary>
    public static bool IsLocal(IPAddress a)
    {
        if (IPAddress.IsLoopback(a)) return true;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (a.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || IsTailscale(a);
    }

    /// <summary>File name for an upload from the phone: no folders, no characters Windows rejects, never empty.</summary>
    public static string SafeUploadName(string raw)
    {
        var name = Path.GetFileName(raw ?? "file");
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        return name.Length == 0 ? "file" : name;
    }

    /// <summary>
    /// Payload length of a WebSocket frame. <paramref name="len7"/> is the 7-bit field of the second header byte; <paramref name="ext"/> holds the
    /// 2 (len7 = 126) or 8 (len7 = 127) extra bytes. Returns -1 when the length is above <paramref name="max"/> (including 64-bit values with the top bit set).
    /// </summary>
    public static long WsLength(int len7, byte[] ext, long max)
    {
        if (len7 < 126) return len7 <= max ? len7 : -1;
        if (len7 == 126) { long v = (ext[0] << 8) | ext[1]; return v <= max ? v : -1; }
        ulong big = BinaryPrimitives.ReadUInt64BigEndian(ext);
        return big <= (ulong)max ? (long)big : -1;
    }
}
