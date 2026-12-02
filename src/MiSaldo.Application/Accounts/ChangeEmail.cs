using MiSaldo.Application.Abstractions;
using MiSaldo.Application.Common;
using MiSaldo.Domain.Accounts;
namespace MiSaldo.Application.Accounts;

public sealed record RequestEmailChangeCommand(string NewEmail, string CurrentPassword)
{
    public override string ToString() => Redaction.Of(nameof(RequestEmailChangeCommand));
}

public sealed record ConfirmEmailChangeCommand(string Token)
{
    public override string ToString() => Redaction.Of(nameof(ConfirmEmailChangeCommand));
}

/// <summary>
/// Asks to change the signed-in user's email (RF-PER-03, spec 07 R3). The
/// current password proves it is the owner; a wrong one counts as a failed
/// sign-in (R3.2). A valid request replaces any pending one (R3.7) and always
/// tells the current address (R3.3). The link goes to the new address only when
/// that address is free, and the answer is the same either way (R3.5, design
/// H8). The email does not change until the link is confirmed (R3.4).
/// </summary>
public sealed class RequestEmailChangeHandler
{
    public const string InvalidEmailCode = "email_change.invalid_email";

    private readonly IUserRepository _users;
    private readonly IAuthRepository _auth;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokens;
    private readonly IClock _clock;
    private readonly IAccountNotifier _notifier;
    private readonly AuthenticationOptions _options;
    private readonly ICurrentUserAccessor _currentUser;

    public RequestEmailChangeHandler(
        IUserRepository users,
        IAuthRepository auth,
        IUnitOfWork unitOfWork,
        IPasswordHasher passwordHasher,
        ITokenService tokens,
        IClock clock,
        IAccountNotifier notifier,
        AuthenticationOptions options,
        ICurrentUserAccessor currentUser)
    {
        _users = users;
        _auth = auth;
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _tokens = tokens;
        _clock = clock;
        _notifier = notifier;
        _options = options;
        _currentUser = currentUser;
    }

    public async Task<Result> HandleAsync(RequestEmailChangeCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (_currentUser.UserId is not { } userId)
        {
            return Result.Failure(CurrentUserErrors.NoUser);
        }

        var profile = await _users.GetProfileAsync(userId, cancellationToken);
        var credential = await _auth.GetCredentialAsync(userId, cancellationToken);
        if (profile is null || credential is null)
        {
            return Result.Failure(CurrentUserErrors.NoUser);
        }

        // Same answer as a failed sign-in, and the same lockout (R3.2, RF-AUT-07).
        var invalidCredentials = Result.Failure(Error.Unauthorized(
            LoginHandler.InvalidCredentialsCode,
            "The email or password is incorrect, or the account is temporarily locked. Try again later."));
        var now = _clock.UtcNow;
        if (credential.IsLocked(now))
        {
            return invalidCredentials;
        }

        if (string.IsNullOrEmpty(command.CurrentPassword) || !_passwordHasher.Verify(credential.PasswordHash, command.CurrentPassword))
        {
            credential.RegisterFailedLogin(now, _options.MaxFailedLoginAttempts, _options.LockoutDuration);
            await SaveIgnoringRacesAsync(cancellationToken);
            return invalidCredentials;
        }

        if (!RegistrationValidator.IsPlausibleEmail(command.NewEmail)
            || RegistrationValidator.NormalizeEmail(command.NewEmail) == profile.Email)
        {
            return Result.Failure(Error.Validation(InvalidEmailCode, "The new email is not valid or is the current one."));
        }

        var newEmail = RegistrationValidator.NormalizeEmail(command.NewEmail);
        credential.RegisterSuccessfulLogin();

        // Only the newest request can be confirmed (R3.7).
        foreach (var pending in await _auth.ListUsableOneTimeTokensAsync(userId, OneTimeTokenPurpose.EmailChange, now, cancellationToken))
        {
            pending.Consume(now);
        }

        // A taken address gets no link: its owner would get an email that cannot work (design H8).
        OpaqueToken? token = null;
        var expiresAt = now + _options.EmailChangeTokenLifetime;
        if (!await _users.EmailExistsAsync(newEmail, cancellationToken))
        {
            token = _tokens.CreateOpaqueToken();
            _auth.Add(new OneTimeToken(Guid.NewGuid(), userId, OneTimeTokenPurpose.EmailChange, token.Hash, now, expiresAt, newEmail));
        }

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // A parallel request replaced the same pending change first; it sends the emails.
            return Result.Success();
        }

