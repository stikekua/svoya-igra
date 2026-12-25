using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Dal.Offline;

/// <summary>
/// <see cref="ISessionSetupService"/> of an away game: the unpacked package is the board, the away journal keeps what
/// the database would (start, finish, played cells, notes, text patches, team names). Preparing a game is refused.
/// </summary>
public sealed class OfflineSessionSetupService(OfflineGames games) : ISessionSetupService
{
    private const string NotAway = "Not available away: prepare the game at home.";

    private static Task Refused() => Task.FromException(new SetupLockedException(NotAway));
    private static Task<T> Refused<T>() => Task.FromException<T>(new SetupLockedException(NotAway));

    // ---- what the away game uses ----

    public Task<IReadOnlyList<SessionSummaryDto>> GetSessionsAsync() =>
        Task.FromResult<IReadOnlyList<SessionSummaryDto>>(games.Games().Select(SummaryOrDamaged).ToList());

    public Task<SessionSummaryDto?> GetSessionAsync(Guid sessionId)
    {
        try { return Task.FromResult(games.Has(sessionId) ? Summary(sessionId) : null); }
        catch (Exception e) when (OfflineGames.IsDamage(e))
        {
            return Task.FromException<SessionSummaryDto?>(new SetupRuleException($"The files of this game are damaged: open its package again. ({e.Message})"));
        }
    }

    public Task<IReadOnlyList<PersonDto>> GetPeopleAsync() => Task.FromResult<IReadOnlyList<PersonDto>>([]);

    public Task RenameTeamAsync(Guid sessionId, int index, string name) => Write(sessionId, j =>
    {
        j.TeamNames.RemoveAll(t => t.Index == index);
        j.TeamNames.Add(new AwayTeamName(index, name.Trim()));
    });

    public Task<IReadOnlyList<BoardCellDto>> GetBoardAsync(Guid sessionId)
    {
        var journal = games.Journal(sessionId);
        return Task.FromResult<IReadOnlyList<BoardCellDto>>(games.Game(sessionId).Cells
            .OrderBy(c => c.Round).ThenBy(c => c.TopicOrder).ThenBy(c => c.Level)
            .Select(c => Cell(c, journal)).ToList());
    }

    public Task MarkStartedAsync(Guid sessionId) => Write(sessionId, j => j.StartedAt ??= DateTime.UtcNow);

    public Task MarkFinishedAsync(Guid sessionId) => Write(sessionId, j =>
    {
        j.StartedAt ??= DateTime.UtcNow;
        j.FinishedAt ??= DateTime.UtcNow;
    });

    public Task MarkPlayedAsync(Guid sessionId, CellKey cell) => Write(sessionId, j =>
    {
        if (!j.Played.Any(p => p.Round == cell.Round && p.TopicOrder == cell.TopicOrder && p.Level == cell.Level))
            j.Played.Add(new AwayPlayed(cell.Round, cell.TopicOrder, cell.Level, DateTime.UtcNow));
    });

    public Task SetOverrideAsync(Guid sessionId, CellKey key, string? text, string? answer)
    {
        var cell = games.Game(sessionId).Cells.FirstOrDefault(c => c.Round == key.Round && c.TopicOrder == key.TopicOrder && c.Level == key.Level);
        if (cell == null) return Task.FromException(new InvalidOperationException($"The board has no cell {key}."));
        return Write(sessionId, j =>
        {
            if (cell.PlayedAt != null || IsPlayed(j, key))
                throw new SetupLockedException("This question was played: its text cannot change.");
            var now = DateTime.UtcNow;
            var (newText, newAnswer) = (string.IsNullOrWhiteSpace(text) ? null : text.Trim(), string.IsNullOrWhiteSpace(answer) ? null : answer.Trim());
            SessionSetupService.CheckPatch((QuestionType)cell.QuestionType, cell.BankText, cell.BankAnswer, newText, newAnswer);
            j.Patches.Add(new AwayPatch(Guid.NewGuid(), now, key.Round, key.TopicOrder, key.Level, cell.QuestionId, newText, newAnswer));
            j.Notes.Add(new AwayNote(Guid.NewGuid(), now, (int)NoteKind.Auto,
                SessionSetupService.PatchNoteText(SessionSetupService.CellLabel(key, cell.TopicName)),
                key.Round, key.TopicOrder, key.Level, cell.QuestionId));
        });
    }

