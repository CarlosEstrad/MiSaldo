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

    private static async Task<Guid> ExpenseAsync(HttpClient client, string budgeted, DateOnly on, params (string Value, DateOnly On)[] payments)
    {
        var categoryId = (await ReadAsync(await client.GetAsync("/api/v1/categories", Ct)))[0].GetProperty("id").GetGuid();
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
