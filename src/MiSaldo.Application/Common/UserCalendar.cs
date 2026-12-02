using MiSaldo.Application.Abstractions;
using MiSaldo.Application.Accounts;
using MiSaldo.Domain.Accounts;
namespace MiSaldo.Application.Common;

/// <summary>
/// The current user's "today": the date in the zone stored in their settings,
/// which follows the device they sign in with (spec 07, R1.6, RNF-DAT-06).
/// One per request: the settings are read at most once. Without a user, or
/// with a zone the host cannot resolve, it falls back to the launch zone.
/// </summary>
public sealed class UserCalendar
{
    private readonly IClock _clock;
    private readonly IUserRepository _users;
    private readonly ICurrentUserAccessor _currentUser;
    private readonly RegistrationOptions _options;
    private DateOnly? _today;

    public UserCalendar(IClock clock, IUserRepository users, ICurrentUserAccessor currentUser, RegistrationOptions options)
    {
        _clock = clock;
        _users = users;
        _currentUser = currentUser;
        _options = options;
    }

    /// <summary>Today for these settings, without reading them again.</summary>
    public DateOnly TodayFor(UserSettings? settings) => _clock.Today(ZoneOf(settings));

    /// <summary>Today for the current user, reading their settings the first time it is asked.</summary>
    public async Task<DateOnly> TodayAsync(CancellationToken cancellationToken = default)
    {
        if (_today is { } today)
        {
            return today;
        }

        var settings = _currentUser.UserId is { } userId
            ? await _users.GetSettingsAsync(userId, cancellationToken)
            : null;
        _today = TodayFor(settings);
        return _today.Value;
    }

    private TimeZoneInfo ZoneOf(UserSettings? settings) =>
        TimeZones.Find(settings?.TimeZone) ?? _options.TimeZone;
}
