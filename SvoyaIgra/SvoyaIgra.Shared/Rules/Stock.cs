using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Shared.Rules;

public sealed record StockQuestion(int Id, int Level, int AuthorId);

public sealed record StockTopic(int Id, string Name, bool IsFinal, TopicRounds Rounds, IReadOnlyList<StockQuestion> Questions);

/// <summary>A question was opened in a game.</summary>
/// <param name="People">Who played or hosted there; empty: nobody knows.</param>
public sealed record Hearing(int QuestionId, DateTime At, IReadOnlyCollection<int> People, Guid Game = default);

/// <summary>
/// What is left of the bank for these players: a question is fresh when none of them has heard it, and a topic when it has a
/// fresh one for each price. A topic with a question by a player is not for them at all.
/// </summary>
/// <param name="players">Null: anybody, so a question is fresh when no game has opened it.</param>
/// <param name="playerAuthors">The players as authors.</param>
/// <param name="unwantedAuthors">Whose questions are not to be used, for example those of the tests.</param>
public sealed class Stock(IReadOnlyList<StockTopic> topics, IEnumerable<Hearing> hearings, IReadOnlyCollection<int>? players,
    IReadOnlySet<int> playerAuthors, IReadOnlySet<int> unwantedAuthors)
{
    private readonly ILookup<int, Hearing> _hearings = hearings.ToLookup(h => h.QuestionId);

    public IReadOnlyList<StockTopic> Topics { get; } = topics;

    /// <summary>The games in which one of the players heard the question, the latest first; the people are only the players.</summary>
    public IReadOnlyList<Hearing> HeardIn(int questionId) => _hearings[questionId]
        .Select(h => players == null ? h : h with { People = h.People.Where(players.Contains).ToList() })
        .Where(h => players == null || h.People.Count > 0).OrderByDescending(h => h.At).ToList();

    public bool IsHeard(int questionId) => _hearings[questionId].Any(h => players == null || h.People.Any(players.Contains));

    public bool IsWanted(StockQuestion question) => !unwantedAuthors.Contains(question.AuthorId);

    private bool IsFresh(StockQuestion question) => IsWanted(question) && !IsHeard(question.Id);

    public bool IsByPlayer(StockTopic topic) => topic.Questions.Any(q => playerAuthors.Contains(q.AuthorId));

    public static IReadOnlyList<int> LevelsOf(StockTopic topic) => topic.IsFinal ? [BoardRules.FinalLevel] : Enumerable.Range(1, BoardRules.LevelsCount).ToList();

    /// <summary>It has a question for each price that may be used, heard or not.</summary>
    public bool IsPossible(StockTopic topic) => !IsByPlayer(topic) && LevelsOf(topic).All(l => topic.Questions.Any(q => q.Level == l && IsWanted(q)));

    public bool IsFresh(StockTopic topic) => !IsByPlayer(topic) && LevelsOf(topic).All(l => topic.Questions.Any(q => q.Level == l && IsWanted(q) && !IsHeard(q.Id)));

    /// <summary>The question for a price the players know least: a fresh one, or one that fewer of them heard, longer ago. Equal ones in the order of the topic.</summary>
    /// <param name="onlyFresh">Rather none than one they have heard or that is not wanted.</param>
    public StockQuestion? Pick(StockTopic topic, int level, bool onlyFresh = false)
    {
        var questions = topic.Questions.Where(q => q.Level == level);
        return onlyFresh ? questions.FirstOrDefault(IsFresh) : questions.OrderBy(q => IsWanted(q) ? 0 : 1).ThenBy(q => Known([q.Id])).FirstOrDefault();
    }

    /// <summary>A question for a Cat: from a round topic that is not used, of any price, because a Cat has its own.</summary>
    public StockQuestion? PickCat(IReadOnlySet<int> usedTopics, bool onlyFresh)
    {
        var questions = Topics.Where(t => !t.IsFinal && !usedTopics.Contains(t.Id) && !IsByPlayer(t)).SelectMany(t => t.Questions).Where(IsWanted);
        return onlyFresh ? questions.FirstOrDefault(IsFresh) : questions.OrderBy(q => Known([q.Id])).FirstOrDefault();
    }

    /// <summary>How well the players know the topic as it would be on the board; the least known first.</summary>
    public (int People, DateTime Last) Known(StockTopic topic) => Known(LevelsOf(topic).Select(l => Pick(topic, l)?.Id).OfType<int>().ToList());

    private (int People, DateTime Last) Known(IReadOnlyList<int> questionIds)
    {
        var heard = questionIds.SelectMany(HeardIn).ToList();
        // A game nobody knows the players of counts as one person: somebody was there.
        return heard.Count == 0 ? (0, DateTime.MinValue) : (Math.Max(1, heard.SelectMany(h => h.People).Distinct().Count()), heard.Max(h => h.At));
    }

    /// <summary>How many rows of the three rounds can be filled with these topics: some are only for one round.</summary>
    public static int RowsFor(IEnumerable<StockTopic> topics) =>
        TopicRoundRules.Assign([.. from round in Enumerable.Range(1, BoardRules.RoundsCount) from _ in Enumerable.Range(0, BoardRules.TopicsPerRound) select round],
            topics.Where(t => !t.IsFinal).Select(t => t.Rounds).ToList()).Count(t => t != null);
}
