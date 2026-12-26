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
                    HasMedia(q.MultimediaId) ? q.MultimediaId : null)).ToList(), t.Rounds)).ToList();
    }

    public async Task<BankImportResult> ImportAsync(BankImport import)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var authorName = import.AuthorName.Trim();
        Author? author = null; // only new questions need one

        var knownOf = new Dictionary<Topic, Dictionary<string, Question>>(); // two topics of a file may go to one of the bank
        int added = 0, skipped = 0, mediaAdded = 0, topicsCreated = 0, updated = 0;
        foreach (var imported in import.Topics)
        {
            var topic = await FindTopicAsync(db, imported, import.Lang);
            if (topic == null)
            {
                topic = db.Add(new Topic { Name = imported.Name.Trim(), Lang = import.Lang, Difficulty = imported.Difficulty, Rounds = imported.Rounds }).Entity;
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
                if (q.UpdateId is { } id && await db.Set<Question>().FirstOrDefaultAsync(x => x.Id == id) is { } old)
                {
                    known.Remove(QuestionKey.Of(old.Text, old.Answer));
                    (old.Type, old.Difficulty, old.Text, old.Answer) = (q.Type, q.Difficulty, q.Text, q.Answer);
                    if (!HasMedia(old.MultimediaId)) old.MultimediaId = Stored(q.MultimediaId);
                    known[key] = old;
                    updated++;
                    continue;
                }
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
                author ??= await db.Set<Author>().OrderBy(a => a.Id).FirstOrDefaultAsync(a => a.Name.ToLower() == authorName.ToLower())
                    ?? db.Add(new Author { Name = authorName }).Entity;
                known[key] = db.Add(new Question
                {
                    Topic = topic, Author = author, Type = q.Type, Difficulty = q.Difficulty,
                    Text = q.Text, Answer = q.Answer, MultimediaId = Stored(q.MultimediaId),
                }).Entity;
                added++;
            }
        }

        await db.SaveChangesAsync(); // the only write: everything or nothing
        return new BankImportResult(added, skipped, mediaAdded, topicsCreated, updated);
    }

    public async Task<BankGamesDto> GetGamesAsync()
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var cells = await db.Set<GameSessionCell>().AsNoTracking().Where(c => c.QuestionId != null).ToListAsync();
        var ids = cells.Select(c => c.SessionId).ToHashSet();
        var sessions = (await db.Set<GameSession>().AsNoTracking().ToListAsync()).Where(s => ids.Contains(s.Id) && !AutomaticGames.Has(s.Name)).ToList();
        ids = sessions.Select(s => s.Id).ToHashSet();
        var persons = await db.Set<Person>().AsNoTracking().ToListAsync();
        var people = persons.ToDictionary(p => p.Id, p => p.Name);
        var writes = persons.Where(p => p.AuthorId != null).ToDictionary(p => p.Id, p => p.AuthorId!.Value);
        var topics = (await db.Set<GameSessionCell>().AsNoTracking().Select(c => new { c.SessionId, c.TopicId }).Distinct().ToListAsync()).ToLookup(c => c.SessionId, c => c.TopicId);
        var dismissed = (await db.Set<GameSessionNote>().AsNoTracking().Where(n => n.Kind == (int)NoteKind.Bank && n.QuestionId != null)
            .Select(n => new { n.SessionId, n.QuestionId }).ToListAsync()).Select(n => (n.SessionId, n.QuestionId!.Value)).ToHashSet();
        var members = (await db.Set<GameSessionTeamMember>().AsNoTracking().ToListAsync()).ToLookup(m => m.SessionId, m => m.PersonId);
        var notes = await db.Set<GameSessionNote>().AsNoTracking().Where(n => n.QuestionId != null && n.Kind == (int)NoteKind.Host).ToListAsync();

        return new BankGamesDto(
            sessions.Select(s =>
            {
                var date = (s.StartedAt ?? s.CreatedAt).ToLocalTime();
                return new BankGameDto(s.Id, string.IsNullOrWhiteSpace(s.Name) ? $"Игра {date:dd.MM.yyyy}" : s.Name, date, s.FinishedAt != null,
                    members[s.Id].Concat(s.HostPersonId is { } host ? [host] : Array.Empty<int>()).Distinct().Where(people.ContainsKey)
                        .Select(id => new GamePersonDto(id, people[id])).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), s.StartedAt != null, s.AwayPackageId != null, topics[s.Id].ToList(),
                    members[s.Id].Where(writes.ContainsKey).Select(id => writes[id]).Distinct().ToList());
            }).OrderByDescending(g => g.Date).ToList(),
            cells.Where(c => ids.Contains(c.SessionId)).Select(c => new QuestionUseDto(c.SessionId, c.QuestionId!.Value, c.PlayedAt, c.TextOverride, c.AnswerOverride,
                dismissed.Contains((c.SessionId, c.QuestionId!.Value)))).ToList(),
            notes.Where(n => ids.Contains(n.SessionId)).OrderBy(n => n.At).ThenBy(n => n.Seq)
                .Select(n => new QuestionRemarkDto(n.SessionId, n.QuestionId!.Value, n.At, n.Text)).ToList());
    }

    public async Task DismissPatchAsync(Guid gameId, int questionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var notes = db.Set<GameSessionNote>().Where(n => n.SessionId == gameId);
        if (await notes.AnyAsync(n => n.QuestionId == questionId && n.Kind == (int)NoteKind.Bank)) return;
        db.Add(new GameSessionNote
        {
            SessionId = gameId, Seq = (await notes.MaxAsync(n => (int?)n.Seq) ?? 0) + 1, At = DateTime.UtcNow, Kind = (int)NoteKind.Bank, QuestionId = questionId,
            Text = "The text patch was not taken into the bank",
        });
        await db.SaveChangesAsync();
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
