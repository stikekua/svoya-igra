using System.Text.Json;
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
            topics = await db.Set<SibotTopic>().AsNoTracking().Where(t => t.Status != SibotTopic.Draft).Include(t => t.User).Include(t => t.Questions).ThenInclude(q => q.Review).ToListAsync();
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn or PostgresErrorCodes.InsufficientPrivilege)
        {
            throw new BankRuleException($"Таблицы бота не читаются: {e.MessageText}. Нужна база бота с его последней миграцией и права на неё");
        }
        return topics.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Id)
            .Select(t => new BotTopic(t.Id, t.Name, t.Language, t.Difficulty, t.UserId, NameOf(t.User), StateOf(t.Status), t.StatusAt, t.StatusNote,
                t.Questions.OrderBy(q => q.Difficulty).ThenBy(q => q.CreatedAt).ThenBy(q => q.Id).Select(QuestionOf).ToList())).ToList();
    }

    public Task MoveAsync(BotTopic topic, TopicState to, string? note = null, Func<Task>? together = null) => WithTopicAsync(topic, to, async (db, now) =>
    {
        // Another window may have marked something: what it said must not be passed over.
        if (topic.State == TopicState.InReview)
        {
            var stored = await db.Set<SibotQuestion>().AsNoTracking().Include(q => q.Review).Where(q => q.TopicId == topic.Id).ToListAsync();
            if (!stored.Select(QuestionOf).ToHashSet().SetEquals(topic.Questions)) throw new BankRuleException("Отметки этой темы изменились в другом окне: посмотрите её ещё раз");
        }
        // A note of the last round stays for the reviewer until there is another one.
        if (to is TopicState.Returned or TopicState.Accepted)
        {
            note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            await db.Set<SibotTopic>().Where(t => t.Id == topic.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.StatusNote, note));
        }
        await db.Set<SibotTopic>().Where(t => t.Id == topic.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.StatusAt, now).SetProperty(t => t.NotifiedAt, (DateTime?)null));
        if (together != null) await together();
    });

    public Task MarkAsync(BotTopic topic, Guid questionId, QuestionMark mark, string? note = null, Correction? correction = null) =>
        topic.State != TopicState.InReview ? throw new BankRuleException("Сначала возьмите тему на ревизию") : WithTopicAsync(topic, TopicState.InReview, async (db, now) =>
        {
            var review = await db.Set<SibotReview>().FirstOrDefaultAsync(r => r.QuestionId == questionId) ?? db.Add(new SibotReview { QuestionId = questionId }).Entity;
            (review.Mark, review.Note, review.Correction, review.ReviewedAt) =
                (NameOf(mark), string.IsNullOrWhiteSpace(note) ? null : note.Trim(), correction == null ? null : JsonSerializer.Serialize(correction), now);
            await db.SaveChangesAsync();
        });

    /// <summary>
    /// The update locks the topic until the end, as the bot does before it changes anything of it: whoever comes second sees what
    /// the first has done.
    /// </summary>
    private async Task WithTopicAsync(BotTopic topic, TopicState to, Func<SibotDbContext, DateTime, Task> change)
    {
        if (dbContextFactory == null) throw new InvalidOperationException("The bot is not configured");
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var (from, into) = (NameOf(topic.State), NameOf(to));
        if (await db.Set<SibotTopic>().Where(t => t.Id == topic.Id && t.Status == from && t.StatusAt == topic.StateAt).ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, into)) == 0)
            throw new BankRuleException("Тема в боте уже в другом состоянии: посмотрите её ещё раз");
        // The clock of the bot's server: the bot counts the minute before it tells the author from it.
        await change(db, await db.Database.SqlQuery<DateTime>($"""SELECT now() AT TIME ZONE 'utc' AS "Value" """).SingleAsync());
        await transaction.CommitAsync();
    }

    private static BotQuestion QuestionOf(SibotQuestion q) => new(q.Id, TypeOf(q.Type), q.Difficulty, q.Text, q.Answer,
        FileOf(q.MediaPath, MultimediaForEnum.Question), FileOf(q.AnswerMediaPath, MultimediaForEnum.Answer), MarkOf(q.Review?.Mark), q.Review?.Note,
        q.Review?.Correction is { } json ? JsonSerializer.Deserialize<Correction>(json) : null);

    private static TopicState StateOf(string status) => status switch
    {
        SibotTopic.InReview => TopicState.InReview,
        SibotTopic.Returned => TopicState.Returned,
        SibotTopic.Accepted => TopicState.Accepted,
        _ => TopicState.Submitted,
    };

    private static string NameOf(TopicState state) => state switch
    {
        TopicState.Submitted => SibotTopic.Submitted,
        TopicState.InReview => SibotTopic.InReview,
        TopicState.Returned => SibotTopic.Returned,
        _ => SibotTopic.Accepted,
    };

    private static QuestionMark MarkOf(string? mark) => mark switch
    {
        SibotReview.Good => QuestionMark.Good,
        SibotReview.Fix => QuestionMark.Fix,
        SibotReview.Fixed => QuestionMark.Fixed,
        SibotReview.Rejected => QuestionMark.Rejected,
        _ => QuestionMark.None,
    };

    private static string NameOf(QuestionMark mark) => mark switch
    {
        QuestionMark.Good => SibotReview.Good,
        QuestionMark.Fix => SibotReview.Fix,
        QuestionMark.Rejected => SibotReview.Rejected,
        _ => throw new ArgumentOutOfRangeException(nameof(mark), mark, "Not for the reviewer to say"),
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
    private static BotFile? FileOf(string? path, MultimediaForEnum place)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var parts = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        // What is no such key is shown as a file that is not there.
        return parts is [.., var id, _, var name] ? new BotFile(id.ToLowerInvariant(), place, name) : new BotFile("", place, path);
    }
}
