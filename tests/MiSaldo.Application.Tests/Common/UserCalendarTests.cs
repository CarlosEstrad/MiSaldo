using MiSaldo.Application.Abstractions;
using MiSaldo.Application.Accounts;
using MiSaldo.Application.Common;
using MiSaldo.Domain.Accounts;
using MiSaldo.Domain.Common;
using MiSaldo.Domain.Periods;
using Xunit;
namespace MiSaldo.Application.Tests.Common;

/// <summary>Spec 07, task 3: "today" is the date in the user's zone.</summary>
public class UserCalendarTests
{
    // 04:30 UTC on 2026-03-10: still the 9th in Bogotá (UTC-5), already the 10th in Madrid (UTC+1).
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 4, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly March9 = new(2026, 3, 9);
    private static readonly DateOnly March10 = new(2026, 3, 10);

    private static UserSettings SettingsIn(string zone) => new(
        Guid.NewGuid(), Guid.NewGuid(), Currency.Cop, "es", ThemePreference.System, PeriodType.Monthly, new PeriodSettings(), timeZone: zone);

    private static UserCalendar Calendar(UserSettings? settings, FixedClock? clock = null)
    {
        var users = new SettingsOnlyUsers(settings);
        return new UserCalendar(clock ?? new FixedClock(Now), users, new FixedUser(settings?.UserId), new RegistrationOptions());
    }

    [Theory]
    [InlineData("America/Bogota", 2026, 3, 9)]
    [InlineData("Europe/Madrid", 2026, 3, 10)]
    [InlineData("Asia/Tokyo", 2026, 3, 10)]
    [InlineData("Pacific/Honolulu", 2026, 3, 9)]
    public void Today_is_the_date_in_the_users_zone(string zone, int year, int month, int day)
    {
        var settings = SettingsIn(zone);
        Assert.Equal(new DateOnly(year, month, day), Calendar(settings).TodayFor(settings));
    }

    [Fact]
    public void A_period_ending_yesterday_in_madrid_is_still_active_in_bogota()
    {
        var period = new FinancialPeriod(Guid.NewGuid(), PeriodType.Monthly, new DateOnly(2026, 2, 10), March9, true);
        var bogota = SettingsIn("America/Bogota");
        var madrid = SettingsIn("Europe/Madrid");

        Assert.Equal(PeriodStatus.Active, period.StatusOn(Calendar(bogota).TodayFor(bogota)));
        Assert.Equal(PeriodStatus.Overdue, period.StatusOn(Calendar(madrid).TodayFor(madrid)));
    }

    [Fact]
    public async Task Today_reads_the_current_users_settings_once_per_request()
    {
        var settings = SettingsIn("Europe/Madrid");
        var users = new SettingsOnlyUsers(settings);
        var calendar = new UserCalendar(new FixedClock(Now), users, new FixedUser(settings.UserId), new RegistrationOptions());

        Assert.Equal(March10, await calendar.TodayAsync(TestContext.Current.CancellationToken));
        Assert.Equal(March10, await calendar.TodayAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, users.Reads);
    }

    [Fact]
    public async Task Without_a_user_today_is_in_the_launch_zone()
    {
        var calendar = new UserCalendar(new FixedClock(Now), new SettingsOnlyUsers(null), new FixedUser(null), new RegistrationOptions());

        Assert.Equal(March9, await calendar.TodayAsync(TestContext.Current.CancellationToken));
        Assert.Equal(March9, calendar.TodayFor(null));
    }

    [Fact]
    public void A_zone_the_host_does_not_know_falls_back_to_the_launch_zone()
    {
        var settings = SettingsIn("Mars/Olympus_Mons");
        Assert.Equal(March9, Calendar(settings).TodayFor(settings));
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; } = now;

        public DateOnly Today(TimeZoneInfo timeZone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(UtcNow, timeZone).DateTime);
    }

    private sealed class FixedUser(Guid? userId) : ICurrentUserAccessor
    {
        public Guid? UserId { get; } = userId;
    }

    /// <summary>A user repository that only knows one user's settings and counts the reads.</summary>
    private sealed class SettingsOnlyUsers(UserSettings? settings) : IUserRepository
    {
        public int Reads { get; private set; }

        public Task<UserSettings?> GetSettingsAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(settings?.UserId == userId ? settings : null);
        }

        public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UserProfile?> GetProfileByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<User?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UserProfile?> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Add(User user) => throw new NotSupportedException();

        public void Add(UserProfile profile) => throw new NotSupportedException();

        public void Add(UserSettings settings) => throw new NotSupportedException();

        public void Add(ConsentRecord consent) => throw new NotSupportedException();
    }
}
