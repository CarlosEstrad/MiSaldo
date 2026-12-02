namespace MiSaldo.Domain.Accounts;

/// <summary>
/// How the client shows dates (RF-CFG-04). The API always uses ISO 8601; this
/// is only a display preference (RNF-I18-01).
/// </summary>
public enum DateFormatPreference
{
    /// <summary>31/12/2026.</summary>
    DayMonthYear,

    /// <summary>12/31/2026.</summary>
    MonthDayYear,

    /// <summary>2026-12-31.</summary>
    YearMonthDay,
}
