using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Dal.Services;

public class QuestionBankService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory) : IQuestionBankService
{
    private static readonly string NoMedia = Guid.Empty.ToString();

    public async Task<IReadOnlyList<BankTopicDto>> GetBankAsync()
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var topics = await db.Set<Topic>().AsNoTracking().ToListAsync();
        var authors = await db.Set<Author>().AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name);
        var questions = (await db.Set<Question>().AsNoTracking().ToListAsync()).ToLookup(q => q.TopicId);

        return topics.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Id)
            .Select(t => new BankTopicDto(t.Id, t.Name, t.Lang, t.Difficulty, questions[t.Id].OrderBy(q => q.Difficulty).ThenBy(q => q.Id)
                .Select(q => new BankQuestionDto(q.Id, q.TopicId, q.Type, q.Difficulty, q.Text, q.Answer, q.AuthorId, authors[q.AuthorId],
                    HasMedia(q.MultimediaId) ? q.MultimediaId : null)).ToList())).ToList();
    }

    public async Task<BankImportResult> ImportAsync(BankImport import)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var authorName = import.AuthorName.Trim();
        var author = await db.Set<Author>().OrderBy(a => a.Id).FirstOrDefaultAsync(a => a.Name.ToLower() == authorName.ToLower())
            ?? db.Add(new Author { Name = authorName }).Entity;

        var knownOf = new Dictionary<Topic, Dictionary<string, Question>>(); // two topics of a file may go to one of the bank
        int added = 0, skipped = 0, mediaAdded = 0, topicsCreated = 0;
        foreach (var imported in import.Topics)
        {
            var topic = await FindTopicAsync(db, imported, import.Lang);
            if (topic == null)
            {
                topic = db.Add(new Topic { Name = imported.Name.Trim(), Lang = import.Lang, Difficulty = imported.Difficulty }).Entity;
                topicsCreated++;
                knownOf[topic] = [];
            }
            if (!knownOf.TryGetValue(topic, out var known))
            {
                knownOf[topic] = known = [];
                foreach (var q in await db.Set<Question>().Where(q => q.TopicId == topic.Id).OrderBy(q => q.Id).ToListAsync())
                    known.TryAdd(QuestionKey.Of(q.Text, q.Answer), q);
            }

            foreach (var q in imported.Questions)
            {
                var key = QuestionKey.Of(q.Text, q.Answer);
                if (known.TryGetValue(key, out var same))
                {
                    if (!HasMedia(same.MultimediaId) && HasMedia(q.MultimediaId))
                    {
                        same.MultimediaId = Stored(q.MultimediaId);
                        mediaAdded++;
                    }
                    else skipped++;
                    continue;
                }
                known[key] = db.Add(new Question
                {
                    Topic = topic, Author = author, Type = q.Type, Difficulty = q.Difficulty,
                    Text = q.Text, Answer = q.Answer, MultimediaId = Stored(q.MultimediaId),
                }).Entity;
                added++;
            }
        }

        await db.SaveChangesAsync(); // the only write: everything or nothing
        return new BankImportResult(added, skipped, mediaAdded, topicsCreated);
    }

    public async Task<IReadOnlySet<string>> GetUsedMultimediaIdsAsync()
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var ids = await db.Set<Question>().Select(q => q.MultimediaId).Distinct().ToListAsync();
        return ids.Where(HasMedia).Select(Stored).ToHashSet();
    }

    public async Task<bool> IsMultimediaSharedAsync(int questionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var id = await db.Set<Question>().Where(q => q.Id == questionId).Select(q => q.MultimediaId).SingleAsync();
        return HasMedia(id) && await db.Set<Question>().AnyAsync(q => q.Id != questionId && q.MultimediaId.ToLower() == id.ToLower());
    }

    private static async Task<Topic?> FindTopicAsync(SvoyaIgraDbContext db, BankImportTopic imported, string lang)
    {
        if (imported.TopicId is { } id)
            return await db.Set<Topic>().FirstOrDefaultAsync(t => t.Id == id)
                ?? throw new InvalidOperationException($"Темы «{imported.Name}» больше нет в базе");
        var name = imported.Name.Trim();
        return await db.Set<Topic>().OrderBy(t => t.Id)
            .FirstOrDefaultAsync(t => t.Name.ToLower() == name.ToLower() && t.Lang == lang && t.Difficulty == imported.Difficulty);
    }

    private static bool HasMedia(string? multimediaId) => !string.IsNullOrWhiteSpace(multimediaId) && multimediaId.Trim() != NoMedia;

    /// <summary>New Ids are stored in lower case: the keys of S3 tell the case.</summary>
    private static string Stored(string? multimediaId) => HasMedia(multimediaId) ? multimediaId!.Trim().ToLowerInvariant() : NoMedia;
}
