namespace ZaxLet;

public readonly record struct DiscordDisplay(string Text, string Hint, bool IsConnected, bool IsDisconnected);

/// <summary>Pure status and hint formatting for Discord in the Communication tab.</summary>
public static class DiscordStatus
{
    public static DiscordDisplay Describe(
        bool configured,
        bool connected,
        bool everConnected,
        bool discordRunning,
        bool inVoice,
        string channel,
        string speaking,
        string rawError)
    {
        if (connected)
        {
            string txt = inVoice
                ? "Voice: " + channel + (string.IsNullOrEmpty(speaking) ? "" : "  ·  " + speaking)
                : L.T("Tidak sedang di voice channel");
            return new DiscordDisplay(txt, L.T("Terhubung lewat RPC lokal Discord."), true, false);
        }
        if (everConnected)
            return new DiscordDisplay(L.T("Terputus"), L.T("Sambungan ke Discord terputus. Buka kembali Discord untuk menyambung ulang."), false, true);

        if (configured && !string.IsNullOrWhiteSpace(rawError))
            return new DiscordDisplay(rawError, L.T("Terhubung lewat RPC lokal Discord."), false, false);

        if (!discordRunning)
            return new DiscordDisplay(L.T("Discord tidak berjalan"), L.T("Buka aplikasi Discord desktop untuk memakai kontrol di sini."), false, false);

        return new DiscordDisplay(
            L.T("Discord berjalan"),
            L.T(configured
                ? "Terhubung lewat RPC lokal Discord."
                : "Tombol memfokuskan Discord sebentar lalu menekan pintasan bawaannya. Keluar VC dan status voice butuh sambungan sekali (ketuk Keluar VC)."),
            false, false);
    }
}
