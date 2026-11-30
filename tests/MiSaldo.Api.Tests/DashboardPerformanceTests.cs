using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using MiSaldo.Domain.Common;
using MiSaldo.Domain.Expenses;
using MiSaldo.Domain.Incomes;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace MiSaldo.Api.Tests;

/// <summary>
/// Spec 06, task 7 (🐳): with the reference volume of the SRS, 10.000 movements
/// for one user over two years, the dashboard answers in less than 2 s at the
/// 95th percentile (RNF-REN-01). Measured over HTTP, through the whole pipeline
/// (authentication, RLS, engine, JSON). Needs Docker running.
/// </summary>
[Collection(nameof(ApiDatabaseCollection))]
[Trait("Category", "Performance")]
public sealed class DashboardPerformanceTests : IDisposable
{
    private const int Incomes = 5_000;
    private const int ExpensesWithOnePayment = 2_500; // 2.500 expenses + 2.500 payments
    private const int Movements = Incomes + (2 * ExpensesWithOnePayment);
    private const int WarmUp = 3;
    private const int Samples = 30;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    private readonly ApiTestHost _host;
    private readonly ITestOutputHelper _output;

    public DashboardPerformanceTests(ApiPostgresFixture database, ITestOutputHelper output)
    {
        _host = new ApiTestHost(database);
        _output = output;
    }

    public void Dispose() => _host.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));

    [Fact]
    public async Task The_dashboard_answers_in_under_two_seconds_with_ten_thousand_movements()
    {
        Assert.Equal(10_000, Movements);
        using var session = await _host.SignInAsync();
        Assert.Equal(HttpStatusCode.Created, (await session.Client.PostAsJsonAsync("/api/v1/periods", new { }, Ct)).StatusCode);

        var seeding = Stopwatch.StartNew();
        await SeedAsync(session.UserId);
        _output.WriteLine($"Seeded {Movements} movements in {seeding.Elapsed.TotalSeconds:F1} s.");

        var month = new DateOnly(Today.Year, Today.Month, 1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var categoryId = (await ApiTestHost.ReadAsync(await session.Client.GetAsync("/api/v1/categories", Ct)))[0].GetProperty("id").GetGuid();
        var scopes = new (string Name, string Query)[]
        {
            ("current period", string.Empty),
            ("month", $"?month={month}"),
            ("previous year", $"?year={Today.Year - 1}"),
            ("previous year, one category", $"?year={Today.Year - 1}&categoryId={categoryId}"),
        };

        // The previous year really carries half the movements: the check is not run on an empty range.
        var full = await ApiTestHost.ReadAsync(await session.Client.GetAsync($"/api/v1/dashboard?year={Today.Year - 1}", Ct));
        Assert.True(full.GetProperty("annual").GetProperty("hasData").GetBoolean());
        Assert.True(full.GetProperty("byCategory").GetProperty("items").GetArrayLength() >= 5);

        foreach (var (name, query) in scopes)
        {
            var p95 = await Percentile95Async(session.Client, "/api/v1/dashboard" + query);
            _output.WriteLine($"{name}: p95 {p95.TotalMilliseconds:F0} ms over {Samples} reads.");
            Assert.True(p95 < Limit, $"{name}: p95 was {p95.TotalMilliseconds:F0} ms, the limit is {Limit.TotalMilliseconds:F0} ms (RNF-REN-01).");
        }
    }

    private static async Task<TimeSpan> Percentile95Async(HttpClient client, string path)
    {
        for (var i = 0; i < WarmUp; i++)
        {
            (await client.GetAsync(path, Ct)).EnsureSuccessStatusCode();
        }

        var times = new List<TimeSpan>(Samples);
        for (var i = 0; i < Samples; i++)
        {
            var watch = Stopwatch.StartNew();
            var response = await client.GetAsync(path, Ct);
            await response.Content.ReadAsByteArrayAsync(Ct);
            watch.Stop();
            response.EnsureSuccessStatusCode();
            times.Add(watch.Elapsed);
        }

        times.Sort();
        return times[(int)Math.Ceiling(0.95 * times.Count) - 1];
    }

    /// <summary>
    /// 5.000 received incomes and 2.500 expenses with one payment each, spread
    /// day by day over the two years before today, across the user's categories.
    /// Stored as the user, so RLS and the auditing interceptor run as in the API.
    /// </summary>
    private async Task SeedAsync(Guid userId)
    {
        List<Guid> categories;
        await using (var db = _host.DbAs(userId))
        {
            categories = await db.ExpenseCategories.Select(c => c.Id).ToListAsync(Ct);
        }

        var cop = Currency.Cop;
        DateOnly DayBack(int i) => Today.AddDays(-1 - (i % 730));

        const int Batch = 1_000;
        for (var start = 0; start < Incomes; start += Batch)
        {
            await using var db = _host.DbAs(userId);
            for (var i = start; i < Math.Min(start + Batch, Incomes); i++)
            {
                var day = DayBack(i);
                db.IncomeTransactions.Add(new IncomeTransaction(
                    Guid.NewGuid(), $"Ingreso {i}", new Money(10_000m + i, cop), day, "Empresa", IncomeStatus.Received, day));
            }

            await db.SaveChangesAsync(Ct);
        }

        for (var start = 0; start < ExpensesWithOnePayment; start += Batch / 2)
        {
            await using var db = _host.DbAs(userId);
            for (var i = start; i < Math.Min(start + (Batch / 2), ExpensesWithOnePayment); i++)
            {
                var day = DayBack(i * 3);
                var expense = new Expense(
                    Guid.NewGuid(), $"Gasto {i}", categories[i % categories.Count], new Money(20_000m + i, cop), day, ExpenseType.Variable);
                // Part paid, so every category also keeps an outstanding obligation.
                expense.AddPayment(new ExpensePayment(Guid.NewGuid(), new Money(15_000m, cop), day));
                db.Expenses.Add(expense);
            }

            await db.SaveChangesAsync(Ct);
        }
    }
}
