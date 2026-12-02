using System.Text.RegularExpressions;
using MiSaldo.Domain.Accounts;
namespace MiSaldo.Application.Common;

/// <summary>
/// Checks time zones against the system's zone database (tzdata on Linux, ICU
/// on Windows), so only real IANA identifiers such as <c>Europe/Madrid</c> are
/// stored (RF-CFG-04, design H1). Windows names ("Pacific Standard Time") are
/// refused: the stored value must mean the same on every host.
/// </summary>
public static partial class TimeZones
{
    public const string InvalidCode = "settings.invalid_time_zone";

    /// <summary>The system's identifier for <paramref name="timeZone"/> when it is a known IANA zone; null otherwise.</summary>
    public static string? Resolve(string? timeZone)
    {
        var id = timeZone?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > UserSettings.MaxTimeZoneLength || !IanaShape().IsMatch(id))
        {
            return null;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) && zone.HasIanaId ? zone.Id : null;
    }

    /// <summary>The zone for <paramref name="timeZone"/> when it is a known IANA zone; null otherwise.</summary>
    public static TimeZoneInfo? Find(string? timeZone) =>
        Resolve(timeZone) is { } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;

    /// <summary>
    /// Fails startup when the host cannot resolve the default zone: without a
    /// zone database every user's "today" would be wrong (design H1).
    /// </summary>
    public static void EnsureAvailable()
    {
        if (Resolve(UserSettings.DefaultTimeZone) is null)
        {
            throw new InvalidOperationException(
                $"The time zone '{UserSettings.DefaultTimeZone}' cannot be resolved. Install the system time zone database (tzdata).");
        }
    }

    // Area/Location parts of letters, digits, '_', '+' and '-': no spaces, dots or path tricks.
    [GeneratedRegex("^[A-Za-z0-9_+-]+(/[A-Za-z0-9_+-]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex IanaShape();
}
