using Npgsql;
using Xunit;
namespace MiSaldo.Infrastructure.Tests;

/// <summary>
/// Spec 06, task 2 (🐳): the migrations create the per-user date indexes the
/// dashboard reads through (RNF-REN-01, RNF-DAT-08). Needs Docker running.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class DashboardIndexTests
{
    private readonly PostgresFixture _fixture;

    public DashboardIndexTests(PostgresFixture fixture) => _fixture = fixture;

    [Theory]
    [InlineData("income_transactions", "IX_income_transactions_UserId_Date", "\"UserId\", \"Date\"")]
    [InlineData("income_transactions", "IX_income_transactions_UserId_ReceivedDate", "\"UserId\", \"ReceivedDate\"")]
    [InlineData("expenses", "IX_expenses_UserId_Date", "\"UserId\", \"Date\"")]
    [InlineData("expense_payments", "IX_expense_payments_UserId_Date", "\"UserId\", \"Date\"")]
    public async Task Each_movement_table_has_a_user_and_date_index(string table, string index, string columns)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' AND tablename = @table AND indexname = @index",
            connection);
        command.Parameters.AddWithValue("table", table);
        command.Parameters.AddWithValue("index", index);

        var definition = await command.ExecuteScalarAsync(ct) as string;

        Assert.NotNull(definition);
        // The user comes first, so one user's rows in a date range are a single index range.
        Assert.EndsWith($"({columns})", definition, StringComparison.Ordinal);
    }
}
