using Microsoft.EntityFrameworkCore;
using Npgsql;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Sibot;

/// <param name="dbContextFactory">Null: no connection is configured.</param>
public sealed class SibotSource(IDbContextFactory<SibotDbContext>? dbContextFactory) : ISubmissionService
{
    public bool IsConfigured => dbContextFactory != null;

    public async Task<IReadOnlyList<BotTopic>> ReadAsync()
    {
        if (dbContextFactory == null) return [];
        await using var db = await dbContextFactory.CreateDbContextAsync();
        List<SibotTopic> topics;
        try
        {
            topics = await db.Set<SibotTopic>().AsNoTracking().Include(t => t.User).Include(t => t.Questions).ThenInclude(q => q.Review).ToListAsync();
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InsufficientPrivilege)
        {
            throw new BankRuleException($"Таблицы бота не читаются: {e.MessageText}. Нужна база бота с его последней миграцией и права на неё");
        }
        return topics.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Id)
            .Select(t => new BotTopic(t.Id, t.Name, t.Language, t.Difficulty, t.UserId, NameOf(t.User),
                t.Questions.OrderBy(q => q.Difficulty).ThenBy(q => q.CreatedAt).ThenBy(q => q.Id).Select(QuestionOf).ToList())).ToList();
    }

    public async Task DecideAsync(BotQuestion question, SubmissionStatus status, string? note = null, Func<Task>? together = null)
    {
        if (dbContextFactory == null) throw new InvalidOperationException("The bot is not configured");
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var stored = await db.Set<SibotQuestion>().Include(q => q.Review).FirstOrDefaultAsync(q => q.Id == question.Id)
            ?? throw new BankRuleException("Автор удалил этот вопрос в боте");
        if (QuestionOf(stored) != question) throw new BankRuleException("Вопрос в боте изменился, пока он был на экране: посмотрите его ещё раз");

        var review = stored.Review ?? db.Add(new SibotReview { QuestionId = stored.Id }).Entity;
        (review.Status, review.Note, review.NotifiedAt) = (NameOf(status), string.IsNullOrWhiteSpace(note) ? null : note.Trim(), null);
        review.ReviewedAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified); // the column has no time zone
        await db.SaveChangesAsync(); // what cannot be written fails before anything else is done
        if (together != null) await together();
        await transaction.CommitAsync();
    }

    private static BotQuestion QuestionOf(SibotQuestion q) => new(q.Id, TypeOf(q.Type), q.Difficulty, q.Text, q.Answer,
        FileOf(q.MediaPath, MultimediaForEnum.Question, q.MediaFileId), FileOf(q.AnswerMediaPath, MultimediaForEnum.Answer, q.AnswerMediaFileId),
        StatusOf(q.Review), q.Review?.Note, q.Review == null ? null : DateTime.SpecifyKind(q.Review.ReviewedAt, DateTimeKind.Utc));

    private static SubmissionStatus StatusOf(SibotReview? review) => review?.Status switch
    {
        SibotReview.Returned => SubmissionStatus.Returned,
        SibotReview.Approved => SubmissionStatus.Approved,
        SibotReview.Rejected => SubmissionStatus.Rejected,
        SibotReview.Waiting when review.Note != null => SubmissionStatus.Fixed,
        _ => SubmissionStatus.New,
    };

    private static string NameOf(SubmissionStatus status) => status switch
    {
        SubmissionStatus.Returned => SibotReview.Returned,
        SubmissionStatus.Approved => SibotReview.Approved,
        SubmissionStatus.Rejected => SibotReview.Rejected,
        SubmissionStatus.New => SibotReview.Waiting,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Only the bot says that a question was corrected"),
    };

    private static string NameOf(SibotUser user) => new[] { user.Fullname, user.Username }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim() ?? $"Telegram {user.Id}";

    private static QuestionType TypeOf(string type) => type switch
    {
        "picture" => QuestionType.Picture,
        "video" => QuestionType.Video,
        _ => QuestionType.Text,
    };

    /// <summary>
    /// "&lt;id&gt;/Question/question.jpg". Rows from before the bot had S3 begin with "data/multimedia" and have the separators of the machine
    /// that wrote them. The Id is that of the key: in old rows it is not the one of the question.
    /// </summary>
    private static BotFile? FileOf(string? path, MultimediaForEnum place, string? version)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var parts = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        // What is no such key is shown as a file that is not there.
        return parts is [.., var id, _, var name] ? new BotFile(id.ToLowerInvariant(), place, name, version) : new BotFile("", place, path, version);
    }
}
