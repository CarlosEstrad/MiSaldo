using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MiSaldo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DashboardIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_income_transactions_UserId_Date",
                table: "income_transactions",
                columns: new[] { "UserId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_income_transactions_UserId_ReceivedDate",
                table: "income_transactions",
                columns: new[] { "UserId", "ReceivedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_expenses_UserId_Date",
                table: "expenses",
                columns: new[] { "UserId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_expense_payments_UserId_Date",
                table: "expense_payments",
                columns: new[] { "UserId", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_income_transactions_UserId_Date",
                table: "income_transactions");

            migrationBuilder.DropIndex(
                name: "IX_income_transactions_UserId_ReceivedDate",
                table: "income_transactions");

            migrationBuilder.DropIndex(
                name: "IX_expenses_UserId_Date",
                table: "expenses");

            migrationBuilder.DropIndex(
                name: "IX_expense_payments_UserId_Date",
                table: "expense_payments");
        }
    }
}
