using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;

namespace ZaxLet;

/// <summary>
/// Screen recording without ffmpeg: Windows.Graphics.Capture delivers the frames, the H.264 encoder that ships with Windows
/// (hardware when the GPU has one) writes the MP4. Video only; recording with a microphone still goes through ffmpeg.
/// </summary>
public static class ScreenRecorder
{
    public static bool Active => _tc != null;

    static MediaTranscoder _tc;
    static Direct3D11CaptureFramePool _pool;
    static GraphicsCaptureSession _session;
    static BlockingCollection<Direct3D11CaptureFrame> _q;
    static Task _done;
    static volatile bool _stopping;
    static TimeSpan _t0 = TimeSpan.MinValue, _last = TimeSpan.MinValue;
    static Direct3D11CaptureFrame _held;   // the frame behind the sample the encoder is still using

    /// <summary>area = pixel rectangle in screen coordinates (even width and height), null = the whole primary monitor.</summary>
    public static async Task<bool> StartAsync(System.Drawing.Rectangle? area, int fps, string file)
    {
        if (Active) return false;
        try
        {
            if (!GraphicsCaptureSession.IsSupported()) return false;
            var item = ItemForPrimaryMonitor();
            var device = CreateDevice();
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

            var source = new MediaStreamSource(new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(
                MediaEncodingSubtypes.Bgra8, (uint)full.Width, (uint)full.Height))) { BufferTime = TimeSpan.Zero };
            source.SampleRequested += OnSample;

            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Audio = null;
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

            var stream = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.Read).AsRandomAccessStream();
            var prep = await _tc.PrepareMediaStreamSourceTranscodeAsync(source, stream, profile);
            if (!prep.CanTranscode) { Cleanup(); stream.Dispose(); TryDelete(file); return false; }

            _session = _pool.CreateCaptureSession(item);
            _session.IsCursorCaptureEnabled = true;
            _session.StartCapture();
            _done = prep.TranscodeAsync().AsTask().ContinueWith(t => { stream.Dispose(); if (t.IsFaulted) App.Log(t.Exception); });
            return true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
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
        try { if (_done != null) await Task.WhenAny(_done, Task.Delay(15000)); }
        catch (Exception ex) { App.Log(ex); }
        Cleanup();
    }

    static void OnSample(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs e)
    {
        _held?.Dispose(); _held = null;
        Direct3D11CaptureFrame f = null;
        while (f == null)
        {
            if (_q.IsCompleted) return;   // no sample = end of stream
            _q.TryTake(out f, 100);
        }
        if (_t0 == TimeSpan.MinValue) _t0 = f.SystemRelativeTime;
        _held = f;
        e.Request.Sample = MediaStreamSample.CreateFromDirect3D11Surface(f.Surface, f.SystemRelativeTime - _t0);
    }

    static void Cleanup()
    {
        try { _pool?.Dispose(); } catch { }
        try { _held?.Dispose(); } catch { }
        _pool = null; _session = null; _tc = null; _held = null; _done = null;
        if (_q != null) { while (_q.TryTake(out var f)) f.Dispose(); _q = null; }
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
