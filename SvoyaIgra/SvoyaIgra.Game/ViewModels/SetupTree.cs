using SvoyaIgra.Shared.Rules;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Game.ViewModels;

/// <summary>A round (or the final) in the Question setup tree, with its Cat, Auction and Daily Double counts.</summary>
public class SetupRoundNode : ViewModelBase
{
    public int Round { get; }
    public string Header => Round == BoardRules.FinalRound ? "Final" : $"Round {Round}";
    /// <summary>"🐱 1/2 · 🔨 0/2 · ⚡ 0/2"; empty for the final.</summary>
    public string Counts { get; }
    public ObservableCollection<SetupTopicNode> Topics { get; }
    public bool IsExpanded { get; set; } = true;

    public SetupRoundNode(int round, IEnumerable<BoardCellDto> cells)
    {
        Round = round;
        var list = cells.ToList();
        Counts = round == BoardRules.FinalRound ? ""
            : $"🐱 {list.Count(c => c.Special == SpecialKind.Cat)}/{SessionSetupService.MaxSpecialsPerRound} · " +
              $"🔨 {list.Count(c => c.Special == SpecialKind.Auction)}/{SessionSetupService.MaxSpecialsPerRound} · " +
              $"⚡ {list.Count(c => c.Special == SpecialKind.DailyDouble)}/{SessionSetupService.MaxSpecialsPerRound}";
        Topics = new ObservableCollection<SetupTopicNode>(list.GroupBy(c => c.Key.TopicOrder).OrderBy(g => g.Key)
            .Select(g => new SetupTopicNode(round, g.Key, g.OrderBy(c => c.Key.Level).ToList())));
    }
}

/// <summary>A topic row of the board; the marks say what needs a look.</summary>
public class SetupTopicNode : ViewModelBase
{
    public int Round { get; }
    public int TopicOrder { get; }
    public int TopicId { get; }
    public string Name { get; }
    /// <summary>⚠ empty or deleted question, ⛔ a player wrote in it, 🕘 played before, ✎ patched, ✓ chosen final.</summary>
    public string Marks { get; }
    public ObservableCollection<SetupCellNode> Cells { get; }
    public bool IsExpanded { get; set; }

    public SetupTopicNode(int round, int topicOrder, IReadOnlyList<BoardCellDto> cells)
    {
        Round = round;
        TopicOrder = topicOrder;
        TopicId = cells[0].TopicId;
        Name = cells[0].TopicName;
        Cells = new ObservableCollection<SetupCellNode>(cells.Select(c => new SetupCellNode(c)));
        Marks = string.Concat(
            cells.Any(c => c.Question == null) ? "⚠" : "",
            cells.Any(c => c.AuthorPlays) ? "⛔" : "",
            cells.Any(c => c.PlayedBefore.Count > 0) ? "🕘" : "",
            cells.Any(c => c.TextOverride != null || c.AnswerOverride != null) ? "✎" : "",
            cells.Any(c => c.Key.IsFinal && c.PlayedAt != null) ? "✔" : "");
    }
}

/// <summary>A cell: price, type and special icons, the start of its question.</summary>
public class SetupCellNode : ViewModelBase
{
    public BoardCellDto Cell { get; }
    public int Price { get; }
    /// <summary>The price on the board; empty for the final.</summary>
    public string PriceText => Cell.Key.IsFinal ? "" : Price.ToString();
    public string Icons { get; }
    public string Preview { get; }
    /// <summary>Nothing to expand; the style of the tree binds it for every row.</summary>
    public bool IsExpanded { get; set; }

    public SetupCellNode(BoardCellDto cell)
    {
        Cell = cell;
        Price = cell.Key.IsFinal ? 0 : BoardRules.Price(cell.Key.Round, cell.Key.Level);
        Icons = string.Concat(
            cell.Special switch { SpecialKind.Cat => "🐱", SpecialKind.Auction => "🔨", SpecialKind.DailyDouble => "⚡", _ => "" },
            cell.Question?.Type switch
            {
                QuestionType.Picture => "🖼", QuestionType.PictureSeries => "🖼🖼", QuestionType.Musical => "🎵", QuestionType.Video => "🎬", QuestionType.Choice => "☑", _ => "",
            },
            cell.Question == null ? "⚠" : "", cell.AuthorPlays ? "⛔" : "", cell.PlayedBefore.Count > 0 ? "🕘" : "",
            cell.TextOverride != null || cell.AnswerOverride != null ? "✎" : "", cell.PlayedAt != null ? "✔" : "");
        var text = cell.TextOverride ?? cell.Question?.Text ?? "(empty)";
        Preview = text.Length > 70 ? text[..70] + "…" : text;
    }
}
