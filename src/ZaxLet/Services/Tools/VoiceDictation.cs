using System;
using System.IO;
using System.Text;
#if WINDOWS
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
#endif

namespace ZaxLet;

/// <summary>Offline voice dictation: records 16 kHz mono mic PCM via winmm.dll, transcribes with whisper.cpp, and pastes at cursor.</summary>
public static class VoiceDictation
{
    public static byte[] WriteWav(byte[] pcm16Mono16k)
    {
        pcm16Mono16k ??= Array.Empty<byte>();
        using var ms = new MemoryStream(44 + pcm16Mono16k.Length);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + pcm16Mono16k.Length);
        bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        bw.Write(16);
        bw.Write((short)1);          // PCM
        bw.Write((short)1);          // Mono
        bw.Write(16000);             // Sample rate
        bw.Write(32000);             // Byte rate (16000 * 1 * 2)
        bw.Write((short)2);          // Block align
        bw.Write((short)16);         // Bits per sample
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(pcm16Mono16k.Length);
        bw.Write(pcm16Mono16k);
        bw.Flush();
        return ms.ToArray();
    }

    public static string CleanTranscript(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Replace("[BLANK_AUDIO]", "", StringComparison.OrdinalIgnoreCase)
                   .Replace("(silence)", "", StringComparison.OrdinalIgnoreCase);
        var parts = s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", parts);
    }

