using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ZaxLet;

public sealed record CityHit(string Name, string Admin1, string Country, double Lat, double Lon)
{
    public string Display => string.Join(", ", new[] { Name, Admin1, Country }.Where(x => !string.IsNullOrWhiteSpace(x)));
}

/// <summary>Pure Open-Meteo geocoding response parser for multi-result city selection.</summary>
public static class LocationParse
{
    public static List<CityHit> ParseCities(string json)
    {
        var list = new List<CityHit>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var rs) || rs.ValueKind != JsonValueKind.Array) return list;
            foreach (var r in rs.EnumerateArray())
            {
                if (!r.TryGetProperty("name", out var nm) || nm.ValueKind != JsonValueKind.String) continue;
                if (!r.TryGetProperty("latitude", out var la) || la.ValueKind != JsonValueKind.Number) continue;
                if (!r.TryGetProperty("longitude", out var lo) || lo.ValueKind != JsonValueKind.Number) continue;
                string admin1 = r.TryGetProperty("admin1", out var a1) && a1.ValueKind == JsonValueKind.String ? a1.GetString() : "";
                string country = r.TryGetProperty("country", out var co) && co.ValueKind == JsonValueKind.String ? co.GetString() : "";
                list.Add(new CityHit(nm.GetString(), admin1, country, la.GetDouble(), lo.GetDouble()));
            }
        }
        catch { }
        return list;
    }
}
