using MiSaldo.Application.Abstractions;
using MiSaldo.Application.Categories;
using MiSaldo.Application.Common;
using MiSaldo.Application.Movements;
using MiSaldo.Application.Periods;
using MiSaldo.Domain.Common;
using MiSaldo.Domain.Engine;
using MiSaldo.Domain.Expenses;
using MiSaldo.Domain.Incomes;
namespace MiSaldo.Application.Dashboard;

/// <summary>
/// Builds the dashboard of a scope: the period containing today, a given
/// period, a month or a year (R5). Everything comes from
/// <see cref="FinancialEngine"/> (RNF-MAN-02). The movements are read once per
/// request (design G8).
/// </summary>
public sealed class GetDashboardHandler
{
    /// <summary>The share of the money spent from which the client warns (D-09: 80 %).</summary>
    public const decimal BudgetAlertThreshold = 0.80m;

    private readonly PeriodHandlers _periods;
    private readonly IIncomeRepository _incomes;
    private readonly IExpenseRepository _expenses;
    private readonly IPeriodRepository _periodRepository;
    private readonly ICategoryRepository _categories;
    private readonly IUserRepository _users;
    private readonly ICurrentUserAccessor _currentUser;

    public GetDashboardHandler(
        PeriodHandlers periods,
        IIncomeRepository incomes,
        IExpenseRepository expenses,
        IPeriodRepository periodRepository,
        ICategoryRepository categories,
        IUserRepository users,
        ICurrentUserAccessor currentUser)
    {
        _periods = periods;
        _incomes = incomes;
        _expenses = expenses;
        _periodRepository = periodRepository;
        _categories = categories;
        _users = users;
        _currentUser = currentUser;
    }

    public async Task<Result<DashboardDto>> HandleAsync(DashboardQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await CurrentSettings.LoadAsync(_currentUser, _users, cancellationToken) is not { } settings)
        {
            return Result.Failure<DashboardDto>(CurrentUserErrors.NoUser);
        }

        if (DashboardScope.Validate(query) is { } invalid)
        {
            return Result.Failure<DashboardDto>(invalid);
        }

        // Another user's category is simply not found (RNF-SEG-05).
        if (query.CategoryId is { } categoryId && await _categories.GetByIdAsync(categoryId, cancellationToken) is null)
        {
            return Result.Failure<DashboardDto>(Error.NotFound(CategoryHandlers.NotFoundCode, "The category was not found."));
        }

        var periods = await _periodRepository.ListAsync(cancellationToken);
        ResolvedScope resolved;
        if (query.Month is not null || query.Year is not null)
        {
            resolved = DashboardScope.ForCalendar(query, periods);
        }
        else
        {
            // Without a scope, the period of today; a day without a period is a 404, never a new period (CP-20).
            var periodResult = query.PeriodId is { } id
                ? await _periods.GetAsync(id, cancellationToken)
                : await _periods.GetForDateAsync(null, cancellationToken);
            if (periodResult.IsFailure)
            {
                return Result.Failure<DashboardDto>(periodResult.Error!);
            }

            var dto = periodResult.Value;
            var period = periods.Single(p => p.Id == dto.Id);
            resolved = new ResolvedScope(
                new DashboardScopeDto(DashboardScopeKind.Period, period.StartDate, period.EndDate, period.Id, null, null, query.CategoryId),
                period.Range,
                PeriodHandlers.OpeningBalance(period, periods),
                dto);
        }

        var currency = settings.PrimaryCurrency;

        // One read covers the scope and its calendar year; the engine filters by date (design G8).
        var year = YearOf(resolved);
        var yearRange = DateRange.Year(year);
        var load = new DateRange(Min(resolved.Range.Start, yearRange.Start), Max(resolved.Range.End, yearRange.End));
        var incomes = await _incomes.ListForRangeAsync(load.Start, load.End, cancellationToken);
        var expenses = await _expenses.ListForRangeAsync(load.Start, load.End, cancellationToken);
        if (query.CategoryId is { } filter)
        {
            // The filter limits the expense figures; income stays whole (design G7).
            expenses = expenses.Where(e => e.CategoryId == filter).ToList();
        }

        var filtered = query.CategoryId is not null;

        var indicators = FinancialEngine.Compute(new EngineInput
        {
            Range = resolved.Range,
            Currency = currency,
            CarryOver = new Money(resolved.CarryOver, currency),
            Incomes = incomes,
            Expenses = expenses,
        });

