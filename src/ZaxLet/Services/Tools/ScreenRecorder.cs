using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;

namespace ZaxLet;

/// <summary>
/// Screen recording without ffmpeg: Windows.Graphics.Capture delivers the frames, the H.264 encoder that ships with Windows
/// (hardware when the GPU has one) writes the MP4. The microphone (default capture device) comes in through WASAPI, the same way AudioFlow reads PC audio.
/// </summary>
public static class ScreenRecorder
{
    public const int StopTimeoutMs = 15000;
    const int AudioQueueCap = 200;   // ~2s at 10ms WASAPI packets

    public static bool Active => _tc != null;
    /// <summary>True when the last started recording carries microphone audio.</summary>
    public static bool MicOn { get; private set; }

    static BlockingCollection<(byte[] Pcm, TimeSpan At, TimeSpan Len)> _aq;
    static Thread _micTh;
    static volatile bool _micRun;

    static MediaTranscoder _tc;
    static IDirect3DDevice _dev;
    static Direct3D11CaptureFramePool _pool;
    static GraphicsCaptureSession _session;
    static BlockingCollection<Direct3D11CaptureFrame> _q;
    static Task _done;
    static volatile bool _stopping;
    static TimeSpan _t0 = TimeSpan.MinValue, _last = TimeSpan.MinValue;
    static Direct3D11CaptureFrame _held;   // the frame behind the sample the encoder is still using

