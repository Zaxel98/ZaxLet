using System;
using System.Threading;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>Music sleep timer: timed fade-out, or pause at the end of the track. Shares the volume and pause helpers of the rest of the service.</summary>
public sealed partial class MediaService
{
    static readonly int[] SleepPresets = { 15, 30, 45, 60 };
    const int SleepFadeSec = 20;
    const int SleepFadeSteps = 40;   // 500 ms per step for ~20 seconds

    public enum SleepModeKind { Off, Timed, EndOfTrack, Fading }
    public SleepModeKind SleepMode { get; private set; } = SleepModeKind.Off;
    public int SleepPresetMinutes { get; private set; }
    DateTime _sleepEndUtc;
    System.Threading.Timer _sleepT;
    readonly object _sleepLk = new();
    float? _fadeOrigVol;
    float? _fadeLastSetVol;
    int _fadeStep;
    bool _pausingForSleep;

    public TimeSpan SleepRemaining
    {
        get
        {
            lock (_sleepLk)
            {
                if (SleepMode != SleepModeKind.Timed) return TimeSpan.Zero;
                var rem = _sleepEndUtc - DateTime.UtcNow;
                return rem > TimeSpan.Zero ? rem : TimeSpan.Zero;
            }
        }
    }

    // ---------- music sleep timer ----------
    public void CycleSleepTimer()
    {
        int nextMin = 0;
        bool endOfTrack = false;
        lock (_sleepLk)
        {
            if (SleepMode == SleepModeKind.Off) nextMin = SleepPresets[0];
            else if (SleepMode == SleepModeKind.Timed)
            {
                int idx = Array.IndexOf(SleepPresets, SleepPresetMinutes);
                if (idx >= 0 && idx + 1 < SleepPresets.Length) nextMin = SleepPresets[idx + 1];
                else if (idx == SleepPresets.Length - 1) endOfTrack = true;
            }
        }
        if (endOfTrack) SetSleepEndOfTrack();
        else if (nextMin > 0) SetSleepMinutes(nextMin);
        else CancelSleepTimer();
    }

    public void SetSleepMinutes(int minutes)
    {
        minutes = Math.Clamp(minutes, 1, 480);
        lock (_sleepLk)
        {
            RestoreSleepVolumeLocked();
            SleepMode = SleepModeKind.Timed;
            SleepPresetMinutes = minutes;
            _sleepEndUtc = DateTime.UtcNow.AddMinutes(minutes);
            _sleepT ??= new System.Threading.Timer(_ => OnSleepTick(), null, Timeout.Infinite, Timeout.Infinite);
            _sleepT.Change(TimeSpan.FromMinutes(minutes), Timeout.InfiniteTimeSpan);
        }
        Ui(() => Changed?.Invoke());
    }

    public void SetSleepEndOfTrack()
    {
        lock (_sleepLk)
        {
            RestoreSleepVolumeLocked();
            SleepMode = SleepModeKind.EndOfTrack;
            SleepPresetMinutes = 0;
            _sleepT?.Change(Timeout.Infinite, Timeout.Infinite);
        }
        Ui(() => Changed?.Invoke());
    }

    public void CancelSleepTimer()
    {
        bool had;
        lock (_sleepLk)
        {
            had = SleepMode != SleepModeKind.Off || _fadeOrigVol != null;
            SleepMode = SleepModeKind.Off;
            SleepPresetMinutes = 0;
            _sleepT?.Change(Timeout.Infinite, Timeout.Infinite);
            RestoreSleepVolumeLocked();
        }
        if (had) Ui(() => Changed?.Invoke());
    }

    void RestoreSleepVolume()
    {
        lock (_sleepLk)
        {
            _sleepT?.Change(Timeout.Infinite, Timeout.Infinite);
            RestoreSleepVolumeLocked();
        }
    }

    void RestoreSleepVolumeLocked()
    {
        _fadeLastSetVol = null;
        if (_fadeOrigVol is not float v) return;
        _fadeOrigVol = null;
        try { AudioEndpoint.SetVolume(v, unmute: false); } catch (Exception ex) { App.Log(ex); }
    }

