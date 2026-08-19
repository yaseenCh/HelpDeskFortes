using System.Text.RegularExpressions;

namespace SupportDesk.Domain.Services;

/// <summary>Formats and parses human-readable ticket numbers, e.g. SUP-2026-000001.</summary>
public static partial class TicketNumberFormatter
{
    public static string Format(string prefix, int year, long sequence)
        => $"{prefix}-{year}-{sequence:D6}";

    /// <summary>Extracts a ticket number of the form PREFIX-YYYY-NNNNNN from arbitrary text
    /// (typically an email subject containing "[SUP-2026-000421]").</summary>
    public static string? ExtractFromText(string? text, string prefix)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var match = Regex.Match(
            text,
            $@"\b{Regex.Escape(prefix)}-(\d{{4}})-(\d{{4,10}})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(250));
        return match.Success ? match.Value.ToUpperInvariant() : null;
    }
}