    public Task<SessionNoteDto> AddNoteAsync(Guid sessionId, string text, CellKey? cell = null, int? questionId = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return Task.FromException<SessionNoteDto>(new SetupRuleException("A note needs some text."));
        var note = new AwayNote(Guid.NewGuid(), DateTime.UtcNow, (int)NoteKind.Host, text.Trim(), cell?.Round, cell?.TopicOrder, cell?.Level, questionId);
        var seq = 0;
        try
        {
            games.Change(sessionId, j =>
            {
                j.Notes.Add(note);
                seq = j.Notes.Count;
            });
        }
        catch (Exception e)
        {
            return Task.FromException<SessionNoteDto>(e);
        }
        return Task.FromResult(Note(note, seq));
    }

    public Task<IReadOnlyList<SessionNoteDto>> GetNotesAsync(Guid sessionId) =>
        Task.FromResult<IReadOnlyList<SessionNoteDto>>(games.Journal(sessionId).Notes.Select((n, i) => Note(n, i + 1)).ToList());

    public Task<IReadOnlyList<QuestionNoteDto>> GetQuestionNotesAsync(int questionId) =>
        Task.FromResult<IReadOnlyList<QuestionNoteDto>>(games.Games()
            .SelectMany(id => NotesOrNone(id).Where(n => n.QuestionId == questionId)
                .Select(n => new QuestionNoteDto(id, n.At, (NoteKind)n.Kind, n.Text)))
            .OrderByDescending(n => n.At).ToList());

    /// <summary>The package was checked at home before it was made.</summary>
    public Task<IReadOnlyList<SetupProblemDto>> CheckAsync(Guid sessionId) => Task.FromResult<IReadOnlyList<SetupProblemDto>>([]);

    // ---- preparation: at home only ----

    public Task<Guid> CreateSessionAsync(string lang, string? name) => Refused<Guid>();
    public Task<PersonDto> CreatePersonAsync(string name, int? authorId) => Refused<PersonDto>();
    public Task SetHostAsync(Guid sessionId, int? personId) => Refused();
    public Task SetTeamMembersAsync(Guid sessionId, int index, IReadOnlyList<int> personIds) => Refused();
    public Task FillRandomAsync(Guid sessionId, bool onlyEmpty) => Refused();
    public Task<OptionsDto<QuestionOptionDto>> GetQuestionOptionsAsync(Guid sessionId, CellKey cell) => Refused<OptionsDto<QuestionOptionDto>>();
    public Task ReplaceQuestionAsync(Guid sessionId, CellKey cell, int questionId) => Refused();
    public Task<OptionsDto<TopicOptionDto>> GetTopicOptionsAsync(Guid sessionId, int round, int topicOrder) => Refused<OptionsDto<TopicOptionDto>>();
    public Task ReplaceTopicAsync(Guid sessionId, int round, int topicOrder, int topicId) => Refused();
    public Task<IReadOnlyDictionary<int, int>> GetTopicLevelCountsAsync(int topicId) => Refused<IReadOnlyDictionary<int, int>>();
    public Task MoveTopicAsync(Guid sessionId, int round, int topicOrder, int toRound, int toTopicOrder) => Refused();
    public Task SetSpecialAsync(Guid sessionId, CellKey cell, CellSpecial special, int? catQuestionId = null, int? catPrice = null) => Refused();
    public Task<OptionsDto<TopicOptionDto>> GetCatTopicOptionsAsync(Guid sessionId) => Refused<OptionsDto<TopicOptionDto>>();
    public Task<QuestionDto?> RandomCatQuestionAsync(Guid sessionId) => Refused<QuestionDto?>();
    public Task SetTeamCountAsync(Guid sessionId, int count) => Refused();

