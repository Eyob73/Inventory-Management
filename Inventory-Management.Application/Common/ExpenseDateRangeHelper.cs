namespace Inventory_Management.Application.Common;

public static class ExpenseDateRangeHelper
{
    public static (DateTime? StartUtc, DateTime? EndUtc) ResolveRange(
        string? dateRange,
        DateTime? startDate = null,
        DateTime? endDate = null,
        DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var today = new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc);
        var normalized = (dateRange ?? string.Empty).Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");

        DateTime? start = null;
        DateTime? end = null;

        switch (normalized)
        {
            case "today":
                start = today;
                end = EndOfDay(today);
                break;

            case "yesterday":
                start = today.AddDays(-1);
                end = EndOfDay(today.AddDays(-1));
                break;

            case "this_week":
            case "thisweek":
            case "week":
                {
                    var monday = GetStartOfWeekMonday(today);
                    start = monday;
                    end = EndOfDay(monday.AddDays(6));
                    break;
                }

            case "last_week":
            case "lastweek":
                {
                    var lastMonday = GetStartOfWeekMonday(today).AddDays(-7);
                    start = lastMonday;
                    end = EndOfDay(lastMonday.AddDays(6));
                    break;
                }

            case "this_month":
            case "thismonth":
            case "month":
                {
                    var first = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                    start = first;
                    end = EndOfDay(first.AddMonths(1).AddDays(-1));
                    break;
                }

            case "last_month":
            case "lastmonth":
                {
                    var first = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);
                    start = first;
                    end = EndOfDay(first.AddMonths(1).AddDays(-1));
                    break;
                }

            case "this_year":
            case "thisyear":
            case "year":
                {
                    start = new DateTime(today.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                    end = EndOfDay(new DateTime(today.Year, 12, 31, 0, 0, 0, DateTimeKind.Utc));
                    break;
                }

            case "last_year":
            case "lastyear":
                {
                    start = new DateTime(today.Year - 1, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                    end = EndOfDay(new DateTime(today.Year - 1, 12, 31, 0, 0, 0, DateTimeKind.Utc));
                    break;
                }

            case "custom":
            case "all":
            case "all_time":
            case "alltime":
            case "":
            default:
                break;
        }

        if (startDate.HasValue && (normalized is "custom" or "" or "all" or "all_time" or "alltime" || !start.HasValue))
            start = StartOfDay(startDate.Value);
        if (endDate.HasValue && (normalized is "custom" or "" or "all" or "all_time" or "alltime" || !end.HasValue))
            end = EndOfDay(endDate.Value);

        if (start.HasValue && end.HasValue && end.Value < start.Value)
            throw new ArgumentException("End date cannot be earlier than start date.");

        return (start, end);
    }

    public static (DateTime PreviousStartUtc, DateTime PreviousEndUtc) GetPreviousPeriod(DateTime startUtc, DateTime endUtc)
    {
        var days = Math.Max(1, (endUtc.Date - startUtc.Date).Days + 1);
        var prevEnd = EndOfDay(startUtc.Date.AddDays(-1));
        var prevStart = StartOfDay(prevEnd.Date.AddDays(-(days - 1)));
        return (prevStart, prevEnd);
    }

    public static DateTime GetStartOfWeekMonday(DateTime dateUtc)
    {
        int diff = (7 + (int)dateUtc.DayOfWeek - (int)DayOfWeek.Monday) % 7;
        return StartOfDay(dateUtc.AddDays(-diff));
    }

    public static DateTime StartOfDay(DateTime date)
    {
        var utc = date.Kind == DateTimeKind.Local ? date.ToUniversalTime() : date;
        return new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Utc);
    }

    public static DateTime EndOfDay(DateTime date)
    {
        var start = StartOfDay(date);
        return start.AddDays(1).AddTicks(-1);
    }

    public static DateTime AdvanceRecurrenceDate(
        DateTime currentDueDate,
        Domain.Enums.RecurrenceFrequency frequency,
        int intervalCount,
        int? customIntervalDays,
        int anchorDayOfMonth)
    {
        var safeInterval = Math.Max(1, intervalCount);
        var baseDate = StartOfDay(currentDueDate);

        return frequency switch
        {
            Domain.Enums.RecurrenceFrequency.Daily => baseDate.AddDays(safeInterval),
            Domain.Enums.RecurrenceFrequency.Weekly => baseDate.AddDays(7 * safeInterval),
            Domain.Enums.RecurrenceFrequency.Monthly => AddMonthsClamped(baseDate, safeInterval, anchorDayOfMonth),
            Domain.Enums.RecurrenceFrequency.Quarterly => AddMonthsClamped(baseDate, 3 * safeInterval, anchorDayOfMonth),
            Domain.Enums.RecurrenceFrequency.Yearly => AddMonthsClamped(baseDate, 12 * safeInterval, anchorDayOfMonth),
            Domain.Enums.RecurrenceFrequency.Custom => baseDate.AddDays(Math.Max(1, customIntervalDays ?? 1) * safeInterval),
            _ => baseDate.AddMonths(safeInterval)
        };
    }

    private static DateTime AddMonthsClamped(DateTime date, int months, int anchorDay)
    {
        var target = date.AddMonths(months);
        var clampedDay = Math.Min(Math.Max(1, anchorDay), DateTime.DaysInMonth(target.Year, target.Month));
        return new DateTime(target.Year, target.Month, clampedDay, 0, 0, 0, DateTimeKind.Utc);
    }
}

