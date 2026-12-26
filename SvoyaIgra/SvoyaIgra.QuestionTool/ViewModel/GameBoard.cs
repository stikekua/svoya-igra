using CommunityToolkit.Mvvm.ComponentModel;
using FontAwesome.Sharp;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

public sealed class GameRow(SessionSummaryDto session)
{
    public SessionSummaryDto Session { get; } = session;
    public string Name { get; } = string.IsNullOrWhiteSpace(session.Name) ? $"Игра {session.CreatedAt.ToLocalTime():dd.MM.yyyy}" : session.Name;
    public string State { get; } = $"{session.CreatedAt.ToLocalTime():dd.MM.yyyy} · {session.Lang} · " + (session.AwayPackageId != null ? "в отъезде" : session.Status switch
    {
        SessionStatus.Prepared => "готовится",
        SessionStatus.Playing => "начата",
        _ => "сыграна",
    });

    /// <summary>A board that is played, or away with a package, is only looked at.</summary>
    public bool CanChange { get; } = session is { Status: SessionStatus.Prepared, AwayPackageId: null };
}

/// <param name="Choose">Somebody was chosen in the list of those who can come in.</param>
public sealed class GameTeam(TeamDto team, IReadOnlyList<PersonDto> free, Action<GameTeam, PersonDto> choose)
{
    private static readonly string[] Colours = ["Красные", "Зелёные", "Синие", "Жёлтые"], Defaults = DefaultPlayers.GetNames();

    public int Index { get; } = team.Index;
    public string Name { get; } = NameOf(team);
    public IReadOnlyList<GameMember> Members { get; } = team.Members.Select(m => new GameMember(team.Index, m)).ToList();
    public IReadOnlyList<PersonDto> Free { get; } = free;

    /// <summary>Always empty: whoever is chosen goes among the members.</summary>
    public PersonDto? Chosen
    {
        get => null;
        set
        {
            if (value != null) choose(this, value);
        }
    }

    /// <summary>By the colour of its button until it gets a name in the game.</summary>
    public static string NameOf(TeamDto team) => string.IsNullOrWhiteSpace(team.Name) || (team.Index < Defaults.Length && team.Name == Defaults[team.Index])
        ? Colours.ElementAtOrDefault(team.Index) ?? $"Команда {team.Index + 1}" : team.Name;
}

public sealed record GameMember(int Team, PersonDto Person);

public partial class BoardCell(BoardCellDto cell, HeardCellDto? heard) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public BoardCellDto Cell { get; } = cell;
    public string Price { get; } = cell.Key.IsFinal ? BankCounts.PriceOf(QuestionDifficulty.LevelFinal) : BoardRules.Price(cell.Key.Round, cell.Key.Level).ToString();
    /// <summary>Why it is not for these players.</summary>
    public string Heard { get; } = Remark(cell, heard);
    /// <summary>Needs a look: empty, heard, by an author who is not wanted, or of a topic a player has written for.</summary>
    public bool IsMarked { get; } = cell.Question == null || heard != null || cell.AuthorPlays;
    public string Mark { get; } = cell.Special switch { SpecialKind.Cat => "Кот", SpecialKind.Auction => "Аук", SpecialKind.DailyDouble => "ДД", _ => "" };
    public string Tip { get; } = cell.Question == null ? "Вопроса нет" : $"{cell.TextOverride ?? cell.Question.Text}\n— {cell.AnswerOverride ?? cell.Question.Answer}" + (Remark(cell, heard) is { Length: > 0 } remark ? $"\n{remark}" : "");

    private static string Remark(BoardCellDto cell, HeardCellDto? heard) =>
        string.Join("; ", new[] { cell.AuthorPlays ? "вопрос темы написал игрок" : "", heard == null ? "" : GameWords.Heard(heard.Heard, heard.IsUnwanted) }.Where(r => r.Length > 0));
}

/// <summary>A row of the board; without cells it is still to be filled.</summary>
public partial class BoardRow(int round, int topicOrder, IReadOnlyList<BoardCell> cells) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public int Round { get; } = round;
    public int TopicOrder { get; } = topicOrder;
    public IReadOnlyList<BoardCell> Cells { get; } = cells;
    public bool IsEmpty => Cells.Count == 0;
    public string Name { get; } = cells.Count == 0 ? "пусто: выберите тему" : cells[0].Cell.TopicName;
    public string Heard { get; } = cells.Where(c => c.Heard.Length > 0).Select(c => c.Heard).Distinct().ToList() is { Count: > 0 } heard ? string.Join("; ", heard) : "";
    public bool IsMarked { get; } = cells.Count == 0 || cells.Any(c => c.IsMarked);
}

public sealed record BoardRound(string Name, IReadOnlyList<BoardRow> Rows);

