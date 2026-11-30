using MiSaldo.Domain.Common;

namespace MiSaldo.Domain.Periods;

/// <summary>
/// A financial period with a fixed type and date range. Once created, its type
/// and dates never change in response to later configuration changes
/// (RF-PRD-04, RN-P06). Indicators are computed elsewhere; this entity only
/// owns the period's identity, range, status and closure.
/// </summary>
public sealed class FinancialPeriod
{
    public FinancialPeriod(
        Guid id,
        PeriodType type,
        DateOnly startDate,
        DateOnly endDate,
        bool carryOverEnabled)
    {
        if (endDate < startDate)
        {
            throw new InvalidPeriodRangeException(startDate, endDate);
        }

        Id = id;
        Type = type;
        StartDate = startDate;
        EndDate = endDate;
        CarryOverEnabled = carryOverEnabled;
    }

    public Guid Id { get; }

    public PeriodType Type { get; }

    public DateOnly StartDate { get; }

    public DateOnly EndDate { get; }

    /// <summary>Whether a positive final balance carries over to the next period.</summary>
    public bool CarryOverEnabled { get; }

    public bool IsClosed { get; private set; }

    /// <summary>The period's dates as a range, for the financial engine. Not stored: derived from the dates.</summary>
    public DateRange Range => new(StartDate, EndDate);

    /// <summary>True when the given date falls within the period, inclusive.</summary>
    public bool Contains(DateOnly date) => Range.Contains(date);

    /// <summary>
    /// The period's status relative to <paramref name="today"/> (RF-PRD-05, D-02).
    /// A closed period is always <see cref="PeriodStatus.Closed"/>.
    /// </summary>
    public PeriodStatus StatusOn(DateOnly today)
    {
        if (IsClosed)
        {
            return PeriodStatus.Closed;
        }

        if (today < StartDate)
        {
            return PeriodStatus.Planned;
        }

        if (today > EndDate)
        {
            return PeriodStatus.Overdue;
        }

        return PeriodStatus.Active;
    }

    /// <summary>The final balance recorded when the period was closed; null while open (RN-P04).</summary>
    public decimal? ClosingBalance { get; private set; }

    /// <summary>The amount this period passed to the next one when it was closed; null while open (RN-P05).</summary>
    public decimal? CarriedOver { get; private set; }

    /// <summary>Marks the period as closed; its figures become final (RF-PRD-06, RN-P04).</summary>
    public void Close() => IsClosed = true;

    /// <summary>
    /// Closes the period with its final balance and records what carries over
    /// to the next period: the balance when positive and carry-over is enabled,
    /// zero otherwise (RF-PRD-06, RN-P04, RN-P05). Returns the carried amount.
    /// </summary>
    public Money Close(Money finalBalance)
    {
        if (IsClosed)
        {
            throw new InvalidOperationException("The period is already closed.");
        }

        var carried = CarryOverFor(finalBalance);
        ClosingBalance = finalBalance.Amount;
        CarriedOver = carried.Amount;
        IsClosed = true;
        return carried;
    }

    /// <summary>
    /// The amount that carries over to the next period given this period's final
    /// balance. Only a positive balance carries over, and only when carry-over
    /// is enabled; otherwise the carry-over is zero (RF-PRD-06, RN-P05, D-03).
    /// </summary>
    public Money CarryOverFor(Money finalBalance)
    {
        if (CarryOverEnabled && finalBalance.IsPositive)
        {
            return finalBalance;
        }

        return Money.Zero(finalBalance.Currency);
    }
}
