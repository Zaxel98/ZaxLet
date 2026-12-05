using System.Collections.Generic;

namespace ZaxLet;

/// <summary>
/// Sample input per tool: shown greyed in the empty boxes and filled in by the "Contoh" button.
/// <c>Opts</c> follows the order of the tool's options; null leaves that option alone.
/// </summary>
static class ToolExamples
{
    public sealed record Sample(string Input = null, string Second = null, string[] Opts = null);

    static Sample Opt(params string[] opts) => new(Opts: opts);

    public static readonly Dictionary<string, Sample> All = new()
    {
        // text in
        ["json"] = new("{\"name\":\"Ada\",\"skills\":[\"C#\",\"SQL\"],\"active\":true}"),
        ["csv-json"] = new("name,score\nAda,36\nBudi,41"),
        ["json-csv"] = new("[{\"name\":\"Ada\",\"score\":36},{\"name\":\"Budi\",\"score\":41}]"),
        ["xml"] = new("<book><title>ZaxLet</title><page>1</page></book>"),
        ["stats"] = new("70 85 90 62 78"),
        ["base64"] = new("Hello ZaxLet"),
        ["url"] = new("coffee & milk"),
        ["hash"] = new("Hello ZaxLet"),
        ["timestamp"] = new("1767225600"),
        ["jwt"] = new("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjMiLCJuYW1lIjoiQWRhIn0.c2ln"),
        ["regex"] = new("Order #1042, order #2043", Opts: new[] { @"#(\d+)" }),
        ["base-number"] = new("255"),
        ["px-rem"] = new("24"),
        ["color"] = new("#3B82F6", Opts: new[] { "#FFFFFF" }),
        ["count"] = new("Saya suka kopi. Pagi ini kopinya enak sekali."),
        ["case"] = new("belajar bahasa pemrograman itu seru", Opts: new[] { "Title" }),
        ["replace"] = new("saya suka kopi", Opts: new[] { "kopi", "teh", null }),
        ["diff"] = new("apel\njeruk\nmangga", "apel\nmelon\nmangga"),
        ["clean"] = new("terlalu    banyak     spasi\n\n\n\ndan baris kosong"),
        ["sort"] = new("mangga\napel\njeruk"),
        ["unique"] = new("apel\njeruk\napel"),
        ["extract"] = new("Info: https://example.com, halo@example.com"),
        ["slug"] = new("Cara Membuat Kopi Susu 101"),
        ["qr"] = new("https://example.com"),
        ["calc"] = new("5 km mi"),
        // options only
        ["date"] = Opt("2026-01-01", "2026-12-31"),
        // files in: options that start empty
        ["img-watermark"] = Opt("© Nama kamu", null),
        ["pdf-take"] = Opt("3,1,5-7"),
        ["pdf-delete"] = Opt("2,4-6"),
        ["video-trim"] = Opt("0:10", "1:30"),
        ["rename"] = Opt("IMG_", "Foto_", "{n}_", null),
    };
}
