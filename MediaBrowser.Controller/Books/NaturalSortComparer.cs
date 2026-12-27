using System;
using System.Collections.Generic;
using System.Globalization;

namespace MediaBrowser.Controller.Books;

/// <summary>
/// Compares strings and numeric tokens naturally so <c>page2.jpg</c> sorts before <c>page10.jpg</c>,
/// <c>Vol 2</c> sorts before <c>Vol 10</c>, and decimal chapters like <c>12.5</c> sort between <c>12</c> and <c>13</c>.
/// </summary>
public sealed class NaturalSortComparer : IComparer<string?>
{
    /// <summary>
    /// Shared singleton instance.
    /// </summary>
    public static readonly NaturalSortComparer Instance = new();

    /// <inheritdoc />
    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var ix = 0;
        var iy = 0;

        while (ix < x.Length && iy < y.Length)
        {
            var cx = x[ix];
            var cy = y[iy];

            if (char.IsAsciiDigit(cx) && char.IsAsciiDigit(cy))
            {
                var startX = ix;
                var startY = iy;

                while (ix < x.Length && (char.IsAsciiDigit(x[ix]) || (x[ix] == '.' && ix + 1 < x.Length && char.IsAsciiDigit(x[ix + 1]))))
                {
                    ix++;
                }

                while (iy < y.Length && (char.IsAsciiDigit(y[iy]) || (y[iy] == '.' && iy + 1 < y.Length && char.IsAsciiDigit(y[iy + 1]))))
                {
                    iy++;
                }

                var spanX = x.AsSpan(startX, ix - startX);
                var spanY = y.AsSpan(startY, iy - startY);

                if (decimal.TryParse(spanX, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var numX)
                    && decimal.TryParse(spanY, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var numY))
                {
                    var numCmp = numX.CompareTo(numY);
                    if (numCmp != 0)
                    {
                        return numCmp;
                    }

                    // Tie-break identical numeric values by shorter token length (e.g., "1" before "01")
                    var lenCmp = spanX.Length.CompareTo(spanY.Length);
                    if (lenCmp != 0)
                    {
                        return lenCmp;
                    }

                    continue;
                }
            }

            var charCmp = char.ToUpperInvariant(cx).CompareTo(char.ToUpperInvariant(cy));
            if (charCmp != 0)
            {
                return charCmp;
            }

            ix++;
            iy++;
        }

        return x.Length.CompareTo(y.Length);
    }
}