#if WINDOWS
    const int CallbackEvent = 0x00050000;
    const uint WhdrDone = 0x00000001;
    const int BufBytes = 3200;   // 100 ms at 16 kHz 16-bit mono
    const int BufCount = 4;
    const int MaxRecordSeconds = 300;
    const int MaxPcmBytes = 32000 * MaxRecordSeconds;

    [StructLayout(LayoutKind.Sequential)]
    struct WaveFormatEx
    {
        public ushort wFormatTag, nChannels;
        public uint nSamplesPerSec, nAvgBytesPerSec;
        public ushort nBlockAlign, wBitsPerSample, cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHdr
    {
        public IntPtr lpData;
        public uint dwBufferLength, dwBytesRecorded, dwUser, dwFlags, dwLoops;
        public IntPtr lpNext, reserved;
    }

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr phwi, uint uDeviceId, ref WaveFormatEx pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr hwi, IntPtr pwh, int cbwh);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, int cbwh);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr hwi, IntPtr pwh, int cbwh);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInStop(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr hwi);
    [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    static readonly object _lk = new();
    static IntPtr _hwi;
    static AutoResetEvent _evt;
    static Thread _recTh;
    static MemoryStream _pcm;
    static GCHandle[] _bufHandles;
    static IntPtr[] _hdrPtrs;
    static volatile bool _recording;
    static bool _busy;

    public static bool Recording => _recording;

    public static void Toggle()
    {
        if (!WhisperPack.Installed)
        {
            IslandWindow.Instance?.Alert(L.T("Pasang add-on Dikte suara (Whisper) di Pengaturan → Add-on"), 6);
            return;
        }
        bool stopNow;
        lock (_lk)
        {
            if (_busy) return;
            stopNow = _recording;
        }
        if (stopNow) StopAndTranscribe();
        else StartRecording();
    }

    static void StartRecording()
    {
        lock (_lk)
        {
            if (_recording || _busy) return;
            var fmt = new WaveFormatEx
            {
                wFormatTag = 1,
                nChannels = 1,
                nSamplesPerSec = 16000,
                nAvgBytesPerSec = 32000,
                nBlockAlign = 2,
                wBitsPerSample = 16,
                cbSize = 0,
            };
            _pcm = new MemoryStream();
            _evt = new AutoResetEvent(false);
            if (waveInOpen(out _hwi, 0xFFFFFFFFu, ref fmt, _evt.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent) != 0)
            {
                _pcm.Dispose(); _pcm = null;
                _evt.Dispose(); _evt = null;
                IslandWindow.Instance?.Alert(L.T("Mikrofon tidak tersedia"), 4);
                return;
            }
            _bufHandles = new GCHandle[BufCount];
            _hdrPtrs = new IntPtr[BufCount];
            int hdrSize = Marshal.SizeOf<WaveHdr>();
            for (int i = 0; i < BufCount; i++)
            {
                var buf = new byte[BufBytes];
                _bufHandles[i] = GCHandle.Alloc(buf, GCHandleType.Pinned);
                var hdr = new WaveHdr { lpData = _bufHandles[i].AddrOfPinnedObject(), dwBufferLength = BufBytes };
                _hdrPtrs[i] = Marshal.AllocHGlobal(hdrSize);
                Marshal.StructureToPtr(hdr, _hdrPtrs[i], false);
                waveInPrepareHeader(_hwi, _hdrPtrs[i], hdrSize);
                waveInAddBuffer(_hwi, _hdrPtrs[i], hdrSize);
            }
            _recording = true;
            waveInStart(_hwi);
            var hwi = _hwi; var evt = _evt; var hdrPtrs = _hdrPtrs; var pcm = _pcm;
            _recTh = new Thread(() => RecordLoop(hwi, evt, hdrPtrs, pcm)) { IsBackground = true, Name = "zaxlet-dictate" };
            _recTh.Start();
        }
        LiveActivity.Update(System.Text.Json.JsonSerializer.Serialize(new { id = "dictate", title = L.T("Dikte suara"), text = L.T("Merekam… tekan lagi untuk berhenti"), ttl = MaxRecordSeconds }));
    }

    static void RecordLoop(IntPtr hwi, AutoResetEvent evt, IntPtr[] hdrPtrs, MemoryStream pcm)
    {
        int hdrSize = Marshal.SizeOf<WaveHdr>();
        var tmp = new byte[BufBytes];
        int next = 0;   // buffers fill in the order they were queued: always drain the oldest first
        try
        {
            while (_recording)
            {
                evt.WaitOne(200);
                if (!_recording) break;
                for (int done = 0; done < hdrPtrs.Length && _recording; done++)
                {
                    var ptr = hdrPtrs[next];
                    var hdr = Marshal.PtrToStructure<WaveHdr>(ptr);
                    if ((hdr.dwFlags & WhdrDone) == 0) break;
                    next = (next + 1) % hdrPtrs.Length;
                    if (hdr.dwBytesRecorded > 0)
                    {
                        int n = (int)Math.Min(hdr.dwBytesRecorded, (uint)tmp.Length);
                        int room = MaxPcmBytes - (int)pcm.Length;
                        if (room > 0)
                        {
                            int copy = Math.Min(n, room);
                            Marshal.Copy(hdr.lpData, tmp, 0, copy);
                            pcm.Write(tmp, 0, copy);
                        }
                        if (pcm.Length >= MaxPcmBytes)
                        {
                            _ = Task.Run(StopAndTranscribe);
                            return;
                        }
                    }
                    if (waveInAddBuffer(hwi, ptr, hdrSize) != 0)
                    {
                        _ = Task.Run(StopAndTranscribe);
                        return;
                    }
                }
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    static void StopAndTranscribe()
    {
        IntPtr hwi;
        IntPtr[] hdrPtrs;
        GCHandle[] bufHandles;
        MemoryStream pcm;
        AutoResetEvent evt;
        Thread recTh;
        lock (_lk)
        {
            if (!_recording) return;
            _recording = false;
            _busy = true;
            hwi = _hwi; _hwi = IntPtr.Zero;
            hdrPtrs = _hdrPtrs; _hdrPtrs = null;
            bufHandles = _bufHandles; _bufHandles = null;
            pcm = _pcm; _pcm = null;
            evt = _evt; _evt = null;
            recTh = _recTh; _recTh = null;
        }

        // Stop the reader thread before tearing down winmm headers so no buffer is reused or freed in flight.
        try { evt?.Set(); } catch { }
        if (recTh != null && recTh.IsAlive && recTh != Thread.CurrentThread)
        {
            try { recTh.Join(2000); } catch { }
        }
        if (hwi != IntPtr.Zero)
        {
            waveInStop(hwi);
            waveInReset(hwi);
            int hdrSize = Marshal.SizeOf<WaveHdr>();
            if (hdrPtrs != null)
            {
                foreach (var ptr in hdrPtrs)
                {
                    if (ptr == IntPtr.Zero) continue;
                    waveInUnprepareHeader(hwi, ptr, hdrSize);
                    Marshal.FreeHGlobal(ptr);
                }
            }
            waveInClose(hwi);
        }
        evt?.Dispose();
        if (bufHandles != null)
            foreach (var h in bufHandles) if (h.IsAllocated) h.Free();
        var pcmBytes = pcm?.ToArray() ?? Array.Empty<byte>();
        pcm?.Dispose();

        LiveActivity.Update(System.Text.Json.JsonSerializer.Serialize(new { id = "dictate", title = L.T("Dikte suara"), text = L.T("Mentranskripsi…"), ttl = 120 }));

        _ = Task.Run(() =>
        {
            var wav = Path.Combine(Path.GetTempPath(), $"zaxlet-dictate-{Guid.NewGuid():N}.wav");
            try
            {
                if (pcmBytes.Length < 1600)
                {
                    IslandWindow.Instance?.Alert(L.T("Rekaman terlalu singkat"), 3, null, false);
                    return;
                }
                File.WriteAllBytes(wav, WriteWav(pcmBytes));
                var psi = new ProcessStartInfo(WhisperPack.ExePath)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("-m"); psi.ArgumentList.Add(WhisperPack.ModelPath);
                psi.ArgumentList.Add("-f"); psi.ArgumentList.Add(wav);
                psi.ArgumentList.Add("-l"); psi.ArgumentList.Add("auto");
                psi.ArgumentList.Add("-nt");
                psi.ArgumentList.Add("--no-prints");
                using var p = Process.Start(psi);
                if (p == null)
                {
                    IslandWindow.Instance?.Alert(L.T("Gagal transkripsi suara"), 4, null, false);
                    return;
                }
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(true); } catch { }
                    p.WaitForExit(2000);
                    IslandWindow.Instance?.Alert(L.T("Transkripsi suara habis waktu"), 4, null, false);
                    return;
                }
                Task.WhenAll(outTask, errTask).Wait(2000);
                var raw = outTask.IsCompletedSuccessfully ? outTask.Result : "";
                var text = CleanTranscript(raw);
                if (string.IsNullOrEmpty(text))
                {
                    IslandWindow.Instance?.Alert(L.T("Tidak ada suara terdeteksi"), 3, null, false);
                    return;
                }
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        Clipboard.SetText(text);
                        keybd_event(0x11, 0, 0, UIntPtr.Zero);      // Ctrl down
                        keybd_event(0x56, 0, 0, UIntPtr.Zero);      // V down
                        keybd_event(0x56, 0, 2, UIntPtr.Zero);      // V up
                        keybd_event(0x11, 0, 2, UIntPtr.Zero);      // Ctrl up
                        IslandWindow.Instance?.Alert(L.T("Dikte ditempel"), 3, null, false);
                    }
                    catch (Exception ex) { App.Log(ex); }
                });
            }
            catch (Exception ex)
            {
                App.Log(ex);
                IslandWindow.Instance?.Alert(L.T("Gagal transkripsi suara"), 4, null, false);
            }
            finally
            {
                LiveActivity.Clear("dictate");
                try { File.Delete(wav); } catch { }
                lock (_lk) _busy = false;
            }
        });
    }
#endif
}
