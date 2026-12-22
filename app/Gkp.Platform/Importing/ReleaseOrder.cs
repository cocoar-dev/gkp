using System.Text.RegularExpressions;

namespace Gkp.Platform.Importing;

/// <summary>Orders the releases of a source by the numbers in their names: <c>2026-01-31.10</c> is after <c>2026-01-31.9</c>.</summary>
internal static partial class ReleaseOrder
{
    public static int Compare(string a, string b)
    {
        var (left, right) = (Parts().Matches(a), Parts().Matches(b));
        foreach (var (x, y) in left.Zip(right, (x, y) => (x.Value, y.Value)))
        {
            var order = char.IsAsciiDigit(x[0]) && char.IsAsciiDigit(y[0])
                ? System.Numerics.BigInteger.Parse(x).CompareTo(System.Numerics.BigInteger.Parse(y))
                : string.CompareOrdinal(x, y);
            if (order != 0)
            {
                return order;
            }
        }

        return left.Count.CompareTo(right.Count);
    }

    [GeneratedRegex("[0-9]+|[^0-9]+")]
    private static partial Regex Parts();
}
