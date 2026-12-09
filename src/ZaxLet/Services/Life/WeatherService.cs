using System;
using System.Globalization;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace ZaxLet;

/// <summary>
/// Weather from open-meteo.com (no API key). Off by default: only the location coordinates in Settings are sent. Updated every 30 minutes
/// only while enabled; rain alerts appear in the pill at most once every 3 hours.
/// </summary>
public sealed class WeatherService
{
    public static readonly WeatherService I = new();
    public event Action Changed;
    public WeatherParse.Now Current;
    public bool Loading { get; private set; }
    public string LastError { get; private set; } = "";
    public DateTime UpdatedAt { get; private set; } = DateTime.MinValue;
    public bool IsStale => Current != null && UpdatedAt != DateTime.MinValue && DateTime.Now - UpdatedAt > TimeSpan.FromMinutes(45);
    public string Summary => Current == null ? "" : $"{Current.Temp:0}°C · {L.T(WeatherParse.Describe(Current.Code))}";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMinutes(30) };
    DateTime _rainAt = DateTime.MinValue, _lastAt = DateTime.MinValue;

    WeatherService()
    {
        _t.Tick += async (_, _) => await Refresh();
        LocationService.Changed += () => { if (Settings.Cur.WeatherOn) _ = Refresh(); };
    }

    /// <summary>Start or stop according to Settings (called at startup and whenever Settings change).</summary>
    public void Apply()
    {
        _t.Stop();
        if (!Settings.Cur.WeatherOn)
        {
            Loading = false;
            LastError = "";
            if (Current != null) { Current = null; UpdatedAt = DateTime.MinValue; Changed?.Invoke(); }
            return;
        }
        _t.Start();
        if (Current == null || DateTime.Now - _lastAt > TimeSpan.FromMinutes(5)) _ = Refresh();   // changes to other Settings do not trigger a new request
    }

    public Task RefreshNowAsync() => Refresh();

    async Task Refresh()
    {
        var s = Settings.Cur;
        if (!s.WeatherOn || (s.Lat == 0 && s.Lon == 0) || Loading) return;
        _lastAt = DateTime.Now;
        Loading = true;
        LastError = "";
        Changed?.Invoke();
        try
        {
            var url = string.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0:0.###}&longitude={1:0.###}&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code&hourly=precipitation_probability&forecast_days=2&timezone=auto", s.Lat, s.Lon);
            var json = await Http.GetStringAsync(url);
            if (!Settings.Cur.WeatherOn) return;
            var cityNow = Settings.Cur.LocMode == "manual" ? DateTime.UtcNow.AddHours(Settings.TzHours) : DateTime.Now;
            var now = WeatherParse.Read(json, cityNow);
            if (now == null) { LastError = L.T("Data cuaca tidak terbaca"); return; }
            Current = now;
            UpdatedAt = DateTime.Now;
            LastError = "";
            if (s.RainAlert && now.RainNext2h >= 60 && DateTime.Now - _rainAt > TimeSpan.FromHours(3))
            {
                _rainAt = DateTime.Now;
                IslandWindow.Instance?.Alert(L.F("Kemungkinan hujan {0}% dalam 2 jam ke depan", now.RainNext2h), 10);
            }
        }
        catch (Exception ex) { LastError = L.T("Gagal memuat cuaca"); App.Log(ex); }   // network down: keep last displayed weather
        finally { Loading = false; Changed?.Invoke(); }
    }
}
