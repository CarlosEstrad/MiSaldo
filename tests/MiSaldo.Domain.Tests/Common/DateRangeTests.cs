using MiSaldo.Domain.Common;
using MiSaldo.Domain.Engine;
using MiSaldo.Domain.Expenses;
using MiSaldo.Domain.Incomes;
using MiSaldo.Domain.Periods;
using Xunit;
namespace MiSaldo.Domain.Tests.Common;

/// <summary>Spec 06, task 1: the inclusive date range the engine computes over.</summary>
public class DateRangeTests
{
    private static readonly Currency Cop = Currency.Cop;

    [Fact]
    public void Both_ends_are_included()
    {
        var range = new DateRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));

        Assert.True(range.Contains(new DateOnly(2026, 1, 1)));
        Assert.True(range.Contains(new DateOnly(2026, 1, 31)));
        Assert.False(range.Contains(new DateOnly(2025, 12, 31)));
        Assert.False(range.Contains(new DateOnly(2026, 2, 1)));
    }

    [Fact]
    public void A_single_day_range_is_valid()
    {
        var day = new DateOnly(2026, 3, 10);
        Assert.True(new DateRange(day, day).Contains(day));
    }

    [Fact]
    public void The_end_cannot_precede_the_start()
    {
        Assert.Throws<InvalidPeriodRangeException>(() => new DateRange(new DateOnly(2026, 1, 2), new DateOnly(2026, 1, 1)));
    }

    [Theory]
    [InlineData(2026, 1, 31)]
    [InlineData(2026, 2, 28)]
    [InlineData(2028, 2, 29)]
    [InlineData(2026, 4, 30)]
    [InlineData(2026, 12, 31)]
    public void A_month_runs_from_the_first_to_its_last_day(int year, int month, int lastDay)
    {
        var range = DateRange.Month(year, month);
        Assert.Equal(new DateOnly(year, month, 1), range.Start);
        Assert.Equal(new DateOnly(year, month, lastDay), range.End);
    }

    [Fact]
    public void A_year_runs_from_january_first_to_december_thirty_first()
    {
        var range = DateRange.Year(2028);
        Assert.Equal(new DateOnly(2028, 1, 1), range.Start);
        Assert.Equal(new DateOnly(2028, 12, 31), range.End);
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    public void An_invalid_month_is_rejected(int year, int month)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DateRange.Month(year, month));
    }

    [Fact]
    public void A_period_exposes_its_dates_as_a_range()
    {
        var period = new FinancialPeriod(Guid.NewGuid(), PeriodType.Monthly, new DateOnly(2026, 1, 5), new DateOnly(2026, 2, 4), true);
        Assert.Equal(new DateRange(new DateOnly(2026, 1, 5), new DateOnly(2026, 2, 4)), period.Range);
        Assert.True(period.Contains(new DateOnly(2026, 2, 4)));
        Assert.False(period.Contains(new DateOnly(2026, 2, 5)));
    }

    [Fact]
    public void The_engine_computes_a_month_and_a_year_and_ignores_movements_outside_the_range()
    {
        var january = new DateOnly(2026, 1, 20);
        var february = new DateOnly(2026, 2, 3);
        var incomes = new[]
        {
            new IncomeTransaction(Guid.NewGuid(), "Salary", new Money(1_000_000m, Cop), january, "Employer", IncomeStatus.Received, january),
            new IncomeTransaction(Guid.NewGuid(), "Salary", new Money(700_000m, Cop), february, "Employer", IncomeStatus.Received, february),
        };
        var expense = new Expense(Guid.NewGuid(), "Rent", Guid.NewGuid(), new Money(400_000m, Cop), january, ExpenseType.Fixed);
        expense.AddPayment(new ExpensePayment(Guid.NewGuid(), new Money(250_000m, Cop), february));

        PeriodIndicators For(DateRange range) => FinancialEngine.Compute(new EngineInput
        {
            Range = range,
            Currency = Cop,
            Incomes = incomes,
            Expenses = [expense],
        });

        var jan = For(DateRange.Month(2026, 1));
        Assert.Equal(1_000_000m, jan.ReceivedIncome.Amount);
        Assert.Equal(0m, jan.PaidExpense.Amount);
        Assert.Equal(150_000m, jan.OutstandingObligations.Amount); // the obligation belongs to the expense date (RN-M02)

        var feb = For(DateRange.Month(2026, 2));
        Assert.Equal(700_000m, feb.ReceivedIncome.Amount);
        Assert.Equal(250_000m, feb.PaidExpense.Amount); // the payment belongs to its own date
        Assert.Equal(0m, feb.OutstandingObligations.Amount);

        var year = For(DateRange.Year(2026));
        Assert.Equal(jan.ReceivedIncome.Amount + feb.ReceivedIncome.Amount, year.ReceivedIncome.Amount);
        Assert.Equal(jan.PaidExpense.Amount + feb.PaidExpense.Amount, year.PaidExpense.Amount);

        Assert.Equal(0m, For(DateRange.Year(2025)).ReceivedIncome.Amount);
    }
}
