using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
namespace MiSaldo.Api.Tests;

/// <summary>
/// Spec 07, task 6 (🐳): incomes carry a type and notes, expenses carry notes,
/// in create, edit and read; the notes never reach a log. Needs Docker running.
/// </summary>
[Collection(nameof(ApiDatabaseCollection))]
public sealed class MovementDetailsTests : IDisposable
{
    private const string Incomes = "/api/v1/incomes";
    private const string Expenses = "/api/v1/expenses";

    private readonly ApiPostgresFixture _database;
    private readonly ApiTestHost _host;

    public MovementDetailsTests(ApiPostgresFixture database)
    {
        _database = database;
        _host = new ApiTestHost(database);
    }

    public void Dispose() => _host.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) => ApiTestHost.ReadAsync(response);

    private static async Task<JsonElement> CreatedAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync(response);
    }

    private static Dictionary<string, object?> Income(params (string Key, object? Value)[] extra)
    {
        var body = new Dictionary<string, object?> { ["description"] = "Pago", ["value"] = "500000", ["date"] = Today, ["source"] = "Cliente" };
        foreach (var (key, value) in extra)
        {
            body[key] = value;
        }

        return body;
    }

    private static async Task<Dictionary<string, object?>> ExpenseAsync(HttpClient client, params (string Key, object? Value)[] extra)
    {
        var categoryId = (await ReadAsync(await client.GetAsync("/api/v1/categories", Ct)))[0].GetProperty("id").GetGuid();
        var body = new Dictionary<string, object?>
        {
            ["name"] = "Arriendo", ["categoryId"] = categoryId, ["budgeted"] = "800000", ["date"] = Today, ["type"] = "Fixed",
        };
        foreach (var (key, value) in extra)
        {
            body[key] = value;
        }

        return body;
    }

    // --- Incomes ---

    [Fact]
    public async Task An_income_keeps_its_type_and_notes_and_returns_them()
    {
        using var session = await _host.SignInAsync();
        var created = await CreatedAsync(session.Client.PostAsJsonAsync(Incomes, Income(("type", "Fees"), ("notes", "  Proyecto web  ")), Ct));
        Assert.Equal("Fees", created.GetProperty("type").GetString());
        Assert.Equal("Proyecto web", created.GetProperty("notes").GetString());

        var read = await ReadAsync(await session.Client.GetAsync($"{Incomes}/{created.GetProperty("id").GetGuid()}", Ct));
        Assert.Equal("Fees", read.GetProperty("type").GetString());
        Assert.Equal("Proyecto web", read.GetProperty("notes").GetString());

        var listed = (await ReadAsync(await session.Client.GetAsync($"{Incomes}?from={Today.AddDays(-1):yyyy-MM-dd}&to={Today.AddDays(1):yyyy-MM-dd}", Ct)))
            .EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == created.GetProperty("id").GetGuid());
        Assert.Equal("Proyecto web", listed.GetProperty("notes").GetString());
    }

    [Fact]
    public async Task An_income_without_a_type_is_other_and_without_notes_has_none()
    {
        using var session = await _host.SignInAsync();
        var created = await CreatedAsync(session.Client.PostAsJsonAsync(Incomes, Income(), Ct));
        Assert.Equal("Other", created.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("notes").ValueKind);
    }

    [Fact]
    public async Task Editing_an_income_changes_what_is_sent_keeps_what_is_left_out_and_empty_notes_remove_them()
    {
        using var session = await _host.SignInAsync();
        var id = (await CreatedAsync(session.Client.PostAsJsonAsync(Incomes, Income(("type", "Salary"), ("notes", "Quincena")), Ct)))
            .GetProperty("id").GetGuid();

        var kept = await ReadAsync(await session.Client.PutAsJsonAsync($"{Incomes}/{id}", Income(("description", "Quincena 1")), Ct));
        Assert.Equal("Salary", kept.GetProperty("type").GetString());
        Assert.Equal("Quincena", kept.GetProperty("notes").GetString());

        var changed = await ReadAsync(await session.Client.PutAsJsonAsync($"{Incomes}/{id}", Income(("type", "Gift"), ("notes", "Regalo")), Ct));
        Assert.Equal("Gift", changed.GetProperty("type").GetString());
        Assert.Equal("Regalo", changed.GetProperty("notes").GetString());

        var cleared = await ReadAsync(await session.Client.PutAsJsonAsync($"{Incomes}/{id}", Income(("notes", "")), Ct));
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("notes").ValueKind);
        Assert.Equal("Gift", cleared.GetProperty("type").GetString());
    }

    [Theory]
    [InlineData("Lottery")]
    [InlineData("3")]
    public async Task An_unknown_income_type_is_rejected(string type)
    {
        using var session = await _host.SignInAsync();
        var response = await session.Client.PostAsJsonAsync(Incomes, Income(("type", type == "3" ? 3 : type)), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Notes_longer_than_five_hundred_characters_are_rejected()
    {
        using var session = await _host.SignInAsync();

        var income = await session.Client.PostAsJsonAsync(Incomes, Income(("notes", new string('a', 501))), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, income.StatusCode);
        Assert.Equal("income.invalid_notes", (await ReadAsync(income)).GetProperty("code").GetString());

        var expense = await session.Client.PostAsJsonAsync(Expenses, await ExpenseAsync(session.Client, ("notes", new string('a', 501))), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, expense.StatusCode);
        Assert.Equal("expense.invalid_notes", (await ReadAsync(expense)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.Created,
            (await session.Client.PostAsJsonAsync(Incomes, Income(("notes", new string('a', 500))), Ct)).StatusCode);
    }

    // --- Expenses ---

    [Fact]
    public async Task An_expense_keeps_its_notes_through_edits()
    {
        using var session = await _host.SignInAsync();
        var created = await CreatedAsync(session.Client.PostAsJsonAsync(Expenses, await ExpenseAsync(session.Client, ("notes", "Apartamento")), Ct));
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("Apartamento", created.GetProperty("notes").GetString());

        var kept = await ReadAsync(await session.Client.PutAsJsonAsync($"{Expenses}/{id}", await ExpenseAsync(session.Client, ("name", "Arriendo casa")), Ct));
        Assert.Equal("Apartamento", kept.GetProperty("notes").GetString());

        var changed = await ReadAsync(await session.Client.PutAsJsonAsync($"{Expenses}/{id}", await ExpenseAsync(session.Client, ("notes", "Casa nueva")), Ct));
        Assert.Equal("Casa nueva", changed.GetProperty("notes").GetString());

        var cleared = await ReadAsync(await session.Client.PutAsJsonAsync($"{Expenses}/{id}", await ExpenseAsync(session.Client, ("notes", "  ")), Ct));
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("notes").ValueKind);

        var read = await ReadAsync(await session.Client.GetAsync($"{Expenses}/{id}", Ct));
        Assert.Equal(JsonValueKind.Null, read.GetProperty("notes").ValueKind);
    }

    // --- Logs ---

    [Fact]
    public async Task The_notes_never_reach_a_log()
    {
        const string Secret = "notas-privadas-que-no-deben-salir-del-sistema";
        var sink = new CapturingLoggerProvider();
        using var host = new ApiTestHost(_database, configure: builder =>
        {
            // Everything, down to Trace: MVC logs the action arguments at that level.
            builder.UseSetting("Logging:LogLevel:Default", "Trace");
            builder.UseSetting("Logging:LogLevel:Microsoft", "Trace");
            builder.UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace");
            builder.UseSetting("Logging:LogLevel:Microsoft.EntityFrameworkCore", "Trace");
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(sink)));
        });
        using var session = await host.SignInAsync();

        var income = await CreatedAsync(session.Client.PostAsJsonAsync(Incomes, Income(("notes", Secret)), Ct));
        await session.Client.PutAsJsonAsync($"{Incomes}/{income.GetProperty("id").GetGuid()}", Income(("notes", Secret + "-2")), Ct);
        await session.Client.GetAsync($"{Incomes}/{income.GetProperty("id").GetGuid()}", Ct);
        await CreatedAsync(session.Client.PostAsJsonAsync(Expenses, await ExpenseAsync(session.Client, ("notes", Secret)), Ct));

        Assert.NotEmpty(sink.Entries);
        Assert.All(sink.Entries, entry => Assert.DoesNotContain(Secret, entry, StringComparison.Ordinal));
    }

    /// <summary>Keeps every log entry: the message, its structured values and the exception.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> fields
                    ? string.Join(";", fields.Select(f => $"{f.Key}={f.Value}"))
                    : string.Empty;
                owner.Entries.Enqueue($"{category}|{formatter(state, exception)}|{values}|{exception}");
            }
        }
    }
}
