namespace MiSaldo.Application.Common;

/// <summary>
/// Hides most of an email address so a notice can name it without revealing
/// it: <c>ana.nueva@gmail.com</c> becomes <c>a***@gmail.com</c> (spec 07,
/// design H11). The domain stays, so the owner can still recognize it.
/// </summary>
public static class EmailMask
{
    public static string Mask(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        var trimmed = email.Trim();
        var at = trimmed.LastIndexOf('@');
        if (at <= 0 || at == trimmed.Length - 1)
        {
            return "***";
        }

        return $"{trimmed[0]}***{trimmed[at..]}";
    }
}
