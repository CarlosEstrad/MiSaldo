using MiSaldo.Application.Abstractions;
using MiSaldo.Application.Common;
using MiSaldo.Application.Movements;
using MiSaldo.Application.Periods;
using MiSaldo.Domain.Common;
using MiSaldo.Domain.Engine;
namespace MiSaldo.Application.Dashboard;

/// <summary>
/// Builds the dashboard of a scope: the period containing today, a given
/// period, a month or a year (R5). Everything comes from
/// <see cref="FinancialEngine"/> (RNF-MAN-02). The movements are read once per
/// request (design G8).
/// </summary>
public sealed class GetDashboardHandler
{
    private readonly PeriodHandlers _periods;
    private readonly IIncomeRepository _incomes;
    private readonly IExpenseRepository _expenses;
    private readonly IPeriodRepository _periodRepository;
    private readonly IUserRepository _users;
    private readonly ICurrentUserAccessor _currentUser;

    public GetDashboardHandler(
        PeriodHandlers periods,
        IIncomeRepository incomes,
        IExpenseRepository expenses,
        IPeriodRepository periodRepository,
        IUserRepository users,
        ICurrentUserAccessor currentUser)
    {
        _periods = periods;
        _incomes = incomes;
        _expenses = expenses;
        _periodRepository = periodRepository;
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
                new DashboardScopeDto(DashboardScopeKind.Period, period.StartDate, period.EndDate, period.Id, null, null),
                period.Range,
                PeriodHandlers.OpeningBalance(period, periods),
                dto);
        }

        var currency = settings.PrimaryCurrency;
        var load = resolved.Range;
        var incomes = await _incomes.ListForRangeAsync(load.Start, load.End, cancellationToken);
        var expenses = await _expenses.ListForRangeAsync(load.Start, load.End, cancellationToken);

        var indicators = FinancialEngine.Compute(new EngineInput
        {
            Range = resolved.Range,
            Currency = currency,
            CarryOver = new Money(resolved.CarryOver, currency),
            Incomes = incomes,
            Expenses = expenses,
        });

        return Result.Success(new DashboardDto(
            resolved.Scope,
            resolved.Period,
            currency.Code,
            MoneyText.Format(indicators.ReceivedIncome),
            MoneyText.Format(indicators.PaidExpense),
            MoneyText.Format(indicators.OutstandingObligations),
            MoneyText.Format(indicators.CarryOver),
            MoneyText.Format(indicators.CashOnHand),
            MoneyText.Format(indicators.Reserved),
            MoneyText.Format(indicators.FreeMoney),
            indicators.FreeMoney.IsNegative,
            // A ratio, not money: four decimals are enough to show a percentage with two.
            Math.Round(indicators.BudgetConsumption, 4, MidpointRounding.ToEven)));
    }
}
