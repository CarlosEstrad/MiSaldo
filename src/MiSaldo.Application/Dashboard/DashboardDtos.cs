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
/// only the one of <see cref="Kind"/> is set. <see cref="CategoryId"/> is the
/// category filter, when there is one.
/// </summary>
public sealed record DashboardScopeDto(
    DashboardScopeKind Kind,
    DateOnly StartDate,
    DateOnly EndDate,
    Guid? PeriodId,
    string? Month,
    int? Year,
    Guid? CategoryId = null);

/// <summary>
/// The dashboard: every figure comes from the financial engine, never from a
/// calculation in the API (RNF-MAN-02, R13.3). Amounts are decimal strings;
/// free money is shown as it is, negative included (RF-DSH-09, RN-F09).
/// <see cref="Period"/> is set only when the scope is a period. With a
/// category filter, the expense figures cover that category only, and the
/// figures that mix income and expenses (<see cref="CashOnHand"/>,
/// <see cref="FreeMoney"/>, <see cref="FreeMoneyIsNegative"/>,
/// <see cref="BudgetConsumption"/>) are null, because one category against all
/// the income would mislead (R5.3). The property names are the stable keys the
/// client uses for its help texts (R6.1).
/// <para>
/// <see cref="HasData"/> tells whether the scope has anything to show (R6.2).
/// <see cref="BudgetConsumptionHasData"/> is false when there is neither
/// received income nor carry-over, so the 0 is "no data", not "0 % spent"
/// (R4.2); <see cref="BudgetAlert"/> is true from 80 % (R4.3, D-09). Both are
/// null with a category filter, like the consumption itself.
/// </para>
/// </summary>
public sealed record DashboardDto(
    DashboardScopeDto Scope,
    PeriodDto? Period,
    string Currency,
    bool HasData,
    string ReceivedIncome,
    string PaidExpense,
    string OutstandingObligations,
    string CarryOver,
    string? CashOnHand,
    string Reserved,
    string? FreeMoney,
    bool? FreeMoneyIsNegative,
    decimal? BudgetConsumption,
    bool? BudgetConsumptionHasData,
    bool? BudgetAlert,
    CategoryBreakdownDto ByCategory,
    AnnualDto Annual);

/// <summary>
/// Paid expense and outstanding obligation of one category in the scope, and
/// its share of the paid expense (0.25 = 25 %). An archived category still
/// shows its movements (R2.2). <see cref="Name"/> is null only if the category
/// no longer exists.
/// </summary>
public sealed record CategoryTotalsDto(
    Guid CategoryId,
    string? Name,
    bool IsArchived,
    string PaidExpense,
    string OutstandingObligations,
    decimal Share);

/// <summary>
/// The categories with movements in the scope, the ones that spent most first
/// (RF-DSH-05). Their paid expense adds up to the scope's paid expense (R2.3);
/// savings never appear here (R2.4).
/// </summary>
public sealed record CategoryBreakdownDto(bool HasData, IReadOnlyList<CategoryTotalsDto> Items);

/// <summary>Received income and paid expense of one month of the year (R3).</summary>
public sealed record MonthTotalsDto(int Month, string ReceivedIncome, string PaidExpense);

/// <summary>
/// The calendar year of the scope (design G4): received income and paid expense
/// of the whole year and of each of its 12 months, from the engine, without
/// carry-over (RN-F13). The months always add up to the year (R3.3).
/// <see cref="HasData"/> is false when nothing was received or paid in the year (R6.2).
/// </summary>
public sealed record AnnualDto(int Year, bool HasData, string ReceivedIncome, string PaidExpense, IReadOnlyList<MonthTotalsDto> Months);
