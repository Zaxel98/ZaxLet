using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>Encrypted UDP Opus audio receiver (port 47892, LAN/Tailscale only) to avoid TCP head-of-line blocking.</summary>
public static class UdpMedia
{
    public const int Port = 47892;
    static readonly byte[] Magic = { (byte)'Z', (byte)'X', (byte)'A', (byte)'1' };
    static UdpClient _udp;
    static CancellationTokenSource _cts;
    static OpusIn _opus;
    static long _lastSeq = -1;

    public static void Start()
    {
        Stop();
        try
        {
            _udp = new UdpClient(Port);
            _cts = new CancellationTokenSource();
            _opus = new OpusIn();
            _lastSeq = -1;
            var tok = _cts.Token;
            _ = Task.Run(() => Loop(_udp, tok), tok);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    public static void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _udp?.Close(); } catch { }
        _udp = null; _cts = null;
        _opus = null;
    }

    static async Task Loop(UdpClient u, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var res = await u.ReceiveAsync(ct);
                if (!ShareRules.IsLocal(res.RemoteEndPoint.Address)) continue;
                var token = Settings.Cur.ShareToken ?? "";
                if (TryDecryptPacket(token, ref _lastSeq, res.Buffer, out var opus))
                {
                    var pcm = _opus?.Decode(opus);
                    if (pcm != null && pcm.Length > 0) PhoneAudio.Push(pcm);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    public static byte[] DeriveKey(string token) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("zaxlet-udp-audio:" + (token ?? "")));

    public static byte[] EncryptPacket(string token, long seq, byte[] opus)
    {
        var key = DeriveKey(token);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var aad = new byte[12];
        Buffer.BlockCopy(Magic, 0, aad, 0, 4);
        BinaryPrimitives.WriteInt64LittleEndian(aad.AsSpan(4, 8), seq);
        var pkt = new byte[12 + 12 + opus.Length + 16];
        Buffer.BlockCopy(aad, 0, pkt, 0, 12);
        Buffer.BlockCopy(nonce, 0, pkt, 12, 12);
        using var gcm = new AesGcm(key, 16);
        gcm.Encrypt(nonce, opus, pkt.AsSpan(24, opus.Length), pkt.AsSpan(24 + opus.Length, 16), aad);
        return pkt;
    }

    public static bool TryDecryptPacket(string token, ref long lastSeq, byte[] pkt, out byte[] opus)
    {
        opus = null;
        if (pkt == null || pkt.Length <= 40) return false;
        if (pkt[0] != Magic[0] || pkt[1] != Magic[1] || pkt[2] != Magic[2] || pkt[3] != Magic[3]) return false;
        long seq = BinaryPrimitives.ReadInt64LittleEndian(pkt.AsSpan(4, 8));
        if (seq <= lastSeq) return false;
        var key = DeriveKey(token);
        var aad = pkt.AsSpan(0, 12);
        var nonce = pkt.AsSpan(12, 12);
        int cipherLen = pkt.Length - 40;
        var plain = new byte[cipherLen];
        var tag = pkt.AsSpan(24 + cipherLen, 16);
        try
        {
            using var gcm = new AesGcm(key, 16);
            gcm.Decrypt(nonce, pkt.AsSpan(24, cipherLen), tag, plain, aad);
            lastSeq = seq;
            opus = plain;
            return true;
        }
        catch { return false; }
    }
}
