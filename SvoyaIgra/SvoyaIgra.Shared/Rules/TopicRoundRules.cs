using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Shared.Rules;

/// <summary>Which topic can be in which round of the board.</summary>
public static class TopicRoundRules
{
    public static bool Fits(TopicRounds rounds, int round) => rounds switch
    {
        TopicRounds.Any => true,
        TopicRounds.FirstOrSecond => round is 1 or 2,
        TopicRounds.SecondOrThird => round is 2 or 3,
        _ => round == (int)rounds,
    };

    /// <summary>For the host: "any", "1", "1, 2".</summary>
    public static string Text(TopicRounds rounds) => rounds == TopicRounds.Any ? "any" : string.Join(", ", ((int)rounds).ToString().ToCharArray());

    /// <summary>
    /// A topic for every row: the index of a topic of <paramref name="topics"/> per row of <paramref name="rowRounds"/>, or null
    /// where none is left. As many rows get one as the topics allow: a topic for two rounds gives way where another can only be in
    /// one of them. Which topics come up follows their order, so a random order gives a random board.
    /// </summary>
    public static IReadOnlyList<int?> Assign(IReadOnlyList<int> rowRounds, IReadOnlyList<TopicRounds> topics)
    {
        var rowOf = new int?[topics.Count];
        for (var row = 0; row < rowRounds.Count; row++) Place(row, new bool[topics.Count]);

        var result = new int?[rowRounds.Count];
        for (var topic = 0; topic < topics.Count; topic++)
            if (rowOf[topic] is { } row) result[row] = topic;
        return result;

        // A free topic, or else one whose row can take another instead.
        bool Place(int row, bool[] tried)
        {
            var fitting = Enumerable.Range(0, topics.Count).Where(t => Fits(topics[t], rowRounds[row])).ToList();
            foreach (var topic in fitting.Where(t => rowOf[t] == null).Concat(fitting.Where(t => rowOf[t] != null)).ToList())
            {
                if (tried[topic]) continue;
                tried[topic] = true;
                if (rowOf[topic] is { } other && !Place(other, tried)) continue;
                rowOf[topic] = row;
                return true;
            }
            return false;
        }
    }
}
