using System.Globalization;

namespace Shrike.Core.Settings;

/// <summary>
/// The user's own annotation colours, newest first, stored as one comma-separated string of <c>#RRGGBB</c>
/// values. A string rather than a list keeps <see cref="AppSettings"/> a value-equal record.
/// </summary>
public static class CustomColorPalette
{
    public const int MaxColors = 12;

    public static IReadOnlyList<string> Parse(string? stored) =>
        string.IsNullOrWhiteSpace(stored)
            ? []
            : stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Normalise)
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxColors)
                .ToList();

    /// <summary>Put <paramref name="hex"/> at the front (moving it if already present), dropping the oldest past the cap.</summary>
    public static string Add(string? stored, string hex)
    {
        if (Normalise(hex) is not { } colour) return Format(Parse(stored));
        var rest = Parse(stored).Where(c => !string.Equals(c, colour, StringComparison.OrdinalIgnoreCase));
        return Format(new[] { colour }.Concat(rest).Take(MaxColors));
    }

    public static string Remove(string? stored, string hex) =>
        Format(Parse(stored).Where(c => !string.Equals(c, Normalise(hex), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Accepts <c>#RGB</c>, <c>#RRGGBB</c> or <c>#AARRGGBB</c>, with or without the <c>#</c>;
    /// returns opaque <c>#RRGGBB</c> in upper case, or null if it isn't a colour.</summary>
    public static string? Normalise(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var digits = hex.Trim().TrimStart('#');
        if (digits.Length == 3) digits = string.Concat(digits.Select(c => $"{c}{c}"));
        if (digits.Length == 8) digits = digits[2..];   // annotations are opaque; drop any alpha
        if (digits.Length != 6 || !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            return null;
        return "#" + digits.ToUpperInvariant();
    }

    private static string Format(IEnumerable<string> colours) => string.Join(",", colours);
}
