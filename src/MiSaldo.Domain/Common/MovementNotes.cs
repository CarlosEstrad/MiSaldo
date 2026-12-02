namespace MiSaldo.Domain.Common;

/// <summary>
/// The optional free-text notes of an income or an expense (RF-ING-01,
/// RF-GAS-01). Blank notes are stored as none; longer than
/// <see cref="MaxLength"/> is rejected.
/// </summary>
public static class MovementNotes
{
    public const int MaxLength = 500;

    /// <summary>The notes trimmed, or null when they are blank.</summary>
    public static string? Normalize(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return null;
        }

        var trimmed = notes.Trim();
        if (trimmed.Length > MaxLength)
        {
            throw new ArgumentException($"Notes can have at most {MaxLength} characters.", nameof(notes));
        }

        return trimmed;
    }
}
