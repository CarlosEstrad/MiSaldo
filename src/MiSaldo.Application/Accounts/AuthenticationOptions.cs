namespace MiSaldo.Application.Accounts;

/// <summary>Settings for login lockout, password reset and email change (RF-AUT-06, RF-AUT-07, RF-PER-03).</summary>
public sealed record AuthenticationOptions
{
    /// <summary>Consecutive failed logins that lock the account.</summary>
    public int MaxFailedLoginAttempts { get; init; } = 5;

    /// <summary>How long a locked account stays locked.</summary>
    public TimeSpan LockoutDuration { get; init; } = TimeSpan.FromMinutes(15);

    public TimeSpan PasswordResetTokenLifetime { get; init; } = TimeSpan.FromHours(1);

    /// <summary>How long the link that confirms a new email works (spec 07, design H12).</summary>
    public TimeSpan EmailChangeTokenLifetime { get; init; } = TimeSpan.FromHours(24);
}
