using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MiSaldo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountSettingsAndNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The existing rows get the documented defaults (spec 07): Colombia's
            // zone following the device, day/month/year dates and the "Other"
            // income type. EF would fill them with "", which is no valid value.
            migrationBuilder.AddColumn<string>(
                name: "DateFormat",
                table: "user_settings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "DayMonthYear");

            migrationBuilder.AddColumn<string>(
                name: "TimeZone",
                table: "user_settings",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "America/Bogota");

            migrationBuilder.AddColumn<string>(
                name: "TimeZoneMode",
                table: "user_settings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Automatic");

            migrationBuilder.AddColumn<string>(
                name: "NewEmail",
                table: "one_time_tokens",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "income_transactions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Type",
                table: "income_transactions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Other");

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "expenses",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DateFormat",
                table: "user_settings");

            migrationBuilder.DropColumn(
                name: "TimeZone",
                table: "user_settings");

            migrationBuilder.DropColumn(
                name: "TimeZoneMode",
                table: "user_settings");

            migrationBuilder.DropColumn(
                name: "NewEmail",
                table: "one_time_tokens");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "income_transactions");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "income_transactions");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "expenses");
        }
    }
}
