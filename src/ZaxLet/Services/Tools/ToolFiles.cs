using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using WinPdf = Windows.Data.Pdf;

namespace ZaxLet;

/// <summary>
/// File operations for the Tools window. Every result is a new file next to the source (never overwrites).
/// Runs on a background thread; error messages are Indonesian keys for <see cref="L"/>.
/// </summary>
public static partial class ToolFiles
{
    static ToolFiles() => PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;

    static Exception Bad(string message) => new FormatException(message);

    /// <summary>First free "name.ext", "name (2).ext", ... in a folder.</summary>
    public static string Free(string dir, string stem, string ext)
    {
        var p = Path.Combine(dir, stem + ext);
        for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(dir, $"{stem} ({i}){ext}");
        return p;
    }

    static string Beside(string src, string suffix, string ext = null) =>
        Free(Path.GetDirectoryName(Path.GetFullPath(src)), Path.GetFileNameWithoutExtension(src) + suffix, ext ?? Path.GetExtension(src));
}
