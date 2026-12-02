using MiSaldo.Domain.Accounts;
using MiSaldo.Domain.Common;
using MiSaldo.Domain.Expenses;
using MiSaldo.Domain.Incomes;
using MiSaldo.Domain.Periods;
using Xunit;
namespace MiSaldo.Domain.Tests.Accounts;

/// <summary>Spec 07, task 1: the domain side of the account settings and the movement notes.</summary>
public class AccountSettingsTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    private static UserSettings Settings(string? timeZone = null, TimeZoneMode mode = TimeZoneMode.Automatic) => new(
        Guid.NewGuid(), Guid.NewGuid(), Currency.Cop, "es", ThemePreference.System, PeriodType.Monthly, new PeriodSettings(),
        timeZone: timeZone, timeZoneMode: mode);

    // --- Time zone and date format ---

    [Fact]
    public void New_settings_start_in_colombia_following_the_device_with_day_month_year()
    {
        var settings = Settings();
        Assert.Equal("America/Bogota", settings.TimeZone);
        Assert.Equal(TimeZoneMode.Automatic, settings.TimeZoneMode);
        Assert.Equal(DateFormatPreference.DayMonthYear, settings.DateFormat);
    }

    [Fact]
    public void A_sign_in_updates_the_zone_while_it_follows_the_device()
    {
        var settings = Settings();

        Assert.True(settings.ApplyDeviceTimeZone(" Europe/Madrid "));
        Assert.Equal("Europe/Madrid", settings.TimeZone);
        Assert.False(settings.ApplyDeviceTimeZone("Europe/Madrid"));
    }

    [Fact]
    public void A_fixed_zone_is_kept_on_sign_in_until_the_user_goes_back_to_the_device()
    {
        var settings = Settings();
        settings.FixTimeZone("Asia/Tokyo");

        Assert.Equal(TimeZoneMode.Manual, settings.TimeZoneMode);
        Assert.False(settings.ApplyDeviceTimeZone("Europe/Madrid"));
        Assert.Equal("Asia/Tokyo", settings.TimeZone);

        settings.FollowDeviceTimeZone();
        Assert.Equal(TimeZoneMode.Automatic, settings.TimeZoneMode);
        Assert.Equal("Asia/Tokyo", settings.TimeZone); // kept until the next sign-in
        Assert.True(settings.ApplyDeviceTimeZone("Europe/Madrid"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("America/New York")]
    public void A_zone_that_is_not_an_identifier_is_rejected(string zone)
    {
        var settings = Settings();
        Assert.Throws<ArgumentException>(() => settings.ApplyDeviceTimeZone(zone));
        Assert.Throws<ArgumentException>(() => settings.FixTimeZone(zone));
        Assert.Equal("America/Bogota", settings.TimeZone);
    }

    [Fact]
    public void A_zone_longer_than_the_column_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => Settings().FixTimeZone(new string('a', UserSettings.MaxTimeZoneLength + 1)));
    }

    [Fact]
    public void A_fixed_zone_needs_a_zone()
    {
        Assert.Throws<ArgumentException>(() => Settings(mode: TimeZoneMode.Manual));
        Assert.Equal("Asia/Tokyo", Settings("Asia/Tokyo", TimeZoneMode.Manual).TimeZone);
    }

    [Fact]
    public void The_date_format_can_change()
    {
        var settings = Settings();
        settings.UpdateDateFormat(DateFormatPreference.YearMonthDay);
        Assert.Equal(DateFormatPreference.YearMonthDay, settings.DateFormat);
    }

    // --- Email change ---

    [Fact]
    public void The_profile_email_changes_only_to_a_real_address()
    {
        var profile = new UserProfile(Guid.NewGuid(), Guid.NewGuid(), "Ana", "ana@example.com", "CO");

        profile.ChangeEmail("ana.nueva@example.com");
        Assert.Equal("ana.nueva@example.com", profile.Email);
        Assert.Throws<ArgumentException>(() => profile.ChangeEmail(" "));
    }

    [Fact]
    public void An_email_change_token_carries_the_new_address()
    {
        var token = new OneTimeToken(
            Guid.NewGuid(), Guid.NewGuid(), OneTimeTokenPurpose.EmailChange, "hash", Now, Now.AddHours(24), "nuevo@example.com");
        Assert.Equal("nuevo@example.com", token.NewEmail);
    }

    [Fact]
    public void Only_an_email_change_token_carries_an_address_and_it_always_does()
    {
        Assert.Throws<ArgumentException>(() => new OneTimeToken(
            Guid.NewGuid(), Guid.NewGuid(), OneTimeTokenPurpose.EmailChange, "hash", Now, Now.AddHours(24)));
        Assert.Throws<ArgumentException>(() => new OneTimeToken(
            Guid.NewGuid(), Guid.NewGuid(), OneTimeTokenPurpose.PasswordReset, "hash", Now, Now.AddHours(1), "x@example.com"));
        Assert.Null(new OneTimeToken(
            Guid.NewGuid(), Guid.NewGuid(), OneTimeTokenPurpose.EmailVerification, "hash", Now, Now.AddHours(24)).NewEmail);
    }

    // --- Notes and income type ---

    private static IncomeTransaction Income(IncomeType type = IncomeType.Other, string? notes = null) => new(
        Guid.NewGuid(), "Salario", new Money(1_000_000m, Currency.Cop), new DateOnly(2026, 1, 15), "Empresa",
        IncomeStatus.Planned, type: type, notes: notes);

    [Fact]
    public void An_income_has_a_type_and_optional_notes()
    {
        var income = Income(IncomeType.Salary, "  Quincena de enero  ");
        Assert.Equal(IncomeType.Salary, income.Type);
        Assert.Equal("Quincena de enero", income.Notes);

        income.UpdateDetails(IncomeType.Fees, "   ");
        Assert.Equal(IncomeType.Fees, income.Type);
        Assert.Null(income.Notes);
    }

    [Fact]
    public void An_income_without_a_type_is_other()
    {
        Assert.Equal(IncomeType.Other, Income().Type);
    }

    [Fact]
    public void An_unknown_income_type_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Income((IncomeType)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => Income().UpdateDetails((IncomeType)99, null));
    }

    [Fact]
    public void An_expense_has_optional_notes()
    {
        var expense = new Expense(
            Guid.NewGuid(), "Arriendo", Guid.NewGuid(), new Money(800_000m, Currency.Cop), new DateOnly(2026, 1, 5), ExpenseType.Fixed, "Apartamento");
        Assert.Equal("Apartamento", expense.Notes);

        expense.UpdateNotes(null);
        Assert.Null(expense.Notes);
    }

    [Fact]
    public void Notes_are_limited_to_five_hundred_characters()
    {
        Assert.Equal(new string('a', 500), MovementNotes.Normalize(new string('a', 500)));
        Assert.Throws<ArgumentException>(() => MovementNotes.Normalize(new string('a', 501)));
        Assert.Throws<ArgumentException>(() => Income(notes: new string('a', 501)));
    }
}
