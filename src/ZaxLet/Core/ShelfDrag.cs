using System;
using System.Collections.Generic;
using System.Linq;

namespace ZaxLet;

/// <summary>Pure helper for Shelf multi-file drag-out list building and missing-file filtering.</summary>
public static class ShelfDrag
{
    public static (List<string> Valid, List<string> Missing) BuildDropList(
        IReadOnlyCollection<string> selected,
        string draggedPath,
        Func<string, bool> exists)
    {
        IEnumerable<string> candidates = selected != null && selected.Count > 0 && selected.Contains(draggedPath, StringComparer.OrdinalIgnoreCase)
            ? selected
            : new[] { draggedPath };

        var valid = new List<string>();
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in candidates)
        {
            if (string.IsNullOrWhiteSpace(p) || !seen.Add(p)) continue;
            if (exists(p)) valid.Add(p);
            else missing.Add(p);
        }
        return (valid, missing);
    }
}
