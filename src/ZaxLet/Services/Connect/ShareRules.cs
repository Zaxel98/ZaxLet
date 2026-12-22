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
        return name.Length == 0 || name == "." || name == ".." ? "file" : name;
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

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Count, long WindowStartTicks)> _authFails = new();

    public static bool IsRateLimited(IPAddress ip, long nowTicks = 0, int maxFails = 10, int windowSec = 60)
    {
        if (ip == null) return false;
        long now = nowTicks > 0 ? nowTicks : Environment.TickCount64;
        var key = ip.ToString();
        if (!_authFails.TryGetValue(key, out var st)) return false;
        if (now - st.WindowStartTicks > windowSec * 1000L) { _authFails.TryRemove(key, out _); return false; }
        return st.Count >= maxFails;
    }

    public static void RecordAuthFailure(IPAddress ip, long nowTicks = 0, int windowSec = 60)
    {
        if (ip == null) return;
        long now = nowTicks > 0 ? nowTicks : Environment.TickCount64;
        if (_authFails.Count > 256)
        {
            long cutoff = windowSec * 1000L;
            foreach (var kv in _authFails)
                if (now - kv.Value.WindowStartTicks > cutoff) _authFails.TryRemove(kv.Key, out _);
        }
        var key = ip.ToString();
        _authFails.AddOrUpdate(key, _ => (1, now), (_, prev) =>
            now - prev.WindowStartTicks > windowSec * 1000L ? (1, now) : (prev.Count + 1, prev.WindowStartTicks));
    }

    public static void ResetAuthFailures(IPAddress ip)
    {
        if (ip != null) _authFails.TryRemove(ip.ToString(), out _);
    }

    static readonly byte[] UdpMagic = { (byte)'Z', (byte)'X', (byte)'A', (byte)'1' };

    public static byte[] DeriveUdpKey(string token) =>
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("zaxlet-udp-audio:" + (token ?? "")));

    public static byte[] EncryptUdpPacket(string token, long seq, byte[] opus)
    {
        var key = DeriveUdpKey(token);
        var nonce = System.Security.Cryptography.RandomNumberGenerator.GetBytes(12);
        var aad = new byte[12];
        Buffer.BlockCopy(UdpMagic, 0, aad, 0, 4);
        BinaryPrimitives.WriteInt64LittleEndian(aad.AsSpan(4, 8), seq);
        var pkt = new byte[12 + 12 + opus.Length + 16];
        Buffer.BlockCopy(aad, 0, pkt, 0, 12);
        Buffer.BlockCopy(nonce, 0, pkt, 12, 12);
        using var gcm = new System.Security.Cryptography.AesGcm(key, 16);
        gcm.Encrypt(nonce, opus, pkt.AsSpan(24, opus.Length), pkt.AsSpan(24 + opus.Length, 16), aad);
        return pkt;
    }

    public static bool TryDecryptUdpPacket(string token, ref long lastSeq, byte[] pkt, out byte[] opus)
    {
        opus = null;
        if (pkt == null || pkt.Length <= 40) return false;
        if (pkt[0] != UdpMagic[0] || pkt[1] != UdpMagic[1] || pkt[2] != UdpMagic[2] || pkt[3] != UdpMagic[3]) return false;
        long seq = BinaryPrimitives.ReadInt64LittleEndian(pkt.AsSpan(4, 8));
        if (seq <= lastSeq) return false;
        var key = DeriveUdpKey(token);
        var aad = pkt.AsSpan(0, 12);
        var nonce = pkt.AsSpan(12, 12);
        int cipherLen = pkt.Length - 40;
        var plain = new byte[cipherLen];
        var tag = pkt.AsSpan(24 + cipherLen, 16);
        try
        {
            using var gcm = new System.Security.Cryptography.AesGcm(key, 16);
            gcm.Decrypt(nonce, pkt.AsSpan(24, cipherLen), tag, plain, aad);
            lastSeq = seq;
            opus = plain;
            return true;
        }
        catch { return false; }
    }

    /// <summary>Device block check: a known device uses its own flag; an unknown/missing id is rejected if its IP belongs to a blocked device.</summary>
    public static bool IsDeviceBlocked(string id, string remoteIp, System.Collections.Generic.IEnumerable<(string Id, string Ip, bool Blocked)> devices)
    {
        bool ipBlocked = false;
        if (devices != null)
        {
            foreach (var d in devices)
            {
                if (!string.IsNullOrEmpty(id) && string.Equals(d.Id, id, StringComparison.Ordinal))
                    return d.Blocked;
                if (d.Blocked && !string.IsNullOrEmpty(remoteIp) && string.Equals(d.Ip, remoteIp, StringComparison.Ordinal))
                    ipBlocked = true;
            }
        }
        return ipBlocked;
    }

    public static bool CanControlPc(bool settingEnabled, bool? overrideSetting = null) => overrideSetting ?? settingEnabled;
}
