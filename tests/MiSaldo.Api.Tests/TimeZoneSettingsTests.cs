using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
namespace MiSaldo.Api.Tests;

/// <summary>
/// Spec 07, task 2 (🐳): the user's time zone follows the device they register
/// and sign in with, unless they fix one by hand; the settings expose the zone,
/// its mode and the date format. Needs Docker running.
/// </summary>
[Collection(nameof(ApiDatabaseCollection))]
public sealed class TimeZoneSettingsTests : IDisposable
{
    private const string Settings = "/api/v1/settings";

    private readonly ApiTestHost _host;

    public TimeZoneSettingsTests(ApiPostgresFixture database) => _host = new ApiTestHost(database);

    public void Dispose() => _host.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) => ApiTestHost.ReadAsync(response);

    private static Dictionary<string, object?> SettingsBody(params (string Key, object? Value)[] extra)
    {
        var body = new Dictionary<string, object?>
        {
            ["primaryCurrency"] = "COP",
            ["language"] = "es",
            ["theme"] = "System",
            ["defaultPeriodType"] = "Monthly",
            ["carryOverEnabled"] = true,
            ["weekStart"] = "Monday",
            ["biweeklySecondCycleStartDay"] = 16,
            ["monthlyStartDay"] = 1,
        };
        foreach (var (key, value) in extra)
        {
            body[key] = value;
        }

        return body;
    }

    private static async Task<JsonElement> SettingsOfAsync(HttpClient client) =>
        await ReadAsync(await client.GetAsync(Settings, Ct));

    private async Task<HttpResponseMessage> LoginFromAsync(string email, string? timeZone)
    {
        using var client = _host.CreateClient();
        return await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = ApiTestHost.Password, timeZone }, Ct);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await ReadAsync(response)).GetProperty("code").GetString();

    // --- The zone follows the device ---

    [Fact]
    public async Task A_new_account_starts_in_colombia_following_the_device()
    {
        using var session = await _host.SignInAsync();
        var settings = await SettingsOfAsync(session.Client);

        Assert.Equal("America/Bogota", settings.GetProperty("timeZone").GetString());
        Assert.Equal("Automatic", settings.GetProperty("timeZoneMode").GetString());
        Assert.Equal("DayMonthYear", settings.GetProperty("dateFormat").GetString());
    }

    [Fact]
    public async Task Signing_in_from_another_zone_makes_it_the_users_zone()
    {
        using var session = await _host.SignInAsync();

        Assert.Equal(HttpStatusCode.OK, (await LoginFromAsync(session.Email, "Europe/Madrid")).StatusCode);
        Assert.Equal("Europe/Madrid", (await SettingsOfAsync(session.Client)).GetProperty("timeZone").GetString());

        Assert.Equal(HttpStatusCode.OK, (await LoginFromAsync(session.Email, "America/Mexico_City")).StatusCode);
        Assert.Equal("America/Mexico_City", (await SettingsOfAsync(session.Client)).GetProperty("timeZone").GetString());
    }

    [Theory]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("Pacific Standard Time")]
    [InlineData("")]
    [InlineData(null)]
    public async Task An_unknown_or_missing_zone_never_stops_a_sign_in_and_keeps_the_zone(string? zone)
    {
        using var session = await _host.SignInAsync();
        await LoginFromAsync(session.Email, "Europe/Madrid");

        var login = await LoginFromAsync(session.Email, zone);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("Europe/Madrid", (await SettingsOfAsync(session.Client)).GetProperty("timeZone").GetString());
    }

    [Fact]
    public async Task A_failed_sign_in_does_not_change_the_zone()
    {
        using var session = await _host.SignInAsync();
        using var client = _host.CreateClient();

        var failed = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = session.Email, password = "not the right password", timeZone = "Asia/Tokyo" }, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        Assert.Equal("America/Bogota", (await SettingsOfAsync(session.Client)).GetProperty("timeZone").GetString());
    }

    [Fact]
    public async Task The_registration_keeps_the_device_zone_or_falls_back_to_colombia()
    {
        foreach (var (sent, expected) in new[] { ("Europe/Madrid", "Europe/Madrid"), ("Mars/Olympus_Mons", "America/Bogota") })
        {
            var email = ApiTestHost.UniqueEmail();
            var body = new Dictionary<string, object?>
            {
                ["email"] = email,
                ["password"] = ApiTestHost.Password,
                ["fullName"] = "Ana Perez",
                ["birthDate"] = new DateOnly(1990, 5, 1),
                ["country"] = "CO",
                ["acceptsPrivacyPolicy"] = true,
                ["acceptsTerms"] = true,
                ["timeZone"] = sent,
            };
            var register = await _host.Client.PostAsJsonAsync("/api/v1/auth/register", body, Ct);
            Assert.Equal(HttpStatusCode.Created, register.StatusCode);

            // A sign-in without a zone does not touch it, so this reads what the registration stored.
            var login = await ReadAsync(await LoginFromAsync(email, null));
            using var client = _host.CreateClient();
            client.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
            Assert.Equal(expected, (await SettingsOfAsync(client)).GetProperty("timeZone").GetString());
        }
    }

    // --- Fixing the zone by hand ---

    [Fact]
    public async Task A_fixed_zone_is_kept_on_sign_in_until_the_user_goes_back_to_the_device()
    {
        using var session = await _host.SignInAsync();

        var fix = await session.Client.PutAsJsonAsync(Settings, SettingsBody(("timeZoneMode", "Manual"), ("timeZone", "Asia/Tokyo")), Ct);
        Assert.Equal(HttpStatusCode.OK, fix.StatusCode);
        Assert.Equal("Manual", (await ReadAsync(fix)).GetProperty("timeZoneMode").GetString());

        await LoginFromAsync(session.Email, "Europe/Madrid");
        Assert.Equal("Asia/Tokyo", (await SettingsOfAsync(session.Client)).GetProperty("timeZone").GetString());

        var follow = await session.Client.PutAsJsonAsync(Settings, SettingsBody(("timeZoneMode", "Automatic")), Ct);
        Assert.Equal(HttpStatusCode.OK, follow.StatusCode);
        var afterFollow = await ReadAsync(follow);
        Assert.Equal("Automatic", afterFollow.GetProperty("timeZoneMode").GetString());
        Assert.Equal("Asia/Tokyo", afterFollow.GetProperty("timeZone").GetString()); // until the next sign-in

        await LoginFromAsync(session.Email, "Europe/Madrid");
        Assert.Equal("Europe/Madrid", (await SettingsOfAsync(session.Client)).GetProperty("timeZone").GetString());
    }

    [Fact]
    public async Task A_fixed_zone_can_be_changed_and_stays_fixed_when_the_mode_is_left_out()
    {
        using var session = await _host.SignInAsync();
        await session.Client.PutAsJsonAsync(Settings, SettingsBody(("timeZoneMode", "Manual"), ("timeZone", "Asia/Tokyo")), Ct);

        var change = await session.Client.PutAsJsonAsync(Settings, SettingsBody(("timeZone", "Europe/Lisbon")), Ct);
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.Equal("Europe/Lisbon", (await ReadAsync(change)).GetProperty("timeZone").GetString());

        var keep = await ReadAsync(await session.Client.PutAsJsonAsync(Settings, SettingsBody(("language", "en")), Ct));
        Assert.Equal("Manual", keep.GetProperty("timeZoneMode").GetString());
        Assert.Equal("Europe/Lisbon", keep.GetProperty("timeZone").GetString());
    }

    [Theory]
    [InlineData("Manual", "Mars/Olympus_Mons")]
    [InlineData("Manual", "Pacific Standard Time")]
    [InlineData("Manual", null)]
    [InlineData("Automatic", "Europe/Madrid")]
    [InlineData(null, "Europe/Madrid")]
    public async Task An_invalid_zone_request_is_rejected_and_changes_nothing(string? mode, string? zone)
    {
        using var session = await _host.SignInAsync();
        var extra = new List<(string, object?)>();
        if (mode is not null)
        {
            extra.Add(("timeZoneMode", mode));
        }

        if (zone is not null)
        {
            extra.Add(("timeZone", zone));
        }

        var response = await session.Client.PutAsJsonAsync(Settings, SettingsBody([.. extra, ("language", "en")]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("settings.invalid_time_zone", await CodeAsync(response));
        var settings = await SettingsOfAsync(session.Client);
        Assert.Equal("America/Bogota", settings.GetProperty("timeZone").GetString());
        Assert.Equal("es", settings.GetProperty("language").GetString());
    }

    [Fact]
    public async Task An_unknown_mode_is_rejected()
    {
        using var session = await _host.SignInAsync();
        var response = await session.Client.PutAsJsonAsync(Settings, SettingsBody(("timeZoneMode", "Sometimes")), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // --- Date format ---

    [Fact]
    public async Task The_date_format_is_stored_and_kept_when_left_out()
    {
        using var session = await _host.SignInAsync();

        var set = await session.Client.PutAsJsonAsync(Settings, SettingsBody(("dateFormat", "YearMonthDay")), Ct);
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal("YearMonthDay", (await ReadAsync(set)).GetProperty("dateFormat").GetString());

        var keep = await ReadAsync(await session.Client.PutAsJsonAsync(Settings, SettingsBody(), Ct));
        Assert.Equal("YearMonthDay", keep.GetProperty("dateFormat").GetString());
    }

    [Fact]
    public async Task An_unknown_date_format_is_rejected()
    {
        using var session = await _host.SignInAsync();
        var response = await session.Client.PutAsJsonAsync(Settings, SettingsBody(("dateFormat", "dd.MM.yyyy")), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // --- Changing the zone rewrites nothing ---

    [Fact]
    public async Task Changing_the_zone_does_not_move_any_stored_date()
    {
        using var session = await _host.SignInAsync();
        var period = await ReadAsync(await session.Client.PostAsJsonAsync("/api/v1/periods", new { type = "Monthly", anchorDate = new DateOnly(2025, 3, 10) }, Ct));
        var income = await ReadAsync(await session.Client.PostAsJsonAsync("/api/v1/incomes",
            new { description = "Salario", value = "1000", date = new DateOnly(2025, 3, 15), source = "Empresa" }, Ct));

        await session.Client.PutAsJsonAsync(Settings, SettingsBody(("timeZoneMode", "Manual"), ("timeZone", "Pacific/Kiritimati")), Ct);
        await LoginFromAsync(session.Email, "Pacific/Pago_Pago");

        var periodAfter = await ReadAsync(await session.Client.GetAsync($"/api/v1/periods/{period.GetProperty("id").GetGuid()}", Ct));
        Assert.Equal(period.GetProperty("startDate").GetString(), periodAfter.GetProperty("startDate").GetString());
        Assert.Equal(period.GetProperty("endDate").GetString(), periodAfter.GetProperty("endDate").GetString());

        var incomeAfter = await ReadAsync(await session.Client.GetAsync($"/api/v1/incomes/{income.GetProperty("id").GetGuid()}", Ct));
        Assert.Equal(income.GetProperty("date").GetString(), incomeAfter.GetProperty("date").GetString());
    }
}
