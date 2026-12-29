using System;
using System.Globalization;

namespace RecipeHub.Api.Services;

public readonly record struct PlanningPeriod(DateTime Start, DateTime End)
{
    public int Days => (End - Start).Days + 1;
    public string First => Iso(Start);
    public string Last => Iso(End);
    public static string Iso(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public bool Contains(string date) => string.CompareOrdinal(date, First) >= 0 && string.CompareOrdinal(date, Last) <= 0;
    public bool Valid => Start.Year >= 1000 && End.Year <= 9998 && Start == Start.Date &&
        End == End.Date && Days is >= 1 and <= 14;
    public static bool Parse(string start, string end, out PlanningPeriod period)
    {
        period = default;
        if (!TryDate(start, out var first) || first.Year > 9998) return false;
        var last = first.AddDays(6);
        if (end != null && !TryDate(end, out last)) return false;
        period = new(first, last);
        return period.Valid;
    }
    private static bool TryDate(string value, out DateTime date) => DateTime.TryParseExact(value,
        "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