        var settings = await _users.GetSettingsAsync(userId, cancellationToken);
        var language = RegistrationValidator.NormalizeLanguage(settings?.Language) ?? RegistrationOptions.FallbackLanguage;
        await _notifier.SendEmailChangeNoticeAsync(
            new AccountNoticeMessage(userId, profile.Email, language, EmailMask.Mask(newEmail)), cancellationToken);
        if (token is not null)
        {
            await _notifier.SendEmailChangeConfirmationAsync(
                new AccountTokenMessage(userId, newEmail, token.Value, language, expiresAt), cancellationToken);
        }

        return Result.Success();
    }

    private async Task SaveIgnoringRacesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // A parallel attempt updated the counter first; the answer is the same.
        }
    }
}

/// <summary>
/// Confirms an email change with the link sent to the new address (RF-PER-03,
/// spec 07 R3.6). The new email becomes the account's, verified, and every
/// session is closed: the user signs in again with it (design H9). A used,
/// expired or replaced link, or an address another account took in the
/// meantime, all get the same answer (R3.5, design H10).
/// </summary>
public sealed class ConfirmEmailChangeHandler
{
    public const string InvalidTokenCode = "email_change.invalid_token";

    private readonly IUserRepository _users;
    private readonly IAuthRepository _auth;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITokenService _tokens;
    private readonly IClock _clock;

    public ConfirmEmailChangeHandler(
        IUserRepository users, IAuthRepository auth, IUnitOfWork unitOfWork, ITokenService tokens, IClock clock)
    {
        _users = users;
        _auth = auth;
        _unitOfWork = unitOfWork;
        _tokens = tokens;
        _clock = clock;
    }

    public async Task<Result> HandleAsync(ConfirmEmailChangeCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var invalid = Result.Failure(Error.Validation(InvalidTokenCode, "The confirmation link is invalid or has expired."));
        if (string.IsNullOrWhiteSpace(command.Token))
        {
            return invalid;
        }

        var now = _clock.UtcNow;
        var token = await _auth.GetOneTimeTokenAsync(
            _tokens.HashToken(command.Token.Trim()), OneTimeTokenPurpose.EmailChange, cancellationToken);
        if (token is not { NewEmail: { } newEmail } || !token.IsUsable(now))
        {
            return invalid;
        }

        var profile = await _users.GetProfileAsync(token.UserId, cancellationToken);
        var credential = await _auth.GetCredentialAsync(token.UserId, cancellationToken);
        if (profile is null || credential is null)
        {
            return invalid;
        }

        token.Consume(now);

        // Another account took the address after the request: the link is spent, nothing changes.
        if (await _users.EmailExistsAsync(newEmail, cancellationToken))
        {
            await SaveAsync(cancellationToken);
            return invalid;
        }

        profile.ChangeEmail(newEmail);
        credential.MarkEmailVerified();
        foreach (var session in await _auth.ListActiveRefreshTokensAsync(token.UserId, now, cancellationToken))
        {
            session.Revoke(now);
        }

        return await SaveAsync(cancellationToken) ? Result.Success() : invalid;
    }

    // False when a parallel request used the same link, or the address was taken at the very last moment.
    private async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (ConcurrencyConflictException)
        {
            return false;
        }
        catch (DuplicateKeyException)
        {
            _unitOfWork.Discard();
            return false;
        }
    }
}
