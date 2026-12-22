namespace ZaxLet;

// Only the toggles Presets touches: the real Settings pulls in WPF and DPAPI, which this project cannot compile.
public sealed class Settings
{
    public bool OsdOn, DownloadAlert, PrivacyOn, NotifNewDefault, NotifOngoing, IdleUsage, IdleSpeed, IdleWave, IdleLyrics, PillAudioViz;
}
