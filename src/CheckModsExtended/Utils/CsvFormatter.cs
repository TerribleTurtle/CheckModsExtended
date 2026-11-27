namespace CheckModsExtended.Utils;

/// <summary>
/// Provides RFC 4180 CSV escaping helpers.
/// </summary>
public static class CsvFormatter
{
    /// <summary>
    /// Escapes a CSV field according to RFC 4180.
    /// </summary>
    /// <param name="value">The raw string value.</param>
    /// <returns>A CSV-safe representation.</returns>
    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }
}
