using System;
using System.Collections.Generic;
using System.Linq;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Game.ViewModels;

/// <summary>The rounds of one topic of the bank in the Question setup: what is chosen is stored at once.</summary>
public class TopicRoundsChoice(int topicId, TopicRounds value, Action<TopicRoundsChoice, TopicRounds> store) : ViewModelBase
{
    /// <summary>In the order of the rounds: any; 1; 1, 2; 2; 2, 3; 3.</summary>
    public static IReadOnlyList<KeyValuePair<TopicRounds, string>> All { get; } = Enum.GetValues<TopicRounds>()
        .Select(r => KeyValuePair.Create(r, TopicRoundRules.Text(r))).OrderBy(r => r.Key != TopicRounds.Any).ThenBy(r => r.Value, StringComparer.Ordinal).ToList();

    public int TopicId { get; } = topicId;

    public TopicRounds Value
    {
        get => value;
        set { if (value != Value) store(this, value); }
    }

    /// <summary>What the bank has now; also after a refusal, which puts the box back.</summary>
    public void Stored(TopicRounds rounds)
    {
        value = rounds;
        OnPropertyChanged(nameof(Value));
    }
}

/// <summary>A topic that can take the place of the selected one.</summary>
/// <param name="Rounds">Null for a final topic: it has none.</param>
public sealed record TopicOptionRow(TopicOptionDto Option, TopicRoundsChoice Rounds);
