using System;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZaxLet;

/// <summary>Detects structured clipboard text (URL, HEX color, JWT, JSON, Unix timestamp, Base64) and provides 1-click transforms.</summary>
public static class ClipboardSmart
{
    public sealed record SmartAction(string Label, bool IsUrl, Func<string> Run);

    static readonly Regex HexRx = new(@"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$", RegexOptions.Compiled);
    static readonly Regex JwtRx = new(@"^eyJ[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]*$", RegexOptions.Compiled);

    public static SmartAction Detect(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 65536) return null;
        var s = text.Trim();
        bool oneLine = s.IndexOf('\n') < 0 && s.IndexOf('\r') < 0;

        if (oneLine && Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp))
            return new SmartAction("Buka URL", true, () => u.AbsoluteUri);

        if (oneLine && HexRx.IsMatch(s))
        {
            return new SmartAction("RGB", false, () =>
            {
                var h = s[1..];
                if (h.Length == 3) h = $"{h[0]}{h[0]}{h[1]}{h[1]}{h[2]}{h[2]}";
                int r = int.Parse(h[..2], NumberStyles.HexNumber), g = int.Parse(h[2..4], NumberStyles.HexNumber), b = int.Parse(h[4..6], NumberStyles.HexNumber);
                return $"rgb({r}, {g}, {b})";
            });
        }

        if (oneLine && JwtRx.IsMatch(s))
        {
            return new SmartAction("Decode JWT", false, () =>
            {
                var p = s.Split('.')[1].Replace('-', '+').Replace('_', '/');
                p = p.PadRight((p.Length + 3) & ~3, '=');
                var raw = Encoding.UTF8.GetString(Convert.FromBase64String(p));
                using var doc = JsonDocument.Parse(raw);
                return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
            });
        }

        if ((s.StartsWith('{') && s.EndsWith('}')) || (s.StartsWith('[') && s.EndsWith(']')))
        {
            try
            {
                using var doc = JsonDocument.Parse(s);
                return new SmartAction("Pretty JSON", false, () =>
                {
                    using var d = JsonDocument.Parse(s);
                    return JsonSerializer.Serialize(d.RootElement, new JsonSerializerOptions { WriteIndented = true });
                });
            }
            catch { }
        }

        if (oneLine && long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var ts))
        {
            if (s.Length == 10 && ts is >= 946684800 and <= 4102444800)
                return new SmartAction("Tanggal", false, () => DateTimeOffset.FromUnixTimeSeconds(ts).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
            if (s.Length == 13 && ts is >= 946684800000 and <= 4102444800000)
                return new SmartAction("Tanggal", false, () => DateTimeOffset.FromUnixTimeMilliseconds(ts).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        }

        if (oneLine && s.Length >= 12 && s.Length % 4 == 0 && IsBase64Text(s, out var decoded))
            return new SmartAction("Decode B64", false, () => decoded);

        return null;
    }

    static bool IsBase64Text(string s, out string decoded)
    {
        decoded = null;
        try
        {
            var bytes = Convert.FromBase64String(s);
            if (bytes.Length == 0) return false;
            var txt = Encoding.UTF8.GetString(bytes);
            foreach (var ch in txt) if (char.IsControl(ch) && ch is not ('\r' or '\n' or '\t')) return false;
            decoded = txt;
            return true;
        }
        catch { return false; }
    }
}
