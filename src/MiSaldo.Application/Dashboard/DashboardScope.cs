using System.Globalization;
using MiSaldo.Application.Common;
using MiSaldo.Application.Periods;
using MiSaldo.Domain.Common;
using MiSaldo.Domain.Periods;
namespace MiSaldo.Application.Dashboard;

/// <summary>
/// What the client asks for. At most one of <see cref="PeriodId"/>,
/// <see cref="Month"/> (<c>yyyy-MM</c>) and <see cref="Year"/>; none means the
/// period that contains today (R5.1).
/// <see cref="CategoryId"/> filters the expenses and combines with any scope (R5.3).
/// </summary>
public sealed record DashboardQuery(Guid? PeriodId = null, string? Month = null, int? Year = null, Guid? CategoryId = null);

/// <summary>A resolved scope: its dates, its carry-over and, for a period scope, the period.</summary>
internal sealed record ResolvedScope(DashboardScopeDto Scope, DateRange Range, decimal CarryOver, PeriodDto? Period);

/// <summary>Turns a <see cref="DashboardQuery"/> into the dates to compute (R5.1, R5.2, R5.4).</summary>
internal static class DashboardScope
{
    public const string AmbiguousCode = "dashboard.ambiguous_scope";
    public const string InvalidMonthCode = "dashboard.invalid_month";
    public const string InvalidYearCode = "dashboard.invalid_year";

    /// <summary>Checks the shape of the query before anything is read (RNF-SEG-06).</summary>
    public static Error? Validate(DashboardQuery query)
    {
        var scopes = (query.PeriodId is null ? 0 : 1) + (query.Month is null ? 0 : 1) + (query.Year is null ? 0 : 1);
        if (scopes > 1)
        {
            return Error.Validation(AmbiguousCode, "Ask for one scope at a time: periodId, month or year.");
        }

        if (query.Month is not null && ParseMonth(query.Month) is null)
        {
            return Error.Validation(InvalidMonthCode, "The month must look like 2026-01.");
        }

        if (query.Year is { } year && year is < 1 or > 9999)
        {
            return Error.Validation(InvalidYearCode, "The year must be between 1 and 9999.");
        }

        return null;
    }

    /// <summary>The first day of a <c>yyyy-MM</c> month, or null when the text is not one.</summary>
    public static DateOnly? ParseMonth(string month) =>
        month.Length == 7
        && DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
            ? first
            : null;

    /// <summary>A month or a year scope. A period scope is built by the handler, which already has the period.</summary>
    public static ResolvedScope ForCalendar(DashboardQuery query, IReadOnlyList<FinancialPeriod> periods)
    {
        DashboardScopeDto scope;
        DateRange range;
        if (query.Month is not null)
        {
            var first = ParseMonth(query.Month)!.Value;
            range = DateRange.Month(first.Year, first.Month);
            scope = new DashboardScopeDto(
                DashboardScopeKind.Month, range.Start, range.End, null, first.ToString("yyyy-MM", CultureInfo.InvariantCulture), null, query.CategoryId);
        }
        else
        {
            range = DateRange.Year(query.Year!.Value);
            scope = new DashboardScopeDto(DashboardScopeKind.Year, range.Start, range.End, null, null, query.Year, query.CategoryId);
        }

        return new ResolvedScope(scope, range, CarryOverFor(range, periods), null);
    }

    /// <summary>
    /// The opening balance of the first period that starts inside the range;
    /// zero when no period starts there (design G3).
    /// </summary>
    public static decimal CarryOverFor(DateRange range, IReadOnlyList<FinancialPeriod> periods)
    {
        var first = periods
            .Where(p => range.Contains(p.StartDate))
            .OrderBy(p => p.StartDate)
            .FirstOrDefault();
        return first is null ? 0m : PeriodHandlers.OpeningBalance(first, periods);
    }
}
