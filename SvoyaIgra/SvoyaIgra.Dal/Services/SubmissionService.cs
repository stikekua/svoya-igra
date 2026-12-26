using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Dal.Services;

public class SubmissionService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory, IBotSource? bot) : ISubmissionService
{
    public bool IsConfigured => bot != null;

    public async Task<IReadOnlyList<SubmittedTopic>> GetAsync()
    {
        if (bot == null) return [];
        var topics = await bot.ReadAsync();
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var reviews = await db.Set<SibotReview>().AsNoTracking().Include(r => r.Question).ToListAsync();
        var byQuestion = reviews.ToDictionary(r => r.SibotQuestionId);
        var bankTopics = reviews.Where(r => r.Question != null).GroupBy(r => r.SibotTopicId)
            .ToDictionary(g => g.Key, g => g.GroupBy(r => r.Question!.TopicId).OrderByDescending(t => t.Count()).ThenBy(t => t.Key).First().Key);
        var authors = await db.Set<Author>().AsNoTracking().Where(a => a.ExternalId != null).ToDictionaryAsync(a => a.ExternalId!.Value, a => a.Id);

        return topics.Select(t => new SubmittedTopic(t, bankTopics.TryGetValue(t.Id, out var topicId) ? topicId : null,
            authors.TryGetValue(t.AuthorTelegramId, out var authorId) ? authorId : null,
            t.Questions.Select(q => byQuestion.GetValueOrDefault(q.Id) is { } r
                ? new SubmittedQuestion(q, r.ContentHash == q.Hash ? (SubmissionStatus)r.Status : SubmissionStatus.Changed, r.QuestionId,
                    Utc(r.ReviewedAt), r.Note, Utc(r.FilesSeenAt), Utc(r.FilesTakenAt))
                : new SubmittedQuestion(q, SubmissionStatus.New, null, null, null)).ToList())).ToList();
    }

    private static DateTime? Utc(DateTime? stored) => stored is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null;

    public async Task<int> ApproveAsync(Approval approval)
    {
        if (QuestionCheck.ProblemsOf(TopicDifficulty.Round, approval.Type, approval.Level, approval.Text, approval.Answer) is { Count: > 0 } problems)
            throw new BankRuleException($"Вопрос не одобрен: {string.Join("; ", problems)}");
        var (text, answer) = (approval.Text.Trim(), approval.Answer.Trim());
        var media = string.IsNullOrWhiteSpace(approval.MultimediaId) ? null : approval.MultimediaId.Trim().ToLowerInvariant();

        await using var db = await dbContextFactory.CreateDbContextAsync();
        var review = await ReviewAsync(db, approval.Topic, approval.Question, SubmissionStatus.Approved, null, approval.FilesAt);
        if (review.QuestionId is { } known && await db.Set<Question>().FirstOrDefaultAsync(q => q.Id == known) is { } stored)
        {
            (stored.Type, stored.Text, stored.Answer) = (approval.Type, text, answer);
            if (media != null) (stored.MultimediaId, review.FilesTakenAt) = (media, approval.FilesAt);
            await db.SaveChangesAsync();
            return stored.Id;
        }

        var topic = await TopicAsync(db, approval);
        var key = QuestionKey.Of(text, answer);
        var question = topic.Id == 0 ? null
            : (await db.Set<Question>().Where(q => q.TopicId == topic.Id).OrderBy(q => q.Id).ToListAsync()).FirstOrDefault(q => QuestionKey.Of(q.Text, q.Answer) == key);
        if (question != null)
        {
            if (media != null && MultimediaIds.IsEmpty(question.MultimediaId)) question.MultimediaId = media;
        }
        else
        {
            question = db.Add(new Question
            {
                Topic = topic, Author = await AuthorAsync(db, approval), Type = approval.Type, Difficulty = approval.Level, Text = text, Answer = answer,
                MultimediaId = media ?? MultimediaIds.Empty,
            }).Entity;
        }
        (review.Question, review.FilesTakenAt) = (question, approval.FilesAt); // one that was there from before keeps its own
        await db.SaveChangesAsync(); // the only write: everything or nothing
        return question.Id;
    }

