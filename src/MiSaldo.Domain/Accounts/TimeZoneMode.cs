namespace MiSaldo.Domain.Accounts;

/// <summary>Where the user's time zone comes from (RF-CFG-04).</summary>
public enum TimeZoneMode
{
    /// <summary>The zone of the device the user registers or signs in with; each sign-in updates it.</summary>
    Automatic,

    /// <summary>A zone the user chose by hand; sign-ins do not change it.</summary>
    Manual,
}