    /// <summary>area = pixel rectangle in screen coordinates (even width and height), null = the whole primary monitor.</summary>
    public static async Task<bool> StartAsync(System.Drawing.Rectangle? area, int fps, string file, bool withMic = false)
    {
        if (Active) return false;
        Windows.Storage.Streams.IRandomAccessStream stream = null;
        try
        {
            if (!GraphicsCaptureSession.IsSupported()) return false;
            var item = ItemForPrimaryMonitor();
            _dev = CreateDevice();
            var device = _dev;
            var full = item.Size;
            var bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            int w = area?.Width ?? full.Width, h = area?.Height ?? full.Height;

            _q = new BlockingCollection<Direct3D11CaptureFrame>(3);
            _stopping = false; _t0 = _last = TimeSpan.MinValue;
            var gap = TimeSpan.FromSeconds(0.9 / fps);
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, full);
            _pool.FrameArrived += (p, _) =>
            {
                var f = p.TryGetNextFrame();
                if (f == null) return;
                if (_stopping || (_last != TimeSpan.MinValue && f.SystemRelativeTime - _last < gap) || !_q.TryAdd(f)) { f.Dispose(); return; }
                _last = f.SystemRelativeTime;
            };

            int rate = 0, ch = 0;
            var aq = new BlockingCollection<(byte[], TimeSpan, TimeSpan)>(AudioQueueCap);
            _aq = aq;
            MicOn = withMic && StartMic(aq, out rate, out ch);   // no mic or an unsupported format: record without audio

            var vd = new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)full.Width, (uint)full.Height));
            var source = MicOn
                ? new MediaStreamSource(vd, new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm((uint)rate, (uint)ch, 16)))
                : new MediaStreamSource(vd);
            source.BufferTime = TimeSpan.Zero;
            source.SampleRequested += OnSample;

            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Audio = MicOn ? AudioEncodingProperties.CreateAac((uint)rate, (uint)ch, 128_000) : null;
            profile.Video.Width = (uint)w; profile.Video.Height = (uint)h;
            profile.Video.FrameRate.Numerator = (uint)fps; profile.Video.FrameRate.Denominator = 1;
            profile.Video.Bitrate = (uint)Math.Clamp(w * (double)h * fps * 0.08, 2_000_000, 40_000_000);

            _tc = new MediaTranscoder { HardwareAccelerationEnabled = true };
            if (area is { } a)
            {
                var fx = new VideoTransformEffectDefinition
                {
                    CropRectangle = new Rect(a.X - bounds.X, a.Y - bounds.Y, w, h),
                    OutputSize = new Windows.Foundation.Size(w, h),
                };
                _tc.AddVideoEffect(fx.ActivatableClassId, true, fx.Properties);
            }

            stream = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.Read).AsRandomAccessStream();
            var prep = await _tc.PrepareMediaStreamSourceTranscodeAsync(source, stream, profile);
            if (!prep.CanTranscode) { Cleanup(); stream.Dispose(); TryDelete(file); return false; }

            _session = _pool.CreateCaptureSession(item);
            _session.IsCursorCaptureEnabled = true;
            _session.StartCapture();
            var outStream = stream;
            stream = null;
            _done = prep.TranscodeAsync().AsTask().ContinueWith(t => { outStream.Dispose(); if (t.IsFaulted) App.Log(t.Exception); });
            return true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            try { stream?.Dispose(); } catch { }
            Cleanup();
            TryDelete(file);
            return false;
        }
    }

    public static async Task StopAsync()
    {
        if (!Active) return;
        _stopping = true;
        try { _session?.Dispose(); } catch { }
        _q?.CompleteAdding();
        _micRun = false;
        var micTh = _micTh;
        if (micTh != null && micTh.IsAlive)
            await Task.Run(() => { try { micTh.Join(2000); } catch { } });
        try { _aq?.CompleteAdding(); } catch { }
        try { if (_done != null) await Task.WhenAny(_done, Task.Delay(StopTimeoutMs)); }
        catch (Exception ex) { App.Log(ex); }
        Cleanup();
    }

    static void OnSample(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs e)
    {
        if (e.Request.StreamDescriptor is AudioStreamDescriptor)
        {
            var aq = _aq;
            while (aq != null && !aq.IsCompleted)
            {
                (byte[] Pcm, TimeSpan At, TimeSpan Len) a;
                try { if (!aq.TryTake(out a, 100)) continue; }
                catch (ObjectDisposedException) { return; }
                using var w = new DataWriter();
                w.WriteBytes(a.Pcm);
                e.Request.Sample = MediaStreamSample.CreateFromBuffer(w.DetachBuffer(), a.At);
                e.Request.Sample.Duration = a.Len;
                return;
            }
            return;   // no sample = end of stream
        }
        _held?.Dispose(); _held = null;
        Direct3D11CaptureFrame f = null;
        var q = _q;
        while (f == null)
        {
            if (q == null || q.IsCompleted) return;   // no sample = end of stream
            q.TryTake(out f, 100);
        }
        if (_t0 == TimeSpan.MinValue) _t0 = f.SystemRelativeTime;
        _held = f;
        e.Request.Sample = MediaStreamSample.CreateFromDirect3D11Surface(f.Surface, f.SystemRelativeTime - _t0);
    }

    // ---- microphone: WASAPI shared-mode capture on its own thread (COM objects must stay on the thread that created them) ----

    /// <summary>Starts the capture thread and waits until the default microphone is open. False = no usable microphone.</summary>
    static bool StartMic(BlockingCollection<(byte[], TimeSpan, TimeSpan)> aq, out int rate, out int ch)
    {
        int r = 0, c = 0;
        var ready = new ManualResetEventSlim();   // not disposed: the thread may still Set() it after this method returns
        _micRun = true;
        _micTh = new Thread(() => MicLoop(ready, aq, ref r, ref c)) { IsBackground = true, Name = "zaxlet-mic" };
        _micTh.Start();
        bool ok = ready.Wait(3000) && r > 0;
        if (!ok) _micRun = false;
        rate = r; ch = c;
        return ok;
    }

    static void MicLoop(ManualResetEventSlim ready, BlockingCollection<(byte[], TimeSpan, TimeSpan)> aq, ref int rate, ref int ch)
    {
        AudioEndpoint.IEnumerator en = null;
        AudioEndpoint.IDevice dev = null;
        AudioFlow.IAudioClient ac = null;
        AudioFlow.IAudioCaptureClient cap = null;
        IntPtr pf = IntPtr.Zero;
        try
        {
            en = (AudioEndpoint.IEnumerator)new AudioEndpoint.MMDeviceEnumeratorCom();
            Marshal.ThrowExceptionForHR(en.GetDefaultAudioEndpoint(1, 0, out dev));   // eCapture, eConsole
            var iidAc = typeof(AudioFlow.IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(dev.Activate(ref iidAc, 23, IntPtr.Zero, out var o));
            ac = (AudioFlow.IAudioClient)o;
            Marshal.ThrowExceptionForHR(ac.GetMixFormat(out pf));
            int tag = Marshal.ReadInt16(pf, 0) & 0xFFFF, c = Marshal.ReadInt16(pf, 2), r = Marshal.ReadInt32(pf, 4), bits = Marshal.ReadInt16(pf, 14);
            bool isFloat = tag == 3 || (tag == 0xFFFE && Marshal.ReadInt32(pf, 24) == 3);
            bool fmtOk = (r == 44100 || r == 48000) && c is 1 or 2 && (isFloat ? bits == 32 : bits == 16);   // what the AAC encoder takes
            if (fmtOk) Marshal.ThrowExceptionForHR(ac.Initialize(0, 0, 2_000_000, 0, pf, IntPtr.Zero));   // shared, 200 ms buffer
            Marshal.FreeCoTaskMem(pf);
            pf = IntPtr.Zero;
            if (!fmtOk) throw new NotSupportedException($"mic format {tag}/{bits} bit {r} Hz {c} ch");
            var iidCap = typeof(AudioFlow.IAudioCaptureClient).GUID;
            Marshal.ThrowExceptionForHR(ac.GetService(ref iidCap, out var cs));
            cap = (AudioFlow.IAudioCaptureClient)cs;
            Marshal.ThrowExceptionForHR(ac.Start());
            rate = r; ch = c;
            ready.Set();

            long samples = 0;
            TimeSpan baseAt = TimeSpan.MinValue;
            while (_micRun)
            {
                Thread.Sleep(10);
                while (_micRun && cap.GetNextPacketSize(out var n) == 0 && n > 0)
                {
                    Marshal.ThrowExceptionForHR(cap.GetBuffer(out var data, out var frames, out var flags, out _, out var qpc));
                    var pcm = new byte[frames * c * 2];
                    if ((flags & 2) == 0)   // AUDCLNT_BUFFERFLAGS_SILENT: leave zeros
                        for (int i = 0; i < frames * c; i++)
                        {
                            short s = isFloat ? (short)Math.Clamp(BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, i * 4)) * 32767f, -32768f, 32767f) : Marshal.ReadInt16(data, i * 2);
                            pcm[2 * i] = (byte)s; pcm[2 * i + 1] = (byte)(s >> 8);
                        }
                    Marshal.ThrowExceptionForHR(cap.ReleaseBuffer(frames));
                    var t0 = _t0;
                    if (t0 == TimeSpan.MinValue) continue;   // the first video frame sets time zero; earlier audio is dropped
                    // qpc is in 100 ns units on the same clock as the capture frames' SystemRelativeTime
                    if (baseAt == TimeSpan.MinValue) baseAt = TimeSpan.FromTicks(Math.Max(0, (long)qpc - t0.Ticks));
                    try { aq.TryAdd((pcm, baseAt + TimeSpan.FromSeconds(samples / (double)r), TimeSpan.FromSeconds(frames / (double)r))); }
                    catch (InvalidOperationException) { }
                    samples += frames;
                }
            }
            ac.Stop();
        }
        catch (Exception ex) { App.Log(ex); }
        finally
        {
            ready.Set();
            _micRun = false;
            try { aq.CompleteAdding(); } catch { }
            if (pf != IntPtr.Zero) Marshal.FreeCoTaskMem(pf);
            if (cap != null) Marshal.ReleaseComObject(cap);
            if (ac != null) Marshal.ReleaseComObject(ac);
            if (dev != null) Marshal.ReleaseComObject(dev);
            if (en != null) Marshal.ReleaseComObject(en);
        }
    }

    static void Cleanup()
    {
        _micRun = false; MicOn = false;
        var micTh = _micTh; _micTh = null;
        var aq = _aq; _aq = null;
        if (micTh != null && micTh.IsAlive) { try { micTh.Join(2000); } catch { } }
        try { aq?.CompleteAdding(); } catch { }
        if (micTh == null || !micTh.IsAlive) { try { aq?.Dispose(); } catch { } }
        try { _pool?.Dispose(); } catch { }
        try { _held?.Dispose(); } catch { }
        try { _dev?.Dispose(); } catch { }
        _pool = null; _session = null; _tc = null; _held = null; _done = null; _dev = null;
        if (_q != null) { while (_q.TryTake(out var f)) f.Dispose(); try { _q.Dispose(); } catch { } _q = null; }
    }

    static void TryDelete(string file) { try { File.Delete(file); } catch { } }

    // ---- Direct3D device and capture item (the two things the WinRT API cannot create by itself) ----

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint nLevels, uint sdk, out IntPtr device, out int level, out IntPtr context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr className, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point p, uint flags);

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow(IntPtr hwnd, [In] ref Guid iid);
        IntPtr CreateForMonitor(IntPtr hmon, [In] ref Guid iid);
    }

    static IDirect3DDevice CreateDevice()
    {
        const uint BgraSupport = 0x20;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, 7, out var dev, out _, out var ctx));
        try
        {
            var iidDxgi = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dev, in iidDxgi, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try { return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        finally { Marshal.Release(ctx); Marshal.Release(dev); }
    }

    static GraphicsCaptureItem ItemForPrimaryMonitor()
    {
        var iidInterop = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
        var iidItem = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        const string cls = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(cls, cls.Length, out var hs));
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(hs, ref iidInterop, out var factory));
            try
            {
                var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory);
                var hmon = MonitorFromPoint(System.Drawing.Point.Empty, 1);   // MONITOR_DEFAULTTOPRIMARY
                var ptr = interop.CreateForMonitor(hmon, ref iidItem);
                try { return WinRT.MarshalInspectable<GraphicsCaptureItem>.FromAbi(ptr); }
                finally { Marshal.Release(ptr); }
            }
            finally { Marshal.Release(factory); }
        }
        finally { WindowsDeleteString(hs); }
    }
}
