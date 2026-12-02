using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
namespace MiSaldo.Api.Tests;

/// <summary>
/// Spec 07, task 3 (🐳): periods, the dashboard and the write rules use the
/// date in the user's zone. Pago Pago (UTC-11) and Kiritimati (UTC+14) are 25
/// hours apart, so at any moment Kiritimati is at least one day ahead: the
/// tests hold whatever the time of the real clock. Needs Docker running.
/// </summary>
[Collection(nameof(ApiDatabaseCollection))]
public sealed class UserTodayTests : IDisposable
{
    private const string Behind = "Pacific/Pago_Pago";
    private const string Ahead = "Pacific/Kiritimati";

    private readonly ApiTestHost _host;

    public UserTodayTests(ApiPostgresFixture database) => _host = new ApiTestHost(database);

    public void Dispose() => _host.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly TodayIn(string zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) => ApiTestHost.ReadAsync(response);

    private static async Task FixZoneAsync(HttpClient client, string zone)
    {
        var response = await client.PutAsJsonAsync("/api/v1/settings", new
        {
            primaryCurrency = "COP", language = "es", theme = "System", defaultPeriodType = "Monthly", carryOverEnabled = true,
            weekStart = "Monday", biweeklySecondCycleStartDay = 16, monthlyStartDay = 1, timeZoneMode = "Manual", timeZone = zone,
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>A period that ends on today's date in the zone that is behind.</summary>
    private static async Task<Guid> PeriodEndingTodayBehindAsync(HttpClient client)
    {
        var end = TodayIn(Behind);
        var created = await client.PostAsJsonAsync("/api/v1/periods", new { type = "Monthly", startDate = end.AddDays(-9), endDate = end }, Ct);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await ReadAsync(created)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task A_period_ending_today_is_active_behind_and_overdue_ahead()
    {
        using var session = await _host.SignInAsync();
        await FixZoneAsync(session.Client, Behind);
        var id = await PeriodEndingTodayBehindAsync(session.Client);

        var status = async () => (await ReadAsync(await session.Client.GetAsync($"/api/v1/periods/{id}", Ct))).GetProperty("status").GetString();
        Assert.Equal("Active", await status());

        await FixZoneAsync(session.Client, Ahead);
        Assert.Equal("Overdue", await status());
    }

    [Fact]
    public async Task The_current_period_and_the_dashboard_follow_the_users_zone()
    {
        using var session = await _host.SignInAsync();
        await FixZoneAsync(session.Client, Behind);
        var id = await PeriodEndingTodayBehindAsync(session.Client);

        var current = await session.Client.GetAsync("/api/v1/periods/current", Ct);
        Assert.Equal(id, (await ReadAsync(current)).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await session.Client.GetAsync("/api/v1/dashboard", Ct)).StatusCode);

        // Ahead, that period is over: there is no period for today, and none is created (CP-20).
        await FixZoneAsync(session.Client, Ahead);
        Assert.Equal(HttpStatusCode.NotFound, (await session.Client.GetAsync("/api/v1/periods/current", Ct)).StatusCode);
        var dashboard = await session.Client.GetAsync("/api/v1/dashboard", Ct);
        Assert.Equal(HttpStatusCode.NotFound, dashboard.StatusCode);
        Assert.Equal("period.none_for_date", (await ReadAsync(dashboard)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_write_rules_see_the_period_as_overdue_only_ahead()
    {
        using var session = await _host.SignInAsync();
        await FixZoneAsync(session.Client, Behind);
        await PeriodEndingTodayBehindAsync(session.Client);
        var tomorrowBehind = TodayIn(Behind).AddDays(1);

        // Behind, the period is still running: a movement dated after it is allowed.
        var allowed = await session.Client.PostAsJsonAsync("/api/v1/incomes",
            new { description = "Salario", value = "1000", date = tomorrowBehind, source = "Empresa" }, Ct);
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);

        // Ahead, the same period is overdue: nothing after it may change until it is closed (CP-21).
        await FixZoneAsync(session.Client, Ahead);
        var blocked = await session.Client.PostAsJsonAsync("/api/v1/incomes",
            new { description = "Salario", value = "1000", date = tomorrowBehind, source = "Empresa" }, Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        Assert.Equal("period.overdue_pending", (await ReadAsync(blocked)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task An_income_marked_received_without_a_date_gets_the_users_today()
    {
        using var session = await _host.SignInAsync();
        await FixZoneAsync(session.Client, Ahead);
        var income = await ReadAsync(await session.Client.PostAsJsonAsync("/api/v1/incomes",
            new { description = "Salario", value = "1000", date = TodayIn(Behind).AddDays(-30), source = "Empresa" }, Ct));

        var before = TodayIn(Ahead);
        var received = await session.Client.PostAsJsonAsync($"/api/v1/incomes/{income.GetProperty("id").GetGuid()}/receive", new { }, Ct);
        var after = TodayIn(Ahead);

        Assert.Equal(HttpStatusCode.OK, received.StatusCode);
        var date = DateOnly.Parse((await ReadAsync(received)).GetProperty("receivedDate").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(date, before, after);
        Assert.True(date > TodayIn(Behind), "The date must be Kiritimati's, which is always ahead of Pago Pago's.");
    }

    [Fact]
    public async Task A_new_period_without_dates_is_built_around_the_users_today()
    {
        using var session = await _host.SignInAsync();
        await FixZoneAsync(session.Client, Ahead);

        var proposal = await ReadAsync(await session.Client.GetAsync("/api/v1/periods/proposal?type=Weekly", Ct));
        var start = DateOnly.Parse(proposal.GetProperty("startDate").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        var end = DateOnly.Parse(proposal.GetProperty("endDate").GetString()!, System.Globalization.CultureInfo.InvariantCulture);

        Assert.InRange(TodayIn(Ahead), start, end);
    }
}
