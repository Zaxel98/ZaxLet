using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>Streams PC loopback audio (48 kHz mono 16-bit PCM via AudioFlow.Tap) over /pc/aud/ws.</summary>
public static class PcAudioOut
{
    static readonly List<Stream> Clients = new();

    public static event Action Changed;
    public static bool Active { get { lock (Clients) return Clients.Count > 0; } }

    public static void DisconnectAll()
    {
        Stream[] list;
        lock (Clients) { list = Clients.ToArray(); Clients.Clear(); }
        foreach (var s in list) { try { s.Dispose(); } catch { } }
        if (list.Length > 0) Changed?.Invoke();
    }

    public static async Task HandleSocket(Stream ns)
    {
        var q = new ConcurrentQueue<byte[]>();
        using var sig = new SemaphoreSlim(0, 64);
        void OnTap(float[] samples, int rate)
        {
            int count = samples?.Length ?? 0;
            if (count <= 0 || q.Count > 24) return;
            var pcm = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                int v = (int)Math.Clamp(samples[i] * 32767f, -32768f, 32767f);
                pcm[i * 2] = (byte)(v & 0xFF);
                pcm[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
            }
            q.Enqueue(pcm);
            try { sig.Release(); } catch { }
        }

        bool first;
        lock (Clients) { Clients.Add(ns); first = Clients.Count == 1; }
        if (first) Changed?.Invoke();
        AudioFlow.I.Acquire();
        AudioFlow.I.Tap += OnTap;
        using var cts = new CancellationTokenSource();
        try
        {
            while (!cts.IsCancellationRequested)
            {
                if (!await sig.WaitAsync(3000, cts.Token)) continue;
                while (q.TryDequeue(out var pcm))
                    await PcScreenStream.WriteWsFrame(ns, 2, pcm, pcm.Length, cts.Token);
            }
        }
        catch { }
        finally
        {
            AudioFlow.I.Tap -= OnTap;
            AudioFlow.I.Release();
            bool last;
            lock (Clients) last = Clients.Remove(ns) && Clients.Count == 0;
            if (last) Changed?.Invoke();
        }
    }
}
