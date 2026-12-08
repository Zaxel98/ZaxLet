using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WF = System.Windows.Forms;

namespace ZaxLet;

/// <summary>Streams primary PC screen over /pc/scr/ws and receives remote control commands (gated by PcInput).</summary>
public static class PcScreenStream
{
    static readonly List<Stream> Clients = new();
    static CancellationTokenSource _cts;
    static readonly ImageCodecInfo JpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");

    public static event Action Changed;
    public static bool Active { get { lock (Clients) return Clients.Count > 0; } }

    public static void DisconnectAll()
    {
        Stream[] list;
        lock (Clients) { list = Clients.ToArray(); Clients.Clear(); }
        try { _cts?.Cancel(); } catch { }
        foreach (var s in list) { try { s.Dispose(); } catch { } }
        if (list.Length > 0) Changed?.Invoke();
    }

    public static async Task HandleSocket(Stream ns)
    {
        bool first;
        lock (Clients)
        {
            Clients.Add(ns);
            first = Clients.Count == 1;
        }
        if (first) Changed?.Invoke();
        var cts = new CancellationTokenSource();
        _cts = cts;
        var sendTask = Task.Run(() => SendLoop(ns, cts.Token), cts.Token);
        var hdr = new byte[14];
        try
        {
            while (!cts.IsCancellationRequested)
            {
                if (!await ReadExact(ns, hdr, 2, cts.Token)) break;
                int op = hdr[0] & 0x0F;
                bool masked = (hdr[1] & 0x80) != 0;
                int len7 = hdr[1] & 0x7F;
                byte[] ext = null;
                if (len7 == 126) { ext = new byte[2]; if (!await ReadExact(ns, ext, 2, cts.Token)) break; }
                else if (len7 == 127) { ext = new byte[8]; if (!await ReadExact(ns, ext, 8, cts.Token)) break; }
                long len = ShareRules.WsLength(len7, ext, 16384);
                if (len < 0) break;
                var mask = new byte[4];
                if (masked && !await ReadExact(ns, mask, 4, cts.Token)) break;
                var payload = new byte[len];
                if (len > 0 && !await ReadExact(ns, payload, (int)len, cts.Token)) break;
                if (masked) for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];
                if (op == 8) break;
                if (op == 1) PcInput.Handle(Encoding.UTF8.GetString(payload));
            }
        }
        catch { }
        finally
        {
            cts.Cancel();
            bool last;
            lock (Clients) last = Clients.Remove(ns) && Clients.Count == 0;
            if (last) Changed?.Invoke();
            try { await sendTask; } catch { }
        }
    }

    static async Task SendLoop(Stream ns, CancellationToken ct)
    {
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 55L);
        using var ms = new MemoryStream(65536);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var b = WF.Screen.PrimaryScreen.Bounds;
                int dstW = Math.Min(b.Width, 1280);
                int dstH = (int)Math.Round(b.Height * (dstW / (double)b.Width));
                using var raw = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(raw)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
                using var scaled = dstW == b.Width ? raw : new Bitmap(raw, dstW, dstH);
                ms.SetLength(0);
                scaled.Save(ms, JpegCodec, ep);
                var buf = ms.GetBuffer();
                int len = (int)ms.Length;
                await WriteWsFrame(ns, 2, buf, len, ct);
                await Task.Delay(95, ct);
            }
            catch { break; }
        }
    }

    internal static async Task WriteWsFrame(Stream ns, int op, byte[] data, int len, CancellationToken ct)
    {
        byte[] hdr = len < 126
            ? new[] { (byte)(0x80 | op), (byte)len }
            : new[] { (byte)(0x80 | op), (byte)126, (byte)(len >> 8), (byte)(len & 0xFF) };
        await ns.WriteAsync(hdr, ct);
        await ns.WriteAsync(data.AsMemory(0, len), ct);
        await ns.FlushAsync(ct);
    }

    static async Task<bool> ReadExact(Stream s, byte[] buf, int count, CancellationToken ct)
    {
        int got = 0;
        while (got < count)
        {
            int n = await s.ReadAsync(buf.AsMemory(got, count - got), ct);
            if (n <= 0) return false;
            got += n;
        }
        return true;
    }
}