        // A ratio, rounded as the client shows it, so the alert matches the number on screen.
        var consumption = Ratio(indicators.BudgetConsumption);
        var consumptionHasData = !(indicators.ReceivedIncome + indicators.CarryOver).IsZero;
        var hasData = !indicators.ReceivedIncome.IsZero || !indicators.PaidExpense.IsZero
            || !indicators.OutstandingObligations.IsZero || !indicators.CarryOver.IsZero;

        return Result.Success(new DashboardDto(
            resolved.Scope,
            resolved.Period,
            currency.Code,
            hasData,
            MoneyText.Format(indicators.ReceivedIncome),
            MoneyText.Format(indicators.PaidExpense),
            MoneyText.Format(indicators.OutstandingObligations),
            MoneyText.Format(indicators.CarryOver),
            filtered ? null : MoneyText.Format(indicators.CashOnHand),
            MoneyText.Format(indicators.Reserved),
            filtered ? null : MoneyText.Format(indicators.FreeMoney),
            filtered ? null : indicators.FreeMoney.IsNegative,
            filtered ? null : consumption,
            filtered ? null : consumptionHasData,
            filtered ? null : consumptionHasData && consumption >= BudgetAlertThreshold,
            await ByCategoryAsync(resolved.Range, currency, expenses, indicators.PaidExpense, cancellationToken),
            Annual(year, currency, incomes, expenses)));
    }

    /// <summary>
    /// One engine run per category over the scope's dates (design G6). A
    /// category shows up when something was paid or is still owed in the scope.
    /// </summary>
    private async Task<CategoryBreakdownDto> ByCategoryAsync(
        DateRange range, Currency currency, IReadOnlyList<Expense> expenses, Money totalPaid, CancellationToken cancellationToken)
    {
        var names = (await _categories.ListAsync(cancellationToken)).ToDictionary(c => c.Id);
        var items = expenses
            .GroupBy(e => e.CategoryId)
            .Select(group =>
            {
                var totals = FinancialEngine.Compute(new EngineInput { Range = range, Currency = currency, Expenses = group.ToList() });
                names.TryGetValue(group.Key, out var category);
                return (Category: category, Id: group.Key, totals.PaidExpense, totals.OutstandingObligations);
            })
            .Where(c => !c.PaidExpense.IsZero || !c.OutstandingObligations.IsZero)
            .OrderByDescending(c => c.PaidExpense.Amount)
            .ThenByDescending(c => c.OutstandingObligations.Amount)
            .ThenBy(c => c.Category?.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new CategoryTotalsDto(
                c.Id,
                c.Category?.Name,
                c.Category?.IsArchived ?? false,
                MoneyText.Format(c.PaidExpense),
                MoneyText.Format(c.OutstandingObligations),
                totalPaid.IsZero ? 0m : Ratio(c.PaidExpense.Amount / totalPaid.Amount)))
            .ToList();
        return new CategoryBreakdownDto(items.Count > 0, items);
    }

    // A ratio, not money: four decimals are enough to show a percentage with two.
    private static decimal Ratio(decimal value) => Math.Round(value, 4, MidpointRounding.ToEven);

    /// <summary>
    /// The year asked for, the year of the month, or the year the period starts
    /// in (design G4).
    /// </summary>
    private static int YearOf(ResolvedScope resolved) => resolved.Scope.Year ?? resolved.Range.Start.Year;

    /// <summary>
    /// The year and its 12 months, each computed by the engine over its own dates
    /// (design G5), so a movement counts once, in the month of its date (RN-M02,
    /// RN-M03). Flows only: no carry-over (RN-F13).
    /// </summary>
    private static AnnualDto Annual(
        int year, Currency currency, IReadOnlyList<IncomeTransaction> incomes, IReadOnlyList<Expense> expenses)
    {
        PeriodIndicators Over(DateRange range) => FinancialEngine.Compute(new EngineInput
        {
            Range = range,
            Currency = currency,
            Incomes = incomes,
            Expenses = expenses,
        });

        var whole = Over(DateRange.Year(year));
        var months = Enumerable.Range(1, 12)
            .Select(month =>
            {
                var totals = Over(DateRange.Month(year, month));
                return new MonthTotalsDto(month, MoneyText.Format(totals.ReceivedIncome), MoneyText.Format(totals.PaidExpense));
            })
            .ToList();

        var hasData = !whole.ReceivedIncome.IsZero || !whole.PaidExpense.IsZero;
        return new AnnualDto(year, hasData, MoneyText.Format(whole.ReceivedIncome), MoneyText.Format(whole.PaidExpense), months);
    }

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
}
