namespace Axentra.Core;

public static class Months
{
    /// <summary>Los días que se enseñan de un mes: semanas enteras, con los que hagan falta del anterior y del siguiente.</summary>
    public static IReadOnlyList<DateTime> Days(DateTime month, DayOfWeek first)
    {
        var start = new DateTime(month.Year, month.Month, 1);
        var before = ((int)start.DayOfWeek - (int)first + 7) % 7;
        var weeks = (before + DateTime.DaysInMonth(month.Year, month.Month) + 6) / 7;
        return [.. Enumerable.Range(0, weeks * 7).Select(i => start.AddDays(i - before))];
    }
}
