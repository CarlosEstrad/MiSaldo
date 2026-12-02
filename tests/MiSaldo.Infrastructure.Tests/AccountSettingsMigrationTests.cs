using MiSaldo.Domain.Accounts;
using MiSaldo.Domain.Incomes;
using MiSaldo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;
namespace MiSaldo.Infrastructure.Tests;

/// <summary>
/// Spec 07, task 1 (🐳): rows stored before the <c>AccountSettingsAndNotes</c>
/// migration get valid values for the new columns: Colombia's zone following
/// the device, day/month/year dates and the "Other" income type. A separate
/// database is migrated up to the migration before, filled, then migrated to
/// the latest. Needs Docker running.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class AccountSettingsMigrationTests
{
    private const string MigrationBefore = "20261130194147_DashboardIndexes";

    private readonly PostgresFixture _fixture;

    public AccountSettingsMigrationTests(PostgresFixture fixture) => _fixture = fixture;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rows_stored_before_the_migration_get_the_documented_defaults()
    {
        var database = $"migration_check_{Guid.NewGuid():N}";
        await ExecuteAsync(_fixture.OwnerConnectionString, $"CREATE DATABASE {database};");
        var connectionString = new NpgsqlConnectionStringBuilder(_fixture.OwnerConnectionString) { Database = database }.ConnectionString;

        var userId = Guid.NewGuid();
        var expenseId = Guid.NewGuid();
        try
        {
            await using (var context = Context(connectionString, null))
            {
                await context.GetService<IMigrator>().MigrateAsync(MigrationBefore, Ct);
            }

            // Rows as the schema looked before the migration (the owner is a superuser, so RLS does not stop it).
            await ExecuteAsync(connectionString,
                $"""
                INSERT INTO users ("Id", "ExternalId", "BirthDate", "AccountType", "CreatedAt", "UpdatedAt")
                VALUES ('{userId}', 'local:{userId}', '1990-05-01', 'Standard', now(), now());
                """,
                $"""
                INSERT INTO user_settings ("Id", "UserId", primary_currency, "Language", "Theme", "DefaultPeriodType", "CarryOverEnabled",
                    "PeriodSettings_BiweeklySecondCycleStartDay", "PeriodSettings_MonthlyStartDay", "PeriodSettings_WeekStart")
                VALUES ('{Guid.NewGuid()}', '{userId}', 'COP', 'es', 'System', 'Monthly', true, 16, 1, 'Monday');
                """,
                $"""
                INSERT INTO income_transactions ("Id", "UserId", "Description", "Source", "Status", "Date", "ReceivedDate",
                    value_amount, value_currency, "CreatedAt", "UpdatedAt")
                VALUES ('{Guid.NewGuid()}', '{userId}', 'Salario', 'Empresa', 'Received', '2026-01-15', '2026-01-15', 1000000, 'COP', now(), now());
                """,
                $"""
                INSERT INTO expenses ("Id", "UserId", "Name", "CategoryId", "Type", "Date", budgeted_amount, budgeted_currency, "CreatedAt", "UpdatedAt")
                VALUES ('{expenseId}', '{userId}', 'Arriendo', '{Guid.NewGuid()}', 'Fixed', '2026-01-05', 800000, 'COP', now(), now());
                """);

            await using (var context = Context(connectionString, null))
            {
                await context.Database.MigrateAsync(Ct);
            }

            // Read back through EF, so the stored strings must also be valid enum values.
            await using (var context = Context(connectionString, userId))
            {
                var settings = await context.UserSettings.SingleAsync(s => s.UserId == userId, Ct);
                Assert.Equal("America/Bogota", settings.TimeZone);
                Assert.Equal(TimeZoneMode.Automatic, settings.TimeZoneMode);
                Assert.Equal(DateFormatPreference.DayMonthYear, settings.DateFormat);

                var income = await context.IncomeTransactions.SingleAsync(Ct);
                Assert.Equal(IncomeType.Other, income.Type);
                Assert.Null(income.Notes);

                var expense = await context.Expenses.SingleAsync(e => e.Id == expenseId, Ct);
                Assert.Null(expense.Notes);
            }
        }
        finally
        {
            await ExecuteAsync(_fixture.OwnerConnectionString, $"DROP DATABASE IF EXISTS {database} WITH (FORCE);");
        }
    }

    [Fact]
    public async Task New_values_round_trip_through_the_latest_schema()
    {
        var userId = Guid.NewGuid();
        var incomeId = Guid.NewGuid();
        await using (var context = _fixture.CreateContext(userId))
        {
            context.IncomeTransactions.Add(new IncomeTransaction(
                incomeId, "Honorarios", new Domain.Common.Money(500_000m, Domain.Common.Currency.Cop), new DateOnly(2026, 2, 1),
                "Cliente", IncomeStatus.Planned, type: IncomeType.Fees, notes: "Proyecto web"));
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = _fixture.CreateContext(userId))
        {
            var income = await context.IncomeTransactions.SingleAsync(i => i.Id == incomeId, Ct);
            Assert.Equal(IncomeType.Fees, income.Type);
            Assert.Equal("Proyecto web", income.Notes);
        }
    }

    private static MiSaldoDbContext Context(string connectionString, Guid? userId)
    {
        var currentUser = new TestCurrentUser(userId);
        var options = new DbContextOptionsBuilder<MiSaldoDbContext>().UseNpgsql(connectionString).Options;
        return new MiSaldoDbContext(options, currentUser);
    }

    private static async Task ExecuteAsync(string connectionString, params string[] statements)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(Ct);
        }
    }
}
