using System.ComponentModel.DataAnnotations;
using MiSaldo.Api.Common;
using MiSaldo.Application.Accounts;
using MiSaldo.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace MiSaldo.Api.Auth;

/// <summary>Body of <c>POST /auth/email-change</c>.</summary>
public sealed record EmailChangeRequest([Required] string NewEmail, [Required] string CurrentPassword)
{
    public override string ToString() => Redaction.Of(nameof(EmailChangeRequest));
}

/// <summary>Body of <c>POST /auth/email-change/confirm</c>.</summary>
public sealed record ConfirmEmailChangeRequest([Required] string Token)
{
    public override string ToString() => Redaction.Of(nameof(ConfirmEmailChangeRequest));
}

/// <summary>
/// Changing the account's email (RF-PER-03, spec 07). A separate controller,
/// because <see cref="AuthController"/> is anonymous as a whole and asking for
/// a change needs a session. Under <c>/auth</c>, both endpoints get the strict
/// rate limit.
/// </summary>
[Route($"{ApiRoutes.V1}/auth/email-change")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EmailChangeController : ApiControllerBase
{
    /// <summary>
    /// Asks to change the email. Always 202 when the password is right, whether
    /// or not the new address is free; a wrong password is the sign-in 401.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Ask(
        EmailChangeRequest request, [FromServices] RequestEmailChangeHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new RequestEmailChangeCommand(request.NewEmail, request.CurrentPassword), cancellationToken);
        return result.IsSuccess ? Accepted() : Failure(result.Error!);
    }

    /// <summary>
    /// Confirms the change with the link sent to the new address. Anonymous:
    /// the link may be opened on another device. Every session is closed.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("confirm")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Confirm(
        ConfirmEmailChangeRequest request, [FromServices] ConfirmEmailChangeHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new ConfirmEmailChangeCommand(request.Token), cancellationToken);
        if (result.IsFailure)
        {
            return Failure(result.Error!);
        }

        // The sessions are revoked; this browser's cookie goes too.
        RefreshCookie.Delete(Response);
        return NoContent();
    }
}
