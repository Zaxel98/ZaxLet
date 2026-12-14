using System;
using System.IO;
using System.Text;
#if WINDOWS
using System.Diagnostics;
using System.Runtime.InteropServices;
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
    const int MmWimData = 0x3C0;
    const int CallbackFunction = 0x00030000;
    const int BufBytes = 3200;   // 100 ms at 16 kHz 16-bit mono
    const int BufCount = 4;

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

    delegate void WaveInProc(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr phwi, uint uDeviceId, ref WaveFormatEx pwfx, WaveInProc dwCallback, IntPtr dwInstance, uint fdwOpen);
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
    static WaveInProc _cb;
    static MemoryStream _pcm;
    static GCHandle[] _bufHandles;
    static IntPtr[] _hdrPtrs;
    static bool _recording, _busy;

    public static bool Recording { get { lock (_lk) return _recording; } }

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
            _cb = OnWaveIn;
            if (waveInOpen(out _hwi, 0xFFFFFFFFu, ref fmt, _cb, IntPtr.Zero, CallbackFunction) != 0)
            {
                _pcm.Dispose(); _pcm = null; _cb = null;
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
            waveInStart(_hwi);
            _recording = true;
        }
        LiveActivity.Update(System.Text.Json.JsonSerializer.Serialize(new { id = "dictate", title = L.T("Dikte suara"), text = L.T("Merekam… tekan lagi untuk berhenti"), ttl = 300 }));
    }

    static void OnWaveIn(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
    {
        if (uMsg != MmWimData || dwParam1 == IntPtr.Zero) return;
        lock (_lk)
        {
            if (!_recording || _pcm == null) return;
            var hdr = Marshal.PtrToStructure<WaveHdr>(dwParam1);
            if (hdr.dwBytesRecorded > 0)
            {
                var tmp = new byte[hdr.dwBytesRecorded];
                Marshal.Copy(hdr.lpData, tmp, 0, tmp.Length);
                _pcm.Write(tmp, 0, tmp.Length);
            }
            waveInAddBuffer(hwi, dwParam1, Marshal.SizeOf<WaveHdr>());
        }
    }

    static void StopAndTranscribe()
    {
        IntPtr hwi;
        IntPtr[] hdrPtrs;
        GCHandle[] bufHandles;
        MemoryStream pcm;
        lock (_lk)
        {
            if (!_recording) return;
            _recording = false;
            _busy = true;
            hwi = _hwi;
            _hwi = IntPtr.Zero;
            hdrPtrs = _hdrPtrs;
            _hdrPtrs = null;
            bufHandles = _bufHandles;
            _bufHandles = null;
            pcm = _pcm;
            _pcm = null;
        }

        // Stop/reset winmm outside _lk so an in-flight OnWaveIn callback cannot deadlock on _lk.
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
        if (bufHandles != null)
            foreach (var h in bufHandles) if (h.IsAllocated) h.Free();
        _cb = null;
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