public sealed class TopicLine(FreshTopicDto topic)
{
    public FreshTopicDto Topic { get; } = topic;
    public string Name { get; } = topic.Name;
    public string Remark { get; } = string.Join("; ", new[]
    {
        topic.FitsRound ? "" : $"для раундов {TopicRoundRules.Text(topic.Rounds)}", GameWords.Heard(topic.Heard, topic.IsUnwanted),
    }.Where(r => r.Length > 0)) is { Length: > 0 } remark ? remark : "не играли";
    public bool IsFresh { get; } = topic is { FitsRound: true, IsUnwanted: false, Heard.Count: 0 };
}

public sealed class QuestionLine(FreshQuestionDto question, bool isNow)
{
    public FreshQuestionDto Question { get; } = question;
    public bool IsNow { get; } = isNow;
    public string Text { get; } = question.Question.Text;
    public string Answer { get; } = question.Question.Answer;
    public string Remark { get; } = (isNow ? "на доске; " : "") + (GameWords.Heard(question.Heard, question.IsUnwanted) is { Length: > 0 } heard ? heard : "не играли");
    public IconChar TypeIcon { get; } = QuestionNode.IconOf(question.Question.Type);
}

/// <param name="Cell">Where it is; null: about the game.</param>
public sealed record GameProblem(string Text, bool IsError, CellKey? Cell);

/// <summary>What the services say, in Russian.</summary>
public static class GameWords
{
    public static string Heard(IReadOnlyList<HeardDto> heard, bool isUnwanted) => string.Join("; ", new[]
    {
        isUnwanted ? "автор, от которого не берём" : "",
        heard.Count == 0 ? "" : string.Join(", ", heard.Select(h => $"слышали {h.At.ToLocalTime():dd.MM.yyyy}: {string.Join(", ", h.People)}")),
    }.Where(p => p.Length > 0));

    public static string RoundName(int round) => round == BoardRules.FinalRound ? "Финал" : $"Раунд {round}";

    public static string Refused(Exception e) => e switch
    {
        SetupLockedException => "Игра уже началась или в отъезде: её доску менять нельзя",
        SetupRuleException { Refusal: SetupRefusal.SpecialLimit } => "Котов, аукционов и дейли-даблов каждого вида не больше двух в раунде и одного в теме",
        SetupRuleException { Refusal: SetupRefusal.HostPlays } => "Ведущий не может играть в команде",
        SetupRuleException { Refusal: SetupRefusal.PlaysTwice } => "Этот человек уже в другой команде",
        SetupRuleException { Refusal: SetupRefusal.AuthorTaken } => "Этот автор уже связан с другим человеком",
        SetupRuleException { Refusal: SetupRefusal.TopicNotFree } => "Эту тему сюда не поставить: она уже на доске, неполная, на другом языке, или в ней вопрос игрока",
        SetupRuleException { Refusal: SetupRefusal.AuthorPlays } => "В этой теме вопрос написал игрок",
        SetupRuleException { Refusal: SetupRefusal.QuestionGone } => "Этого вопроса в банке уже нет",
        BankRuleException => e.Message,
        _ => "Не получилось: игра тем временем изменилась в другом окне. Показано, как сейчас",
    };

    /// <param name="nameOf">The name of the cell's topic.</param>
    public static string Problem(SetupProblemDto problem, Func<CellKey, string> nameOf, IReadOnlyList<GameTeam> teams)
    {
        var place = problem.Cell is not { } c ? "" : problem.Kind is SetupProblemKind.AuthorPlays or SetupProblemKind.OtherRounds or SetupProblemKind.MissingTopic || c.IsFinal
            ? $"{RoundName(c.Round)}, {nameOf(c)}: " : $"{RoundName(c.Round)}, {nameOf(c)}, {BoardRules.Price(c.Round, c.Level)}: ";
        var team = problem.Team is { } index ? teams.FirstOrDefault(t => t.Index == index)?.Name : null;
        return place + problem.Kind switch
        {
            SetupProblemKind.AuthorPlays => "вопрос этой темы написал игрок",
            SetupProblemKind.OtherRounds => "тема для других раундов",
            SetupProblemKind.EmptyCell => "нет вопроса",
            SetupProblemKind.DeletedQuestion => "вопрос удалён из банка",
            SetupProblemKind.BadOptions => "варианты ответа записаны неверно",
            SetupProblemKind.CatWithoutPrice => "у кота нет цены",
            SetupProblemKind.CatAuthorPlays => "кот из темы, где вопрос написал игрок",
            SetupProblemKind.MissingTopic => "нет темы",
            SetupProblemKind.TooManySpecials => "Слишком много котов, аукционов или дейли-даблов",
            SetupProblemKind.NoFinal => "В финале нет тем",
            SetupProblemKind.FinalCount => "Тем финала должно быть на одну больше, чем команд",
            SetupProblemKind.NoHost => "Не указан ведущий",
            SetupProblemKind.TeamWithoutName => $"{team}: нет имени команды",
            SetupProblemKind.TeamWithoutPlayers => $"{team}: нет игроков",
            _ => problem.Text,
        };
    }
}