    public async Task RejectAsync(BotTopic topic, BotQuestion question, string? note, DateTime? filesAt = null)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > DbConstants.LongLongStringLength) throw new BankRuleException($"Причина длиннее {DbConstants.LongLongStringLength} символов");
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await ReviewAsync(db, topic, question, SubmissionStatus.Rejected, note, filesAt);
        await db.SaveChangesAsync();
    }

    public async Task ReopenAsync(Guid questionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        // One that is in the bank waits as changed: without its question it would be added a second time.
        await db.Set<SibotReview>().Where(r => r.SibotQuestionId == questionId && r.QuestionId != null).ExecuteUpdateAsync(s => s.SetProperty(r => r.ContentHash, ""));
        await db.Set<SibotReview>().Where(r => r.SibotQuestionId == questionId && r.QuestionId == null).ExecuteDeleteAsync();
    }

    /// <summary>The decision, not saved yet. One that was approved before keeps its question of the bank, also when its change is rejected.</summary>
    private static async Task<SibotReview> ReviewAsync(SvoyaIgraDbContext db, BotTopic topic, BotQuestion question, SubmissionStatus status, string? note, DateTime? filesAt)
    {
        var review = await db.Set<SibotReview>().FirstOrDefaultAsync(r => r.SibotQuestionId == question.Id) ?? db.Add(new SibotReview { SibotQuestionId = question.Id }).Entity;
        (review.SibotTopicId, review.ContentHash, review.Status, review.Note, review.FilesSeenAt, review.ReviewedAt) =
            (topic.Id, question.Hash, (int)status, note, filesAt, DateTime.UtcNow);
        return review;
    }

    private static async Task<Topic> TopicAsync(SvoyaIgraDbContext db, Approval approval)
    {
        if (approval.TopicId is { } id)
            return await db.Set<Topic>().FirstOrDefaultAsync(t => t.Id == id && t.Difficulty == TopicDifficulty.Round)
                ?? throw new BankRuleException("Этой темы больше нет в базе");
        var (name, lang) = (Name(approval.TopicName, "темы"), approval.Topic.Lang);
        if (!Language.SupportedLangs.Contains(lang)) throw new BankRuleException($"Языка «{lang}» в банке нет");
        return await db.Set<Topic>().OrderBy(t => t.Id).FirstOrDefaultAsync(t => t.Name.ToLower() == name.ToLower() && t.Lang == lang && t.Difficulty == TopicDifficulty.Round)
            ?? db.Add(new Topic { Name = name, Lang = lang, Difficulty = TopicDifficulty.Round, Rounds = approval.Topic.Rounds }).Entity;
    }

    private static async Task<Author> AuthorAsync(SvoyaIgraDbContext db, Approval approval)
    {
        var telegramId = approval.Topic.AuthorTelegramId;
        Author author;
        if (approval.AuthorId is { } id)
            author = await db.Set<Author>().FirstOrDefaultAsync(a => a.Id == id) ?? throw new BankRuleException("Этого автора больше нет в базе");
        else
        {
            var name = Name(approval.AuthorName, "автора");
            author = await db.Set<Author>().OrderBy(a => a.Id).FirstOrDefaultAsync(a => a.Name.ToLower() == name.ToLower()) ?? db.Add(new Author { Name = name }).Entity;
            if (author.ExternalId is { } other && other != telegramId) throw new BankRuleException($"Автор «{author.Name}» уже есть, и это другой человек в Telegram: напишите имя иначе");
        }
        // The first author of an account is its author; it may send for somebody else too.
        if (!await db.Set<Author>().AnyAsync(a => a.ExternalId == telegramId)) author.ExternalId ??= telegramId;
        return author;
    }

    private static string Name(string? name, string whose) => name?.Trim() switch
    {
        null or "" => throw new BankRuleException($"Нет имени {whose}"),
        { Length: > DbConstants.StringLength } => throw new BankRuleException($"Имя {whose} длиннее {DbConstants.StringLength} символов"),
        var trimmed => trimmed,
    };
}
