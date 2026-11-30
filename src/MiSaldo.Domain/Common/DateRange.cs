namespace MiSaldo.Domain.Common;

/// <summary>
/// An inclusive range of calendar dates. The financial engine computes the
/// indicators of any range: a period, a month or a year (RN-F13, RF-DSH-07).
/// The end can never precede the start (RNF-DAT-05).
/// </summary>
public readonly record struct DateRange
{
    public DateRange(DateOnly start, DateOnly end)
    {
        if (end < start)
        {
            throw new InvalidPeriodRangeException(start, end);
        }

        Start = start;
        End = end;
    }

    public DateOnly Start { get; }

    public DateOnly End { get; }

    /// <summary>True when the date falls within the range, both ends included.</summary>
    public bool Contains(DateOnly date) => date >= Start && date <= End;

    /// <summary>From the first to the last day of the month.</summary>
    public static DateRange Month(int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        return new DateRange(first, first.AddMonths(1).AddDays(-1));
    }

    /// <summary>From January 1 to December 31.</summary>
    public static DateRange Year(int year) => new(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));

    public override string ToString() => $"{Start:yyyy-MM-dd}..{End:yyyy-MM-dd}";
}
