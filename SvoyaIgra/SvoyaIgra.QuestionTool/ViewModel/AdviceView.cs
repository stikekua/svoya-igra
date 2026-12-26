using FontAwesome.Sharp;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

public sealed record AdviceChange(string Name, string Before, string After);

/// <param name="IsMissing">The page does not say what the agent has quoted, or is not there.</param>
public sealed record AdviceSourceLine(string Site, string Url, string Quote, string CheckName, bool IsMissing);

public sealed record AdviceClaimLine(string ResultName, string Text, IReadOnlyList<AdviceSourceLine> Sources);

/// <summary>An advice in words.</summary>
/// <param name="now">The question it is about.</param>
public sealed class AdviceView(Advice advice, Correction now)
{
    public string Title { get; } = "Агент советует: " + advice.Verdict switch
    {
        AdviceVerdict.Good => "хорошо",
        AdviceVerdict.Fix => "исправить",
        AdviceVerdict.Reject => "не брать",
        _ => "посмотрите сами",
    };

    public IconChar Icon { get; } = advice.Verdict switch
    {
        AdviceVerdict.Good => IconChar.CircleCheck,
        AdviceVerdict.Fix => IconChar.PenToSquare,
        AdviceVerdict.Reject => IconChar.CircleXmark,
        _ => IconChar.Eye,
    };

    /// <summary>For the reviewer.</summary>
    public string Remark { get; } = advice.Remark.Length > 0 ? advice.Remark : advice.Note.Length > 0 ? "" : "Замечаний нет";

    /// <summary>What «Взять» puts into the field for the author.</summary>
    public string Note { get; } = advice.Note.Length > 0 ? $"Автору: {advice.Note}" : "";

    public IReadOnlyList<AdviceChange> Changes { get; } = advice.Correction is not { } to ? [] : new AdviceChange[]
    {
        new("Вопрос", now.Text, to.Text), new("Ответ", now.Answer, to.Answer), new("Цена", BankCounts.PriceOf(now.Level), BankCounts.PriceOf(to.Level)),
        new("Тип", BankCounts.TypeName(now.Type), BankCounts.TypeName(to.Type)),
    }.Where(c => c.Before != c.After).ToList();

    public IReadOnlyList<AdviceClaimLine> Claims { get; } = advice.Claims.Select(c => new AdviceClaimLine((c.Kind switch
    {
        ClaimKind.Answer => "Ответ: ",
        ClaimKind.OnlyAnswer => "Другие ответы: ",
        _ => "Факт: ",
    }) + (c.Kind, c.Result) switch
    {
        (ClaimKind.OnlyAnswer, ClaimResult.Confirmed) => "не подходят. ",
        (ClaimKind.OnlyAnswer, ClaimResult.Refuted) => "есть другой верный. ",
        (_, ClaimResult.Confirmed) => "подтверждено. ",
        (_, ClaimResult.Refuted) => "неверно. ",
        _ => "не ясно. ",
    }, c.Text, c.Sources.Select(s => new AdviceSourceLine(Uri.TryCreate(s.Url, UriKind.Absolute, out var uri) ? uri.Host : s.Url, s.Url, s.Quote, s.Check switch
    {
        QuoteCheck.Found => "— цитата найдена",
        QuoteCheck.Missing => "— цитаты на странице нет",
        QuoteCheck.NoPage => "— такой страницы нет",
        QuoteCheck.Unreachable => "— страница не открылась, проверьте сами",
        _ => "— не проверено",
    }, s.Check is QuoteCheck.Missing or QuoteCheck.NoPage)).ToList())).ToList();
}
