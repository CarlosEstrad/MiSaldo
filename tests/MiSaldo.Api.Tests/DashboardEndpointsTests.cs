using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
namespace MiSaldo.Api.Tests;

/// <summary>
/// Spec 06 (🐳): the full dashboard over HTTP against a real PostgreSQL. Dates
/// are relative to today because the access tokens are checked against the
/// real clock. Needs Docker running.
/// </summary>
[Collection(nameof(ApiDatabaseCollection))]
public sealed class DashboardEndpointsTests : IDisposable
{
    private const string Dashboard = "/api/v1/dashboard";
    private const string Periods = "/api/v1/periods";

    private readonly ApiTestHost _host;

    public DashboardEndpointsTests(ApiPostgresFixture database) => _host = new ApiTestHost(database);

    public void Dispose() => _host.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // "Today" for the API is the Colombian date (UTC-5, no daylight saving time).
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));

    private static DateOnly FirstOfMonth(int monthsFromNow) => new DateOnly(Today.Year, Today.Month, 1).AddMonths(monthsFromNow);

    private static string MonthText(DateOnly first) => first.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static string DateText(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) => ApiTestHost.ReadAsync(response);

    private static async Task<JsonElement> OkAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync(Dashboard + query, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{query}: {response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return await ReadAsync(response);
    }

    private static async Task<(HttpStatusCode Status, string? Code)> ErrorAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync(Dashboard + query, Ct);
        var body = await ReadAsync(response);
        return (response.StatusCode, body.TryGetProperty("code", out var code) ? code.GetString() : null);
    }

    private static async Task ReceivedIncomeAsync(HttpClient client, string value, DateOnly on)
    {
        var response = await client.PostAsJsonAsync("/api/v1/incomes",
            new { description = "Salario", value, date = on, source = "Empresa", received = true, receivedDate = on }, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<Guid> ExpenseAsync(HttpClient client, string budgeted, DateOnly on, params (string Value, DateOnly On)[] payments) =>
        await ExpenseInAsync(client, (await CategoriesAsync(client))[0], budgeted, on, payments);

    /// <summary>The ids of the user's active categories, in display order.</summary>
    private static async Task<List<Guid>> CategoriesAsync(HttpClient client) =>
        (await ReadAsync(await client.GetAsync("/api/v1/categories", Ct))).EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();

    private static async Task<Guid> ExpenseInAsync(
        HttpClient client, Guid categoryId, string budgeted, DateOnly on, params (string Value, DateOnly On)[] payments)
    {
        var created = await client.PostAsJsonAsync("/api/v1/expenses",
            new { name = "Arriendo", categoryId, budgeted, date = on, type = "Fixed" }, Ct);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var id = (await ReadAsync(created)).GetProperty("id").GetGuid();
        foreach (var (value, payOn) in payments)
        {
            var paid = await client.PostAsJsonAsync($"/api/v1/expenses/{id}/payments", new { value, date = payOn }, Ct);
            Assert.True(paid.StatusCode == HttpStatusCode.Created, await paid.Content.ReadAsStringAsync(Ct));
        }

        return id;
    }

    private static async Task<JsonElement> CreateMonthPeriodAsync(HttpClient client, DateOnly first)
    {
        var response = await client.PostAsJsonAsync(Periods, new { type = "Monthly", anchorDate = first }, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync(response);
    }

    // --- Task 3: scopes ---

    [Fact]
    public async Task A_month_counts_the_movements_dated_inside_it_and_nothing_else()
    {
        using var session = await _host.SignInAsync();
        var month = FirstOfMonth(-2);
        var last = month.AddMonths(1).AddDays(-1);
        var next = month.AddMonths(1);

        await ReceivedIncomeAsync(session.Client, "1000000", month);
        await ReceivedIncomeAsync(session.Client, "500000", last);
        await ReceivedIncomeAsync(session.Client, "300000", next);
        // The obligation belongs to the expense date; each payment to its own (RN-M02).
        await ExpenseAsync(session.Client, "800000", month, ("300000", last), ("200000", next));

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(month)}");

        var scope = dashboard.GetProperty("scope");
        Assert.Equal("Month", scope.GetProperty("kind").GetString());
        Assert.Equal(DateText(month), scope.GetProperty("startDate").GetString());
        Assert.Equal(DateText(last), scope.GetProperty("endDate").GetString());
        Assert.Equal(MonthText(month), scope.GetProperty("month").GetString());
        Assert.Equal(JsonValueKind.Null, scope.GetProperty("periodId").ValueKind);
        Assert.Equal(JsonValueKind.Null, scope.GetProperty("year").ValueKind);
        Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("period").ValueKind);

        Assert.Equal("1500000", dashboard.GetProperty("receivedIncome").GetString());
        Assert.Equal("300000", dashboard.GetProperty("paidExpense").GetString());
        Assert.Equal("300000", dashboard.GetProperty("outstandingObligations").GetString());
        Assert.Equal("0", dashboard.GetProperty("carryOver").GetString());
        Assert.Equal("1200000", dashboard.GetProperty("cashOnHand").GetString());
        Assert.Equal("300000", dashboard.GetProperty("reserved").GetString());
        Assert.Equal("900000", dashboard.GetProperty("freeMoney").GetString());
        Assert.Equal(0.2m, dashboard.GetProperty("budgetConsumption").GetDecimal());

        var following = await OkAsync(session.Client, $"?month={MonthText(next)}");
        Assert.Equal("300000", following.GetProperty("receivedIncome").GetString());
        Assert.Equal("200000", following.GetProperty("paidExpense").GetString());
        Assert.Equal("0", following.GetProperty("outstandingObligations").GetString());
    }

    [Fact]
    public async Task A_year_runs_from_january_first_to_december_thirty_first()
    {
        using var session = await _host.SignInAsync();
        var year = Today.Year - 1;
        var january = new DateOnly(year, 1, 1);
        var december = new DateOnly(year, 12, 31);

        await ReceivedIncomeAsync(session.Client, "100000", january);
        await ReceivedIncomeAsync(session.Client, "200000", december);
        await ReceivedIncomeAsync(session.Client, "50000", january.AddDays(-1));
        await ReceivedIncomeAsync(session.Client, "70000", december.AddDays(1));
        await ExpenseAsync(session.Client, "100000", new DateOnly(year, 6, 15), ("100000", december));

        var dashboard = await OkAsync(session.Client, $"?year={year}");

        var scope = dashboard.GetProperty("scope");
        Assert.Equal("Year", scope.GetProperty("kind").GetString());
        Assert.Equal(DateText(january), scope.GetProperty("startDate").GetString());
        Assert.Equal(DateText(december), scope.GetProperty("endDate").GetString());
        Assert.Equal(year, scope.GetProperty("year").GetInt32());
        Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("period").ValueKind);

        Assert.Equal("300000", dashboard.GetProperty("receivedIncome").GetString());
        Assert.Equal("100000", dashboard.GetProperty("paidExpense").GetString());
        Assert.Equal("0", dashboard.GetProperty("outstandingObligations").GetString());
        Assert.Equal("200000", dashboard.GetProperty("cashOnHand").GetString());
    }

    [Fact]
    public async Task A_period_scope_reports_the_period_and_its_dates()
    {
        using var session = await _host.SignInAsync();
        var period = await CreateMonthPeriodAsync(session.Client, FirstOfMonth(0));
        var id = period.GetProperty("id").GetGuid();

        foreach (var query in new[] { string.Empty, $"?periodId={id}" })
        {
            var dashboard = await OkAsync(session.Client, query);
            var scope = dashboard.GetProperty("scope");
            Assert.Equal("Period", scope.GetProperty("kind").GetString());
            Assert.Equal(id, scope.GetProperty("periodId").GetGuid());
            Assert.Equal(period.GetProperty("startDate").GetString(), scope.GetProperty("startDate").GetString());
            Assert.Equal(period.GetProperty("endDate").GetString(), scope.GetProperty("endDate").GetString());
            Assert.Equal(JsonValueKind.Null, scope.GetProperty("month").ValueKind);
            Assert.Equal(id, dashboard.GetProperty("period").GetProperty("id").GetGuid());
        }
    }

    [Fact]
    public async Task A_month_takes_the_carry_over_of_the_first_period_that_starts_inside_it()
    {
        using var session = await _host.SignInAsync();
        var first = await CreateMonthPeriodAsync(session.Client, FirstOfMonth(-3));
        await ReceivedIncomeAsync(session.Client, "500000", FirstOfMonth(-3).AddDays(2));
        var close = await session.Client.PostAsync($"{Periods}/{first.GetProperty("id").GetGuid()}/close", null, Ct);
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        await CreateMonthPeriodAsync(session.Client, FirstOfMonth(-2));
        await ReceivedIncomeAsync(session.Client, "100000", FirstOfMonth(-2).AddDays(4));

        // The second period opens with what the first carried over.
        var withCarry = await OkAsync(session.Client, $"?month={MonthText(FirstOfMonth(-2))}");
        Assert.Equal("500000", withCarry.GetProperty("carryOver").GetString());
        Assert.Equal("100000", withCarry.GetProperty("receivedIncome").GetString());
        Assert.Equal("600000", withCarry.GetProperty("cashOnHand").GetString());

        // The first period opened with nothing.
        var firstMonth = await OkAsync(session.Client, $"?month={MonthText(FirstOfMonth(-3))}");
        Assert.Equal("0", firstMonth.GetProperty("carryOver").GetString());
        Assert.Equal("500000", firstMonth.GetProperty("cashOnHand").GetString());

        // No period starts in a month without periods: no carry-over.
        var empty = await OkAsync(session.Client, $"?month={MonthText(FirstOfMonth(-6))}");
        Assert.Equal("0", empty.GetProperty("carryOver").GetString());
    }

    [Fact]
    public async Task A_month_or_a_year_needs_no_period()
    {
        using var session = await _host.SignInAsync();

        var month = await OkAsync(session.Client, $"?month={MonthText(FirstOfMonth(0))}");
        Assert.Equal("0", month.GetProperty("cashOnHand").GetString());

        var year = await OkAsync(session.Client, $"?year={Today.Year}");
        Assert.Equal("0", year.GetProperty("cashOnHand").GetString());

        // The default scope still needs a period for today, and never creates one (CP-20).
        Assert.Equal((HttpStatusCode.NotFound, "period.none_for_date"), await ErrorAsync(session.Client, string.Empty));
        Assert.Empty((await ReadAsync(await session.Client.GetAsync(Periods, Ct))).EnumerateArray());
    }

    [Fact]
    public async Task Another_users_movements_never_count()
    {
        using var ana = await _host.SignInAsync();
        using var luis = await _host.SignInAsync();
        var month = FirstOfMonth(-1);
        await ReceivedIncomeAsync(luis.Client, "999000", month.AddDays(3));

        var dashboard = await OkAsync(ana.Client, $"?month={MonthText(month)}");
        Assert.Equal("0", dashboard.GetProperty("receivedIncome").GetString());
    }

    // --- Task 4: annual totals and monthly series ---

    [Fact]
    public async Task The_year_and_its_months_count_each_movement_once_in_the_month_of_its_date()
    {
        using var session = await _host.SignInAsync();
        var year = Today.Year - 1;
        DateOnly On(int month, int day) => new(year, month, day);

        await ReceivedIncomeAsync(session.Client, "100000", On(1, 1));
        await ReceivedIncomeAsync(session.Client, "200000", On(1, 31));
        await ReceivedIncomeAsync(session.Client, "300000", On(2, 1));
        await ReceivedIncomeAsync(session.Client, "400000", On(12, 31));
        await ReceivedIncomeAsync(session.Client, "50000", On(1, 1).AddDays(-1));
        await ReceivedIncomeAsync(session.Client, "70000", On(12, 31).AddDays(1));
        await ExpenseAsync(session.Client, "250000", On(1, 20), ("150000", On(2, 1)), ("50000", On(12, 31)));

        var annual = (await OkAsync(session.Client, $"?year={year}")).GetProperty("annual");

        Assert.Equal(year, annual.GetProperty("year").GetInt32());
        Assert.Equal("1000000", annual.GetProperty("receivedIncome").GetString());
        Assert.Equal("200000", annual.GetProperty("paidExpense").GetString());

        var months = annual.GetProperty("months").EnumerateArray().ToList();
        Assert.Equal(Enumerable.Range(1, 12), months.Select(m => m.GetProperty("month").GetInt32()));
        var expected = new Dictionary<int, (string Income, string Paid)>
        {
            [1] = ("300000", "0"),
            [2] = ("300000", "150000"),
            [12] = ("400000", "50000"),
        };
        foreach (var month in months)
        {
            var number = month.GetProperty("month").GetInt32();
            var (income, paid) = expected.GetValueOrDefault(number, ("0", "0"));
            Assert.Equal(income, month.GetProperty("receivedIncome").GetString());
            Assert.Equal(paid, month.GetProperty("paidExpense").GetString());
        }

        // The parts add up to the whole (R3.3).
        Assert.Equal(1_000_000m, months.Sum(m => decimal.Parse(m.GetProperty("receivedIncome").GetString()!, CultureInfo.InvariantCulture)));
        Assert.Equal(200_000m, months.Sum(m => decimal.Parse(m.GetProperty("paidExpense").GetString()!, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task A_month_shows_the_year_it_belongs_to()
    {
        using var session = await _host.SignInAsync();
        var june = new DateOnly(Today.Year - 1, 6, 1);
        await ReceivedIncomeAsync(session.Client, "800000", june.AddDays(9));
        await ReceivedIncomeAsync(session.Client, "200000", new DateOnly(Today.Year - 1, 11, 3));

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(june)}");

        Assert.Equal("800000", dashboard.GetProperty("receivedIncome").GetString());
        var annual = dashboard.GetProperty("annual");
        Assert.Equal(Today.Year - 1, annual.GetProperty("year").GetInt32());
        Assert.Equal("1000000", annual.GetProperty("receivedIncome").GetString());
    }

    [Fact]
    public async Task A_period_shows_the_year_it_starts_in_and_the_year_has_no_carry_over()
    {
        using var session = await _host.SignInAsync();
        var first = await CreateMonthPeriodAsync(session.Client, FirstOfMonth(-1));
        await ReceivedIncomeAsync(session.Client, "600000", FirstOfMonth(-1).AddDays(1));
        Assert.Equal(HttpStatusCode.OK, (await session.Client.PostAsync($"{Periods}/{first.GetProperty("id").GetGuid()}/close", null, Ct)).StatusCode);
        var current = await CreateMonthPeriodAsync(session.Client, FirstOfMonth(0));
        await ReceivedIncomeAsync(session.Client, "100000", Today);

        var dashboard = await OkAsync(session.Client, string.Empty);
        Assert.Equal("600000", dashboard.GetProperty("carryOver").GetString());

        var annual = dashboard.GetProperty("annual");
        Assert.Equal(DateOnly.Parse(current.GetProperty("startDate").GetString()!, CultureInfo.InvariantCulture).Year, annual.GetProperty("year").GetInt32());
        // Only the flows of the year: the carry-over is not income (RN-F13).
        var expected = FirstOfMonth(-1).Year == Today.Year ? "700000" : "100000";
        Assert.Equal(expected, annual.GetProperty("receivedIncome").GetString());
    }

    [Fact]
    public async Task A_year_without_movements_has_twelve_months_in_zero()
    {
        using var session = await _host.SignInAsync();
        var annual = (await OkAsync(session.Client, $"?year={Today.Year - 3}")).GetProperty("annual");

        Assert.Equal("0", annual.GetProperty("receivedIncome").GetString());
        var months = annual.GetProperty("months").EnumerateArray().ToList();
        Assert.Equal(12, months.Count);
        Assert.All(months, m => Assert.Equal("0", m.GetProperty("paidExpense").GetString()));
    }

    // --- Task 5: by category and the category filter ---

    /// <summary>
    /// One month with three categories: rent (paid 500.000 of 800.000), food
    /// (paid 300.000 in full) and one archived after a 100.000 payment.
    /// </summary>
    private async Task<(ApiTestHost.Session Session, DateOnly Month, Guid Rent, Guid Food, Guid Archived)> ThreeCategoriesAsync()
    {
        var session = await _host.SignInAsync();
        var month = FirstOfMonth(-1);
        var categories = await CategoriesAsync(session.Client);
        var (rent, food, archived) = (categories[0], categories[1], categories[2]);

        await ReceivedIncomeAsync(session.Client, "2000000", month.AddDays(1));
        await ExpenseInAsync(session.Client, rent, "800000", month.AddDays(2), ("500000", month.AddDays(3)));
        await ExpenseInAsync(session.Client, food, "300000", month.AddDays(5), ("300000", month.AddDays(6)));
        await ExpenseInAsync(session.Client, archived, "100000", month.AddDays(8), ("100000", month.AddDays(9)));
        var archive = await session.Client.PatchAsJsonAsync($"/api/v1/categories/{archived}", new { isArchived = true }, Ct);
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);

        // A category with nothing in this month must not show up.
        await ExpenseInAsync(session.Client, categories[3], "50000", month.AddMonths(-2), ("50000", month.AddMonths(-2)));
        return (session, month, rent, food, archived);
    }

    [Fact]
    public async Task Each_category_shows_what_it_paid_and_owes_and_the_parts_add_up_to_the_total()
    {
        var (session, month, rent, food, archived) = await ThreeCategoriesAsync();
        using var _ = session;

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(month)}");
        var items = dashboard.GetProperty("byCategory").GetProperty("items").EnumerateArray().ToList();

        Assert.Equal([rent, food, archived], items.Select(i => i.GetProperty("categoryId").GetGuid()));
        Assert.Equal(["500000", "300000", "100000"], items.Select(i => i.GetProperty("paidExpense").GetString()));
        Assert.Equal(["300000", "0", "0"], items.Select(i => i.GetProperty("outstandingObligations").GetString()));
        Assert.Equal([0.5556m, 0.3333m, 0.1111m], items.Select(i => i.GetProperty("share").GetDecimal()));
        Assert.Equal([false, false, true], items.Select(i => i.GetProperty("isArchived").GetBoolean()));
        Assert.All(items, i => Assert.False(string.IsNullOrEmpty(i.GetProperty("name").GetString())));

        // The parts add up to the scope's paid expense (R2.3).
        Assert.Equal("900000", dashboard.GetProperty("paidExpense").GetString());
        Assert.Equal(900_000m, items.Sum(i => decimal.Parse(i.GetProperty("paidExpense").GetString()!, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task The_category_filter_limits_the_expense_figures_and_hides_the_mixed_ones()
    {
        var (session, month, rent, _, _) = await ThreeCategoriesAsync();
        using var _session = session;

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(month)}&categoryId={rent}");

        Assert.Equal(rent, dashboard.GetProperty("scope").GetProperty("categoryId").GetGuid());
        Assert.Equal("500000", dashboard.GetProperty("paidExpense").GetString());
        Assert.Equal("300000", dashboard.GetProperty("outstandingObligations").GetString());
        Assert.Equal("300000", dashboard.GetProperty("reserved").GetString());

        // Income is not an expense figure: it stays whole.
        Assert.Equal("2000000", dashboard.GetProperty("receivedIncome").GetString());

        // One category against all the income would mislead (R5.3).
        foreach (var mixed in new[] { "cashOnHand", "freeMoney", "freeMoneyIsNegative", "budgetConsumption" })
        {
            Assert.Equal(JsonValueKind.Null, dashboard.GetProperty(mixed).ValueKind);
        }

        var only = Assert.Single(dashboard.GetProperty("byCategory").GetProperty("items").EnumerateArray());
        Assert.Equal(rent, only.GetProperty("categoryId").GetGuid());
        Assert.Equal(1m, only.GetProperty("share").GetDecimal());

        var annual = dashboard.GetProperty("annual");
        Assert.Equal("500000", annual.GetProperty("paidExpense").GetString());
        Assert.Equal("2000000", annual.GetProperty("receivedIncome").GetString());
    }

    [Fact]
    public async Task The_category_filter_combines_with_every_scope()
    {
        var (session, month, _, food, _) = await ThreeCategoriesAsync();
        using var _session = session;
        await CreateMonthPeriodAsync(session.Client, month);

        foreach (var scope in new[] { $"?month={MonthText(month)}", $"?year={month.Year}", $"?periodId={await PeriodIdAsync(session.Client, month)}" })
        {
            var dashboard = await OkAsync(session.Client, $"{scope}&categoryId={food}");
            Assert.Equal("300000", dashboard.GetProperty("paidExpense").GetString());
            Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("cashOnHand").ValueKind);
        }
    }

    [Fact]
    public async Task Without_a_filter_the_mixed_figures_are_there()
    {
        var (session, month, _, _, _) = await ThreeCategoriesAsync();
        using var _session = session;

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(month)}");
        Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("scope").GetProperty("categoryId").ValueKind);
        Assert.Equal("1100000", dashboard.GetProperty("cashOnHand").GetString());
        Assert.Equal("800000", dashboard.GetProperty("freeMoney").GetString());
        Assert.False(dashboard.GetProperty("freeMoneyIsNegative").GetBoolean());
        Assert.Equal(0.45m, dashboard.GetProperty("budgetConsumption").GetDecimal());
    }

    [Fact]
    public async Task Another_users_category_or_a_made_up_one_is_not_found()
    {
        using var ana = await _host.SignInAsync();
        using var luis = await _host.SignInAsync();
        var anas = (await CategoriesAsync(ana.Client))[0];
        var month = MonthText(FirstOfMonth(0));

        Assert.Equal((HttpStatusCode.NotFound, "category.not_found"), await ErrorAsync(luis.Client, $"?month={month}&categoryId={anas}"));
        Assert.Equal((HttpStatusCode.NotFound, "category.not_found"), await ErrorAsync(luis.Client, $"?month={month}&categoryId={Guid.NewGuid()}"));
    }

    private static async Task<Guid> PeriodIdAsync(HttpClient client, DateOnly day) =>
        (await ReadAsync(await client.GetAsync($"{Periods}/current?date={DateText(day)}", Ct))).GetProperty("id").GetGuid();

    // --- Task 6: consumption and data signals ---

    [Theory]
    [InlineData("790000", 0.79, false)]
    [InlineData("800000", 0.8, true)]
    [InlineData("1200000", 1.2, true)]
    public async Task The_budget_alert_fires_from_eighty_percent(string paid, double consumption, bool alert)
    {
        using var session = await _host.SignInAsync();
        var month = FirstOfMonth(-1);
        await ReceivedIncomeAsync(session.Client, "1000000", month.AddDays(1));
        await ExpenseAsync(session.Client, paid, month.AddDays(2), (paid, month.AddDays(2)));

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(month)}");

        Assert.Equal((decimal)consumption, dashboard.GetProperty("budgetConsumption").GetDecimal());
        Assert.True(dashboard.GetProperty("budgetConsumptionHasData").GetBoolean());
        Assert.Equal(alert, dashboard.GetProperty("budgetAlert").GetBoolean());
    }

    [Fact]
    public async Task Spending_without_income_or_carry_over_is_no_data_not_zero_percent()
    {
        using var session = await _host.SignInAsync();
        var month = FirstOfMonth(-1);
        await ExpenseAsync(session.Client, "100000", month.AddDays(2), ("100000", month.AddDays(2)));

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(month)}");

        Assert.True(dashboard.GetProperty("hasData").GetBoolean());
        Assert.Equal(0m, dashboard.GetProperty("budgetConsumption").GetDecimal());
        Assert.False(dashboard.GetProperty("budgetConsumptionHasData").GetBoolean());
        Assert.False(dashboard.GetProperty("budgetAlert").GetBoolean());
    }

    [Fact]
    public async Task Negative_free_money_is_shown_as_it_is_with_its_mark()
    {
        using var session = await _host.SignInAsync();
        var month = FirstOfMonth(-1);
        await ReceivedIncomeAsync(session.Client, "1000000", month.AddDays(1));
        await ExpenseAsync(session.Client, "1500000", month.AddDays(2), ("1200000", month.AddDays(2)));

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(month)}");

        Assert.Equal("-200000", dashboard.GetProperty("cashOnHand").GetString());
        Assert.Equal("-500000", dashboard.GetProperty("freeMoney").GetString());
        Assert.True(dashboard.GetProperty("freeMoneyIsNegative").GetBoolean());
    }

    [Fact]
    public async Task An_account_without_movements_says_so_in_every_block()
    {
        using var session = await _host.SignInAsync();

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(FirstOfMonth(0))}");

        Assert.False(dashboard.GetProperty("hasData").GetBoolean());
        Assert.False(dashboard.GetProperty("budgetConsumptionHasData").GetBoolean());
        Assert.False(dashboard.GetProperty("byCategory").GetProperty("hasData").GetBoolean());
        Assert.Empty(dashboard.GetProperty("byCategory").GetProperty("items").EnumerateArray());
        Assert.False(dashboard.GetProperty("annual").GetProperty("hasData").GetBoolean());
    }

    [Fact]
    public async Task A_carry_over_alone_is_data()
    {
        using var session = await _host.SignInAsync();
        var first = await CreateMonthPeriodAsync(session.Client, FirstOfMonth(-2));
        await ReceivedIncomeAsync(session.Client, "300000", FirstOfMonth(-2).AddDays(1));
        await session.Client.PostAsync($"{Periods}/{first.GetProperty("id").GetGuid()}/close", null, Ct);
        await CreateMonthPeriodAsync(session.Client, FirstOfMonth(-1));

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(FirstOfMonth(-1))}");

        Assert.Equal("300000", dashboard.GetProperty("carryOver").GetString());
        Assert.True(dashboard.GetProperty("hasData").GetBoolean());
        Assert.True(dashboard.GetProperty("budgetConsumptionHasData").GetBoolean());
        Assert.False(dashboard.GetProperty("byCategory").GetProperty("hasData").GetBoolean());
    }

    [Fact]
    public async Task With_a_category_filter_the_consumption_signals_are_null()
    {
        var (session, month, rent, _, _) = await ThreeCategoriesAsync();
        using var _session = session;

        var dashboard = await OkAsync(session.Client, $"?month={MonthText(month)}&categoryId={rent}");

        Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("budgetConsumptionHasData").ValueKind);
        Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("budgetAlert").ValueKind);
        Assert.True(dashboard.GetProperty("hasData").GetBoolean());
        Assert.True(dashboard.GetProperty("byCategory").GetProperty("hasData").GetBoolean());
    }

    /// <summary>
    /// The property names are the keys the client uses for its help texts
    /// (design G10): renaming one is a breaking change, so it must fail here.
    /// </summary>
    [Fact]
    public async Task The_response_keys_are_a_stable_contract()
    {
        var (session, month, _, _, _) = await ThreeCategoriesAsync();
        using var _session = session;
        await CreateMonthPeriodAsync(session.Client, month);
        var dashboard = await OkAsync(session.Client, $"?periodId={await PeriodIdAsync(session.Client, month)}");

        static string[] Keys(JsonElement element) => element.EnumerateObject().Select(p => p.Name).ToArray();

        Assert.Equal(
            ["scope", "period", "currency", "hasData", "receivedIncome", "paidExpense", "outstandingObligations", "carryOver",
             "cashOnHand", "reserved", "freeMoney", "freeMoneyIsNegative", "budgetConsumption", "budgetConsumptionHasData",
             "budgetAlert", "byCategory", "annual"],
            Keys(dashboard));
        Assert.Equal(["kind", "startDate", "endDate", "periodId", "month", "year", "categoryId"], Keys(dashboard.GetProperty("scope")));
        Assert.Equal(["hasData", "items"], Keys(dashboard.GetProperty("byCategory")));
        Assert.Equal(
            ["categoryId", "name", "isArchived", "paidExpense", "outstandingObligations", "share"],
            Keys(dashboard.GetProperty("byCategory").GetProperty("items")[0]));
        Assert.Equal(["year", "hasData", "receivedIncome", "paidExpense", "months"], Keys(dashboard.GetProperty("annual")));
        Assert.Equal(["month", "receivedIncome", "paidExpense"], Keys(dashboard.GetProperty("annual").GetProperty("months")[0]));
    }

    [Theory]
    [InlineData("?periodId=00000000-0000-0000-0000-000000000001&month=2026-01")]
    [InlineData("?month=2026-01&year=2026")]
    [InlineData("?periodId=00000000-0000-0000-0000-000000000001&year=2026")]
    public async Task More_than_one_scope_is_rejected(string query)
    {
        using var session = await _host.SignInAsync();
        Assert.Equal((HttpStatusCode.BadRequest, "dashboard.ambiguous_scope"), await ErrorAsync(session.Client, query));
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("2026-1")]
    [InlineData("26-01")]
    [InlineData("2026-01-05")]
    [InlineData("enero")]
    public async Task A_malformed_month_is_rejected(string month)
    {
        using var session = await _host.SignInAsync();
        Assert.Equal((HttpStatusCode.BadRequest, "dashboard.invalid_month"), await ErrorAsync(session.Client, $"?month={Uri.EscapeDataString(month)}"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10000)]
    public async Task A_year_out_of_range_is_rejected(int year)
    {
        using var session = await _host.SignInAsync();
        Assert.Equal((HttpStatusCode.BadRequest, "dashboard.invalid_year"), await ErrorAsync(session.Client, $"?year={year}"));
    }

    [Fact]
    public async Task A_year_that_is_not_a_number_is_rejected()
    {
        using var session = await _host.SignInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await session.Client.GetAsync($"{Dashboard}?year=dos-mil", Ct)).StatusCode);
    }

    [Fact]
    public async Task Another_users_period_is_not_found()
    {
        using var ana = await _host.SignInAsync();
        using var luis = await _host.SignInAsync();
        var anas = await CreateMonthPeriodAsync(ana.Client, FirstOfMonth(0));

        Assert.Equal(
            (HttpStatusCode.NotFound, "period.not_found"),
            await ErrorAsync(luis.Client, $"?periodId={anas.GetProperty("id").GetGuid()}"));
    }
}