    // ---- helpers ----

    private Task Write(Guid sessionId, Action<AwayJournal> change)
    {
        try
        {
            games.Change(sessionId, change);
            return Task.CompletedTask;
        }
        catch (Exception e)
        {
            return Task.FromException(e);
        }
    }

    /// <summary>One damaged game must not hide the others: it stays in the list and says what to do.</summary>
    private SessionSummaryDto SummaryOrDamaged(Guid sessionId)
    {
        try { return Summary(sessionId); }
        catch (Exception e) when (OfflineGames.IsDamage(e))
        {
            return new SessionSummaryDto(sessionId, Directory.GetCreationTimeUtc(games.GameFolder(sessionId)),
                "Damaged: open its package again", "", SessionStatus.Prepared, null, [], null);
        }
    }

    private IReadOnlyList<AwayNote> NotesOrNone(Guid sessionId)
    {
        try { return games.Journal(sessionId).Notes; }
        catch (Exception e) when (OfflineGames.IsDamage(e)) { return []; }
    }

    private SessionSummaryDto Summary(Guid sessionId)
    {
        var manifest = games.Manifest(sessionId);
        var game = games.Game(sessionId);
        var journal = games.Journal(sessionId);
        var status = journal.FinishedAt != null ? SessionStatus.Played : journal.StartedAt != null ? SessionStatus.Playing : SessionStatus.Prepared;
        return new SessionSummaryDto(sessionId, manifest.BuiltAt, manifest.Name, manifest.Lang, status,
            game.HostName == null ? null : Person(game.HostName),
            game.Teams.OrderBy(t => t.Index).Select(t => new TeamDto(t.Index,
                journal.TeamNames.LastOrDefault(n => n.Index == t.Index)?.Name ?? t.Name,
                t.Members.Select(Person).ToList())).ToList(),
            journal.PackageId);
    }

    private static PersonDto Person(string name) => new(0, name, null, null);

    private static bool IsPlayed(AwayJournal journal, CellKey key) =>
        journal.Played.Any(p => p.Round == key.Round && p.TopicOrder == key.TopicOrder && p.Level == key.Level);

    private static BoardCellDto Cell(PackageCell c, AwayJournal journal)
    {
        var key = new CellKey(c.Round, c.TopicOrder, c.Level);
        var patch = journal.Patches.Where(p => p.Round == c.Round && p.TopicOrder == c.TopicOrder && p.Level == c.Level).MaxBy(p => p.At);
        var playedAt = c.PlayedAt ?? journal.Played.FirstOrDefault(p => p.Round == c.Round && p.TopicOrder == c.TopicOrder && p.Level == c.Level)?.At;
        var question = c.QuestionId is { } id
            ? new QuestionDto
            {
                Id = id, Type = (QuestionType)c.QuestionType, Difficulty = (QuestionDifficulty)c.Level, TopicId = c.TopicId,
                Text = c.BankText ?? "", Answer = c.BankAnswer ?? "", MultimediaId = c.MultimediaId,
            }
            : null;
        return new BoardCellDto(key, c.TopicId, c.TopicName, question, null, c.SourceTopicName, (CellSpecial)c.Special, c.CatPrice,
            patch != null ? patch.Text : c.TextOverride, patch != null ? patch.Answer : c.AnswerOverride,
            c.IsChosen, playedAt, false, []);
    }

    private static SessionNoteDto Note(AwayNote n, int seq) => new(seq, n.At, (NoteKind)n.Kind, n.Text,
        n.Round is { } r && n.TopicOrder is { } o && n.Level is { } l ? new CellKey(r, o, l) : null, n.QuestionId);
}
