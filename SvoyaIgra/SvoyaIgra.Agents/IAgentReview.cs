using System.ComponentModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Agents;

/// <param name="Round">The round its author meant it for; null: any.</param>
/// <param name="State">"waiting" or "in review".</param>
/// <param name="ToAdvise">Questions without a mark of the reviewer and without an advice.</param>
public sealed record AgentSubmission(Guid Id, string Name, string Lang, int? Round, string State, int Questions, int ToAdvise, IReadOnlyList<int> MissingLevels);

/// <param name="CanBeSeen">By see_submission_picture.</param>
/// <param name="Problem">Why it cannot be had; null: it can.</param>
public sealed record AgentSubmissionFile(MultimediaForEnum Place, string Kind, bool CanBeSeen, string? Problem);

/// <param name="Mark">Of the reviewer: "None", "Good", "Fix", "Fixed" (corrected by its author after Fix) or "Rejected".</param>
/// <param name="EarlierNote">What the reviewer has told its author about this question.</param>
/// <param name="Problems">Why the bank could not take it as it is.</param>
/// <param name="Alike">Questions of the bank and of the bot with the same answer or a similar text.</param>
public sealed record AgentSubmissionQuestion(Guid Id, QuestionType Type, int Level, string Text, string Answer, string Mark, string? EarlierNote, string Version,
    IReadOnlyList<string> Problems, IReadOnlyList<string> Alike, IReadOnlyList<AgentSubmissionFile> Files, bool HasAdvice);

/// <summary>What the question should be; null: that part is right.</summary>
public sealed record AgentCorrection(QuestionType? Type = null, [property: Description("1-5")] int? Level = null, string? Text = null, string? Answer = null);

public sealed record AgentSource([property: Description("The https address of the page")] string Url,
    [property: Description("What the page says, word for word and without omissions, 15-300 characters")] string Quote);

public sealed record AgentClaim(
    [property: Description("Answer: the answer as it was sent is right. OnlyAnswer: no other answer is right too; this is reasoned and needs no sources, but a fact it rests on is a Fact of its own. Fact: another fact of the question")] ClaimKind Kind,
    [property: Description("What is claimed, in one sentence")] string Text,
    [property: Description("Confirmed, or Refuted when the claim is wrong (then the sources say what is right), by two different sites; otherwise Unclear")] ClaimResult Result,
    IReadOnlyList<AgentSource>? Sources = null);

/// <summary>The advice as it was taken: after the program has opened the pages.</summary>
/// <param name="Claims">With what was found: Found, Missing (the page does not say so), NoPage or Unreachable (the page does not open for a program).</param>
public sealed record AgentAdviceTaken(AdviceVerdict Verdict, IReadOnlyList<Claim> Claims);

/// <summary>
/// Questions people have sent to the Telegram bot, for an agent that looks at them first. It only advises: nothing here changes
/// anything in the bot. No names of their authors.
/// </summary>
public interface IAgentReview
{
    /// <summary>False: this PC does not know where the bot is.</summary>
    bool IsConfigured { get; }

    /// <summary>Topics that wait for the reviewer or are with them.</summary>
    Task<IReadOnlyList<AgentSubmission>> ListAsync();

    Task<IReadOnlyList<AgentSubmissionQuestion>> ReadAsync(Guid topicId);

    /// <returns>A JPEG.</returns>
    Task<byte[]> PictureAsync(Guid questionId, MultimediaForEnum place);

    Task<AgentAdviceTaken> AdviseAsync(Guid questionId, string version, AdviceVerdict verdict, string? note, string? forReviewer, AgentCorrection? correction, IReadOnlyList<AgentClaim> claims);

    /// <summary>The same sources with what the pages say; nothing is kept.</summary>
    Task<IReadOnlyList<ClaimSource>> TryAsync(IReadOnlyList<AgentSource> sources);
}

public interface ISourceChecker
{
    /// <summary>The same claims with what the pages say about each quote.</summary>
    Task<IReadOnlyList<Claim>> CheckAsync(IReadOnlyList<Claim> claims);
}
