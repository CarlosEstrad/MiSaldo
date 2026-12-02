using MiSaldo.Application.Common;
namespace MiSaldo.Application.Abstractions;

/// <summary>
/// A single-use token to deliver to the account owner (verification, reset or
/// email change), with the language of the email and the moment the link stops
/// working. For an email change, <see cref="Email"/> is the new address.
/// </summary>
public sealed record AccountTokenMessage(Guid UserId, string Email, string Token, string Language, DateTimeOffset ExpiresAt)
{
    public override string ToString() => Redaction.Of(nameof(AccountTokenMessage));
}

/// <summary>
/// A notice to the current address that someone asked to change it (spec 07,
/// R3.3). It carries no link, and the new address only masked
/// (<c>a***@gmail.com</c>, design H11), so the notice never reveals it in full.
/// </summary>
public sealed record AccountNoticeMessage(Guid UserId, string Email, string Language, string MaskedNewEmail)
{
    public override string ToString() => Redaction.Of(nameof(AccountNoticeMessage));
}

/// <summary>
/// Delivers account messages such as the email verification and password reset
/// tokens. Real email (Amazon SES) arrives in a later phase; until then a
/// development implementation exposes the token through a controlled channel so
/// the flow can be tested. Implementations must never log the token
/// (RNF-SEG-10).
/// </summary>
public interface IAccountNotifier
{
    Task SendEmailVerificationAsync(AccountTokenMessage message, CancellationToken cancellationToken = default);

    Task SendPasswordResetAsync(AccountTokenMessage message, CancellationToken cancellationToken = default);

    /// <summary>Sends the link that confirms a new address to that new address (RF-PER-03).</summary>
    Task SendEmailChangeConfirmationAsync(AccountTokenMessage message, CancellationToken cancellationToken = default);

    /// <summary>Tells the current address that a change to another one was asked for (spec 07, R3.3).</summary>
    Task SendEmailChangeNoticeAsync(AccountNoticeMessage message, CancellationToken cancellationToken = default);
}
