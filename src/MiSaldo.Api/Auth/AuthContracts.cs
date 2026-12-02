using System.ComponentModel.DataAnnotations;
using MiSaldo.Application.Accounts;
using MiSaldo.Application.Common;
namespace MiSaldo.Api.Auth;

/// <summary>Body of <c>POST /auth/register</c> (RF-AUT-01).</summary>
public sealed record RegisterRequest(
    [Required] string Email,
    [Required] string Password,
    [Required] string FullName,
    [Required] DateOnly? BirthDate,
    [Required] string Country,
    string? Gender,
    bool AcceptsPrivacyPolicy,
    bool AcceptsTerms,
    string? Language = null,
    string? TimeZone = null)
{
    public override string ToString() => Redaction.Of(nameof(RegisterRequest));
}

/// <summary>Answer of a successful registration.</summary>
public sealed record RegisterResponse(Guid UserId);

/// <summary>Body of <c>POST /auth/verify-email</c>.</summary>
public sealed record VerifyEmailRequest([Required] string Token)
{
    public override string ToString() => Redaction.Of(nameof(VerifyEmailRequest));
}

/// <summary>Body of <c>POST /auth/resend-verification</c>.</summary>
public sealed record ResendVerificationRequest([Required] string Email)
{
    public override string ToString() => Redaction.Of(nameof(ResendVerificationRequest));
}

/// <summary>Body of <c>POST /auth/login</c>.</summary>
/// <summary>
/// Body of <c>POST /auth/login</c>. <c>timeZone</c> is the IANA zone of the
/// device (in a browser, <c>Intl.DateTimeFormat().resolvedOptions().timeZone</c>);
/// it becomes the user's zone unless they fixed one by hand.
/// </summary>
public sealed record LoginRequest([Required] string Email, [Required] string Password, string? TimeZone = null)
{
    public override string ToString() => Redaction.Of(nameof(LoginRequest));
}

/// <summary>
/// Answer of a successful login or refresh. The refresh token is not here: it
/// travels in the <see cref="RefreshCookie"/> (RNF-SEG-03). The client keeps the
/// access token in memory only. <c>SessionExpiresAt</c> is when the refresh
/// cookie, and with it the session, ends.
/// </summary>
public sealed record SessionResponse(
    Guid UserId,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    DateTimeOffset SessionExpiresAt,
    bool EmailVerified)
{
    public static SessionResponse From(AuthTokens tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        return new SessionResponse(
            tokens.UserId, tokens.AccessToken, tokens.AccessTokenExpiresAt, tokens.RefreshTokenExpiresAt, tokens.EmailVerified);
    }

    public override string ToString() => Redaction.Of(nameof(SessionResponse));
}

/// <summary>Body of <c>POST /auth/forgot-password</c>.</summary>
public sealed record ForgotPasswordRequest([Required] string Email)
{
    public override string ToString() => Redaction.Of(nameof(ForgotPasswordRequest));
}

/// <summary>Body of <c>POST /auth/reset-password</c>.</summary>
public sealed record ResetPasswordRequest([Required] string Token, [Required] string NewPassword)
{
    public override string ToString() => Redaction.Of(nameof(ResetPasswordRequest));
}
