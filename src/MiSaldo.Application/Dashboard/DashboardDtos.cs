using MiSaldo.Application.Periods;
namespace MiSaldo.Application.Dashboard;

/// <summary>What the dashboard covers: the current or a given period, a month or a year (R5.1).</summary>
public enum DashboardScopeKind
{
    Period,
    Month,
    Year,
}

/// <summary>
/// The scope and the dates actually used (R5.5). <see cref="PeriodId"/>,
/// <see cref="Month"/> and <see cref="Year"/> say which scope was asked for;
/// only the one of <see cref="Kind"/> is set.
/// </summary>
public sealed record DashboardScopeDto(
    DashboardScopeKind Kind,
    DateOnly StartDate,
    DateOnly EndDate,
    Guid? PeriodId,
    string? Month,
    int? Year);

/// <summary>
/// The dashboard: every figure comes from the financial engine, never from a
/// calculation in the API (RNF-MAN-02, R13.3). Amounts are decimal strings;
/// free money is shown as it is, negative included (RF-DSH-09, RN-F09).
/// <see cref="Period"/> is set only when the scope is a period. The property
/// names are the stable keys the client uses for its help texts (R6.1).
/// </summary>
public sealed record DashboardDto(
    DashboardScopeDto Scope,
    PeriodDto? Period,
    string Currency,
    string ReceivedIncome,
    string PaidExpense,
    string OutstandingObligations,
    string CarryOver,
    string CashOnHand,
    string Reserved,
    string FreeMoney,
    bool FreeMoneyIsNegative,
    decimal BudgetConsumption,
    AnnualDto Annual);

/// <summary>Received income and paid expense of one month of the year (R3).</summary>
public sealed record MonthTotalsDto(int Month, string ReceivedIncome, string PaidExpense);

/// <summary>
/// The calendar year of the scope (design G4): received income and paid expense
/// of the whole year and of each of its 12 months, from the engine, without
/// carry-over (RN-F13). The months always add up to the year (R3.3).
/// </summary>
public sealed record AnnualDto(int Year, string ReceivedIncome, string PaidExpense, IReadOnlyList<MonthTotalsDto> Months);
