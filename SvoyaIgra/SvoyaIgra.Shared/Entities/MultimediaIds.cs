namespace SvoyaIgra.Shared.Entities;

/// <summary>The Id of the media of a question: the name of their folder.</summary>
public static class MultimediaIds
{
    /// <summary>A question without media.</summary>
    public const string Empty = "00000000-0000-0000-0000-000000000000";

    /// <summary>S3 keys are case-sensitive: Ids are stored and looked up in lower case.</summary>
    public static string Normalize(string multimediaId) => multimediaId.Trim().ToLowerInvariant();

    public static bool IsEmpty(string? multimediaId) =>
        string.IsNullOrWhiteSpace(multimediaId) || Guid.TryParse(multimediaId, out var id) && id == Guid.Empty;
}
