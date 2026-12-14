using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace ZaxLet;

/// <summary>
/// Gentle pill alerts for high CPU/GPU temperature (>= 90 °C, with the full-screen HUD), low laptop battery (<= 15%), and full battery (100%).
/// Uses hysteresis so each episode only alerts once until conditions return to safe levels.
/// </summary>
public sealed class SysAlerts
{
    const double TempHighC = 90;
    const double TempResetC = 80;
    const int BatLowPct = 15;
    const int BatLowResetPct = 25;
    const int BatFullPct = 100;
    const double IntervalSec = 30;
    const double HudIntervalSec = 10;   // a hot spike shorter than this can be missed
    const double SaverIntervalSec = 90;
    const double AlertSec = 8;

    public static readonly SysAlerts I = new();

    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(IntervalSec) };
    readonly SysMon _mon = new();
    bool _busy, _cpuHot, _gpuHot, _batLow, _batFull;

    SysAlerts() { _t.Tick += async (_, _) => await TickAsync(); }

    public void Start() => _t.Start();

    static void Ui(Action a) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(a);

    async Task TickAsync()
    {
        var iv = TimeSpan.FromSeconds(PowerSaver.On ? SaverIntervalSec : Settings.Cur.OverheatHud ? HudIntervalSec : IntervalSec);
        if (_t.Interval != iv) _t.Interval = iv;
        if (_busy) return;
        _busy = true;
        try
        {
            CheckBattery();
            await _mon.SampleTempsAsync();
            bool cpu = CheckTemp(_mon.CpuTemp, ref _cpuHot, "Suhu CPU tinggi: {0:0}°C");
            bool gpu = CheckTemp(_mon.GpuTemp, ref _gpuHot, "Suhu GPU tinggi: {0:0}°C");
            if ((cpu || gpu) && Settings.Cur.OverheatHud) Ui(OverheatWindow.Flash);
        }
        catch (Exception ex) { App.Log(ex); }
        finally { _busy = false; }
    }

    /// <summary>True once per hot episode: it has to cool below the reset temperature before it counts again.</summary>
    static bool CheckTemp(double? temp, ref bool active, string fmt)
    {
        if (temp is not { } c) return false;
        if (c >= TempHighC)
        {
            if (active) return false;
            active = true;
            Ui(() => IslandWindow.Instance?.Alert(L.F(fmt, c), AlertSec));
            return true;
        }
        if (c < TempResetC) active = false;
        return false;
    }

    void CheckBattery()
    {
        try
        {
            var ps = WF.SystemInformation.PowerStatus;
            if ((ps.BatteryChargeStatus & WF.BatteryChargeStatus.NoSystemBattery) != 0) return;

            int pct = (int)Math.Round(Math.Clamp(ps.BatteryLifePercent, 0, 1) * 100);
            bool charging = ps.PowerLineStatus == WF.PowerLineStatus.Online;

            if (!charging && pct <= BatLowPct)
            {
                if (!_batLow)
                {
                    _batLow = true;
                    Ui(() => IslandWindow.Instance?.Alert(L.F("Baterai tinggal {0}%", pct), AlertSec));
                }
            }
            else if (pct > BatLowResetPct)
            {
                _batLow = false;
            }

            if (charging && pct >= BatFullPct)
            {
                if (!_batFull)
                {
                    _batFull = true;
                    Ui(() => IslandWindow.Instance?.Alert(L.T("Baterai penuh 100%"), AlertSec));
                }
            }
            else if (!charging)
            {
                _batFull = false;
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }
}
