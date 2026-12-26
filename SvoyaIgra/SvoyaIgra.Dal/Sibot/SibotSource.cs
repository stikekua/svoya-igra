using Microsoft.EntityFrameworkCore;
using Npgsql;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Sibot;

public sealed class SibotSource(IDbContextFactory<SibotDbContext> dbContextFactory) : IBotSource
{
    public async Task<IReadOnlyList<BotTopic>> ReadAsync()
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        List<SibotTopic> topics;
        try
        {
            topics = await db.Set<SibotTopic>().AsNoTracking().Include(t => t.User).Include(t => t.Questions).ToListAsync();
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InsufficientPrivilege)
        {
            throw new BankRuleException($"Таблицы бота не читаются: {e.MessageText}. Нужна база, где живёт бот, и право чтения его схемы");
        }
        return topics.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Id)
            .Select(t => new BotTopic(t.Id, t.Name, t.Language, t.Difficulty, t.UserId, NameOf(t.User),
                t.Questions.OrderBy(q => q.Difficulty).ThenBy(q => q.CreatedAt).ThenBy(q => q.Id).Select(q => new BotQuestion(q.Id, TypeOf(q.Type), q.Difficulty,
                    q.Text, q.Answer, FileOf(q.MediaPath, MultimediaForEnum.Question), FileOf(q.AnswerMediaPath, MultimediaForEnum.Answer))).ToList())).ToList();
    }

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
