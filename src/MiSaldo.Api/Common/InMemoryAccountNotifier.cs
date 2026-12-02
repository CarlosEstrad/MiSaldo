using System.Collections.Concurrent;
using MiSaldo.Application.Abstractions;

namespace MiSaldo.Api.Common;

/// <summary>
/// Stand-in for real email in development and tests, when no SMTP server is
/// configured. It keeps the latest message of each kind per address in memory
/// so the flows can be exercised, and logs only that a message was issued:
/// never the token (RNF-SEG-10).
/// </summary>
public sealed class InMemoryAccountNotifier : IAccountNotifier
{
    private readonly ConcurrentDictionary<string, AccountTokenMessage> _verifications = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AccountTokenMessage> _resets = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AccountTokenMessage> _emailChanges = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AccountNoticeMessage> _emailChangeNotices = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<InMemoryAccountNotifier> _logger;

    public InMemoryAccountNotifier(ILogger<InMemoryAccountNotifier> logger) => _logger = logger;

    public Task SendEmailVerificationAsync(AccountTokenMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        _verifications[message.Email] = message;
        _logger.LogInformation("Email verification issued for user {UserId}.", message.UserId);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetAsync(AccountTokenMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        _resets[message.Email] = message;
        _logger.LogInformation("Password reset issued for user {UserId}.", message.UserId);
        return Task.CompletedTask;
    }

    public Task SendEmailChangeConfirmationAsync(AccountTokenMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        _emailChanges[message.Email] = message;
        _logger.LogInformation("Email change confirmation issued for user {UserId}.", message.UserId);
        return Task.CompletedTask;
    }

    public Task SendEmailChangeNoticeAsync(AccountNoticeMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        _emailChangeNotices[message.Email] = message;
        _logger.LogInformation("Email change notice issued for user {UserId}.", message.UserId);
        return Task.CompletedTask;
    }

    /// <summary>The latest confirmation sent to the new address <paramref name="newEmail"/>.</summary>
    public AccountTokenMessage? LatestEmailChange(string newEmail) =>
        _emailChanges.TryGetValue(newEmail.Trim(), out var message) ? message : null;

    /// <summary>The latest notice sent to the current address <paramref name="email"/>.</summary>
    public AccountNoticeMessage? LatestEmailChangeNotice(string email) =>
        _emailChangeNotices.TryGetValue(email.Trim(), out var message) ? message : null;

    public AccountTokenMessage? LatestEmailVerification(string email) =>
        _verifications.TryGetValue(email.Trim(), out var message) ? message : null;

    public AccountTokenMessage? LatestPasswordReset(string email) =>
        _resets.TryGetValue(email.Trim(), out var message) ? message : null;
}
