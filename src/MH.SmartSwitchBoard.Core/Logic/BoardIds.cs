using System.Globalization;

namespace MH.SmartSwitchBoard.Core;

/// <summary>SB-01, SB-02 ... numbering.</summary>
public static class BoardIds
{
    /// <summary>Format(3,"SB-",2) = "SB-03". Numbers wider than the padding just grow: SB-100.</summary>
    public static string Format(int number, string prefix = "SB-", int digits = 2) =>
        prefix + number.ToString("D" + Math.Max(1, digits), CultureInfo.InvariantCulture);

    /// <summary>"SB-07" -> 7. Case-insensitive; anything that is not prefix + digits is rejected.</summary>
    public static bool TryParse(string? id, string prefix, out int number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(id)) return false;
        var t = id.Trim();
        if (!t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var digits = t.Substring(prefix.Length);
        return digits.Length > 0
               && digits.All(char.IsDigit)
               && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out number)
               && number > 0;
    }

    /// <summary>
    /// Next free ID = highest existing number + 1, so numbering simply continues
    /// (SB-01, SB-02, SB-05 -> SB-06). Empty / unparsable IDs are ignored.
    /// </summary>
    public static string Next(IEnumerable<string?> existing, string prefix = "SB-", int digits = 2)
    {
        int max = 0;
        foreach (var id in existing)
            if (TryParse(id, prefix, out int n) && n > max) max = n;
        return Format(max + 1, prefix, digits);
    }

    /// <summary>IDs used by more than one board (e.g. after copy/paste), compared case-insensitively.</summary>
    public static IReadOnlyList<string> Duplicates(IEnumerable<string?> ids) =>
        ids.Where(i => !string.IsNullOrWhiteSpace(i))
           .Select(i => i!.Trim())
           .GroupBy(i => i, StringComparer.OrdinalIgnoreCase)
           .Where(g => g.Count() > 1)
           .Select(g => g.Key)
           .ToList();

    /// <summary>Sort key so SB-2 comes before SB-10 (natural order).</summary>
    public static int NaturalCompare(string? a, string? b)
    {
        var ka = Key(a);
        var kb = Key(b);
        int c = ka.number.CompareTo(kb.number);
        return c != 0 ? c : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

        static (int number, string text) Key(string? s)
        {
            if (string.IsNullOrEmpty(s)) return (int.MaxValue, "");
            int i = s.Length;
            while (i > 0 && char.IsDigit(s[i - 1])) i--;
            return int.TryParse(s.AsSpan(i), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                ? (n, s) : (int.MaxValue, s);
        }
    }
}