    void OnSleepTick()
    {
        bool notify = false;
        lock (_sleepLk)
        {
            if (SleepMode == SleepModeKind.Timed)
            {
                var rem = _sleepEndUtc - DateTime.UtcNow;
                if (rem > TimeSpan.FromMilliseconds(50))
                {
                    _sleepT?.Change(rem, Timeout.InfiniteTimeSpan);
                    return;
                }
                float? vol = null;
                try { vol = AudioEndpoint.Volume(); } catch (Exception ex) { App.Log(ex); }
                if (vol is float v && v > 0.01f)
                {
                    _fadeOrigVol = v;
                    _fadeLastSetVol = v;
                    _fadeStep = 0;
                    SleepMode = SleepModeKind.Fading;
                    int stepMs = SleepFadeSec * 1000 / SleepFadeSteps;
                    _sleepT?.Change(stepMs, stepMs);
                    notify = true;
                }
                else
                {
                    FinishSleepLocked();
                    notify = true;
                }
            }
            else if (SleepMode == SleepModeKind.Fading)
            {
                float? cur = null;
                try { cur = AudioEndpoint.Volume(); } catch (Exception ex) { App.Log(ex); }
                if (cur is float cv && _fadeLastSetVol is float lv && Math.Abs(cv - lv) > 0.05f)
                {
                    // User adjusted volume manually: stop fading without overwriting user's choice
                    SleepMode = SleepModeKind.Off;
                    SleepPresetMinutes = 0;
                    _sleepT?.Change(Timeout.Infinite, Timeout.Infinite);
                    _fadeOrigVol = null;
                    _fadeLastSetVol = null;
                    notify = true;
                }
                else
                {
                    _fadeStep++;
                    if (_fadeStep < SleepFadeSteps)
                    {
                        float target = (_fadeOrigVol ?? 0f) * (1f - (float)_fadeStep / SleepFadeSteps);
                        try
                        {
                            AudioEndpoint.SetVolume(target, unmute: false);
                            _fadeLastSetVol = target;
                        }
                        catch (Exception ex) { App.Log(ex); }
                    }
                    else
                    {
                        try
                        {
                            AudioEndpoint.SetVolume(0f, unmute: false);
                            _fadeLastSetVol = 0f;
                        }
                        catch (Exception ex) { App.Log(ex); }
                        FinishSleepLocked();
                        notify = true;
                    }
                }
            }
        }
        if (notify) Ui(() => Changed?.Invoke());
    }

    void FinishSleepLocked()
    {
        SleepMode = SleepModeKind.Off;
        SleepPresetMinutes = 0;
        _fadeLastSetVol = null;
        _sleepT?.Change(Timeout.Infinite, Timeout.Infinite);
        _pausingForSleep = true;
        _ = PauseAndRestoreAsync();
    }

    async Task PauseAndRestoreAsync()
    {
        try
        {
            await PauseIfPlayingAsync();
            await Task.Delay(250);
        }
        catch (Exception ex) { App.Log(ex); }
        finally
        {
            lock (_sleepLk)
            {
                RestoreSleepVolumeLocked();
                _pausingForSleep = false;
            }
            Ui(() => Changed?.Invoke());
        }
    }

    void OnTrackChangedForSleep()
    {
        bool pause = false;
        lock (_sleepLk)
        {
            if (SleepMode == SleepModeKind.EndOfTrack)
            {
                SleepMode = SleepModeKind.Off;
                SleepPresetMinutes = 0;
                _pausingForSleep = true;
                pause = true;
            }
        }
        if (pause) _ = PauseAfterTrackChangeAsync();
    }

    async Task PauseAfterTrackChangeAsync()
    {
        try { await PauseIfPlayingAsync(); }
        catch (Exception ex) { App.Log(ex); }
        finally { lock (_sleepLk) _pausingForSleep = false; Ui(() => Changed?.Invoke()); }
    }
}
