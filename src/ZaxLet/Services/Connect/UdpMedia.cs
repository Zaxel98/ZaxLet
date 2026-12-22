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

    /// <summary>The phone restarts its packet numbers on every reconnect. Called only for an authenticated audio connection, never from a raw packet.</summary>
    public static void NewSession() => _lastSeq = -1;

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
        PhoneAudio.Stop();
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

    public static byte[] EncryptPacket(string token, long seq, byte[] opus) => ShareRules.EncryptUdpPacket(token, seq, opus);

    public static bool TryDecryptPacket(string token, ref long lastSeq, byte[] pkt, out byte[] opus) =>
        ShareRules.TryDecryptUdpPacket(token, ref lastSeq, pkt, out opus);
}
