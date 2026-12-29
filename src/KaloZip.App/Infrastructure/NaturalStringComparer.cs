namespace KaloZip.App.Infrastructure;

/// <summary>Case-insensitive "natural" ordering so "file2" sorts before "file10".</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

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

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            var cx = x[i];
            var cy = y[j];

            if (char.IsDigit(cx) && char.IsDigit(cy))
            {
                // Skip leading zeros, then compare digit runs by length and value.
                var startX = i;
                var startY = j;
                while (i < x.Length && x[i] == '0')
                {
                    i++;
                }

                while (j < y.Length && y[j] == '0')
                {
                    j++;
                }

                var digitStartX = i;
                var digitStartY = j;
                while (i < x.Length && char.IsDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && char.IsDigit(y[j]))
                {
                    j++;
                }

                var lengthX = i - digitStartX;
                var lengthY = j - digitStartY;
                if (lengthX != lengthY)
                {
                    return lengthX.CompareTo(lengthY);
                }

                for (var k = 0; k < lengthX; k++)
                {
                    var diff = x[digitStartX + k].CompareTo(y[digitStartY + k]);
                    if (diff != 0)
                    {
                        return diff;
                    }
                }

                // Same numeric value: a run with fewer leading zeros comes first.
                var zerosX = digitStartX - startX;
                var zerosY = digitStartY - startY;
                if (zerosX != zerosY)
                {
                    return zerosX.CompareTo(zerosY);
                }

                continue;
            }

            var lowerX = char.ToUpperInvariant(cx);
            var lowerY = char.ToUpperInvariant(cy);
            if (lowerX != lowerY)
            {
                return lowerX.CompareTo(lowerY);
            }

            i++;
            j++;
        }

        var remaining = (x.Length - i).CompareTo(y.Length - j);
        return remaining != 0 ? remaining : string.CompareOrdinal(x, y);
    }
}
