using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MiSaldo.Application.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace MiSaldo.Api.Tests;

/// <summary>
/// Spec 07, task 5 (🐳): asking for and confirming an email change. The email
/// only changes with the link sent to the new address; a taken address gets
/// the same answer and no link; a wrong password counts as a failed sign-in.
/// Needs Docker running.
/// </summary>
[Collection(nameof(ApiDatabaseCollection))]
public sealed class EmailChangeEndpointTests : IDisposable
{
    private const string Request = "/api/v1/auth/email-change";
    private const string Confirm = "/api/v1/auth/email-change/confirm";
    private const int MaxFailedAttempts = 3;

    private readonly ShiftableClock _clock = new();
    private readonly ApiTestHost _host;

    public EmailChangeEndpointTests(ApiPostgresFixture database) =>
        _host = new ApiTestHost(database, maxFailedLoginAttempts: MaxFailedAttempts, configure: builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IClock>(_clock)));

    public void Dispose() => _host.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await ApiTestHost.ReadAsync(response)).GetProperty("code").GetString();

    private static Task<HttpResponseMessage> AskAsync(ApiTestHost.Session session, string newEmail, string password = ApiTestHost.Password) =>
        session.Client.PostAsJsonAsync(Request, new { newEmail, currentPassword = password }, Ct);

    private Task<HttpResponseMessage> ConfirmAsync(string token) => _host.Client.PostAsJsonAsync(Confirm, new { token }, Ct);

    private Task<HttpResponseMessage> LoginAsync(string email, string password = ApiTestHost.Password) =>
        _host.Client.PostAsJsonAsync("/api/v1/auth/login", new { email, password }, Ct);

    private async Task<string> ProfileEmailAsync(ApiTestHost.Session session) =>
        (await ApiTestHost.ReadAsync(await session.Client.GetAsync("/api/v1/profile", Ct))).GetProperty("email").GetString()!;

    private string LinkFor(string newEmail)
    {
        var message = _host.Notifier.LatestEmailChange(newEmail);
        Assert.NotNull(message);
        return message.Token;
    }

    // --- The whole change ---

    [Fact]
    public async Task The_link_sent_to_the_new_address_changes_the_email_and_closes_every_session()
    {
        using var session = await _host.SignInAsync();
        var refresh = SessionCookies.RefreshTokenOf(await LoginAsync(session.Email));
        var newEmail = ApiTestHost.UniqueEmail();

        var asked = await AskAsync(session, newEmail.ToUpperInvariant());
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);

        // The current address is told, with the new one masked (R3.3, design H11).
        var notice = _host.Notifier.LatestEmailChangeNotice(session.Email);
        Assert.NotNull(notice);
        Assert.Equal("u***@example.com", notice.MaskedNewEmail);

        // Nothing changes until the link is used (R3.4).
        Assert.Equal(session.Email, await ProfileEmailAsync(session));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(session.Email)).StatusCode);

        var confirmed = await ConfirmAsync(LinkFor(newEmail));
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.True(SessionCookies.DeletesRefreshCookie(confirmed));

        // Every session is closed (R3.6, design H9).
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.PostWithRefreshCookieAsync("/api/v1/auth/refresh", refresh)).StatusCode);

        // The new email signs in, verified; the old one no longer does.
        var login = await LoginAsync(newEmail);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True((await ApiTestHost.ReadAsync(login)).GetProperty("emailVerified").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(session.Email)).StatusCode);
        Assert.Equal(newEmail, await ProfileEmailAsync(session));
    }

    // --- The link ---

    [Fact]
    public async Task A_link_works_only_once()
    {
        using var session = await _host.SignInAsync();
        var newEmail = ApiTestHost.UniqueEmail();
        await AskAsync(session, newEmail);
        var token = LinkFor(newEmail);

        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(token)).StatusCode);
        var again = await ConfirmAsync(token);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("email_change.invalid_token", await CodeAsync(again));
    }

    [Fact]
    public async Task An_expired_link_changes_nothing()
    {
        using var session = await _host.SignInAsync();
        var newEmail = ApiTestHost.UniqueEmail();
        await AskAsync(session, newEmail);
        var token = LinkFor(newEmail);

        _clock.Advance(TimeSpan.FromHours(24) + TimeSpan.FromMinutes(1));
        var expired = await ConfirmAsync(token);

        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.Equal("email_change.invalid_token", await CodeAsync(expired));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(session.Email)).StatusCode);
    }

    [Fact]
    public async Task A_new_request_replaces_the_pending_one()
    {
        using var session = await _host.SignInAsync();
        var first = ApiTestHost.UniqueEmail();
        var second = ApiTestHost.UniqueEmail();
        await AskAsync(session, first);
        var firstToken = LinkFor(first);
        await AskAsync(session, second);

        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(firstToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(LinkFor(second))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(second)).StatusCode);
    }

    [Theory]
    [InlineData("not-a-real-token")]
    [InlineData("")]
    public async Task A_made_up_link_is_rejected(string token)
    {
        var response = await ConfirmAsync(token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // --- Addresses of other accounts ---

    [Fact]
    public async Task A_taken_address_gets_the_same_answer_and_no_link()
    {
        using var session = await _host.SignInAsync();
        using var other = await _host.SignInAsync();
        var free = ApiTestHost.UniqueEmail();

        var toFree = await AskAsync(session, free);
        var toTaken = await AskAsync(session, other.Email);

        // The one asking cannot tell them apart (R3.5).
        Assert.Equal(toFree.StatusCode, toTaken.StatusCode);
        Assert.Equal(await toFree.Content.ReadAsStringAsync(Ct), await toTaken.Content.ReadAsStringAsync(Ct));

        // The other account's owner gets nothing; the requester's own inbox is still told.
        Assert.Null(_host.Notifier.LatestEmailChange(other.Email));
        Assert.Equal("u***@example.com", _host.Notifier.LatestEmailChangeNotice(session.Email)!.MaskedNewEmail);
        Assert.Equal(session.Email, await ProfileEmailAsync(session));
    }

    [Fact]
    public async Task An_address_taken_before_the_confirmation_is_not_applied_and_spends_the_link()
    {
        using var session = await _host.SignInAsync();
        var newEmail = ApiTestHost.UniqueEmail();
        await AskAsync(session, newEmail);
        var token = LinkFor(newEmail);

        // Someone registers with that address before the link is used.
        Assert.Equal(HttpStatusCode.Created,
            (await _host.Client.PostAsJsonAsync("/api/v1/auth/register", ApiTestHost.Registration(newEmail), Ct)).StatusCode);

        var confirmed = await ConfirmAsync(token);
        Assert.Equal(HttpStatusCode.BadRequest, confirmed.StatusCode);
        Assert.Equal("email_change.invalid_token", await CodeAsync(confirmed));
        Assert.Equal(session.Email, await ProfileEmailAsync(session));
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(token)).StatusCode);
    }

    // --- The request ---

    [Fact]
    public async Task A_wrong_password_is_the_sign_in_error_and_locks_the_account()
    {
        using var session = await _host.SignInAsync();
        var newEmail = ApiTestHost.UniqueEmail();

        var wrong = await AskAsync(session, newEmail, "not the right password");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("auth.invalid_credentials", await CodeAsync(wrong));
        Assert.Null(_host.Notifier.LatestEmailChange(newEmail));
        Assert.Null(_host.Notifier.LatestEmailChangeNotice(session.Email));

        for (var attempt = 1; attempt < MaxFailedAttempts; attempt++)
        {
            await AskAsync(session, newEmail, "not the right password");
        }

        // The lock is the sign-in one: even the right password is refused for a while (RF-AUT-07).
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(session.Email)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AskAsync(session, newEmail)).StatusCode);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("ana@")]
    public async Task A_malformed_address_is_rejected(string newEmail)
    {
        using var session = await _host.SignInAsync();
        var response = await AskAsync(session, newEmail);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("email_change.invalid_email", await CodeAsync(response));
    }

    [Fact]
    public async Task The_current_address_is_not_a_change()
    {
        using var session = await _host.SignInAsync();
        var response = await AskAsync(session, $"  {session.Email.ToUpperInvariant()} ");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("email_change.invalid_email", await CodeAsync(response));
    }

    [Fact]
    public async Task Asking_for_a_change_needs_a_session()
    {
        var response = await _host.Client.PostAsJsonAsync(Request,
            new { newEmail = ApiTestHost.UniqueEmail(), currentPassword = ApiTestHost.Password }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

/// <summary>
/// Spec 07, task 5 (🐳): the email change with a real Mailpit, reading both
/// emails and following the link as a user would (R6.3). Needs Docker running.
/// </summary>
[Collection(nameof(ApiDatabaseCollection))]
public sealed class EmailChangeMailpitTests : IClassFixture<MailpitFixture>
{
    private const string Frontend = "http://localhost:4200";

    private readonly ApiPostgresFixture _database;
    private readonly MailpitFixture _mailpit;

    public EmailChangeMailpitTests(ApiPostgresFixture database, MailpitFixture mailpit)
    {
        _database = database;
        _mailpit = mailpit;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_notice_and_the_link_arrive_and_the_link_changes_the_email()
    {
        using var host = new ApiTestHost(_database, configure: builder =>
        {
            foreach (var (key, value) in _mailpit.Settings(Frontend))
            {
                builder.UseSetting(key, value);
            }
        });

        // With SMTP the in-memory notifier is gone, so the account is opened through the registration email.
        var current = ApiTestHost.UniqueEmail();
        Assert.Equal(HttpStatusCode.Created,
            (await host.Client.PostAsJsonAsync("/api/v1/auth/register", ApiTestHost.Registration(current), Ct)).StatusCode);
        var verifyToken = Token(await _mailpit.Client.WaitForMessageAsync(current, "Confirma tu correo en MiSaldo", Ct), "verify-email");
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token = verifyToken }, Ct)).StatusCode);
        var login = await ApiTestHost.ReadAsync(await host.Client.PostAsJsonAsync("/api/v1/auth/login", new { email = current, password = ApiTestHost.Password }, Ct));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());

        var newEmail = ApiTestHost.UniqueEmail();
        Assert.Equal(HttpStatusCode.Accepted,
            (await client.PostAsJsonAsync("/api/v1/auth/email-change", new { newEmail, currentPassword = ApiTestHost.Password }, Ct)).StatusCode);

        var notice = await _mailpit.Client.WaitForMessageAsync(current, "Se pidió cambiar el correo de tu cuenta en MiSaldo", Ct);
        Assert.Contains("u***@example.com", notice.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(newEmail, notice.Text, StringComparison.Ordinal);

        var confirmation = await _mailpit.Client.WaitForMessageAsync(newEmail, "Confirma tu nuevo correo en MiSaldo", Ct);
        var token = Token(confirmation, "confirm-email-change");
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PostAsJsonAsync("/api/v1/auth/email-change/confirm", new { token }, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await host.Client.PostAsJsonAsync("/api/v1/auth/login", new { email = newEmail, password = ApiTestHost.Password }, Ct)).StatusCode);
    }

    private static string Token(MailpitMessage message, string page)
    {
        var match = Regex.Match(message.Text, Regex.Escape($"{Frontend}/{page}?token=") + @"(?<token>[^\s""<>]+)");
        Assert.True(match.Success, $"The email has no link to /{page}.");
        return Uri.UnescapeDataString(match.Groups["token"].Value);
    }
}
