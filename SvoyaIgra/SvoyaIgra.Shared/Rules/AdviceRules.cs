namespace SvoyaIgra.Shared.Rules;

/// <summary>What an agent thinks of a question somebody sent. Only an advice: the reviewer decides.</summary>
public enum AdviceVerdict
{
    Good,
    /// <summary>Something has to be corrected.</summary>
    Fix,
    Reject,
    /// <summary>The reviewer has to look: something could not be settled.</summary>
    Unsure,
}

public enum ClaimKind
{
    /// <summary>The answer is right.</summary>
    Answer,
    /// <summary>No other answer is right too. It is reasoned, not looked up: there is no page that says so.</summary>
    OnlyAnswer,
    /// <summary>Something else the question says: a date, a number, a name.</summary>
    Fact,
}

public enum ClaimResult { Confirmed, Refuted, Unclear }

/// <summary>What the program found when it opened the page itself.</summary>
public enum QuoteCheck
{
    NotChecked,
    Found,
    /// <summary>The page is there and does not say so.</summary>
    Missing,
    /// <summary>The page does not open for a program, has no text or is too long: that says nothing about the quote.</summary>
    Unreachable,
    /// <summary>There is no such page.</summary>
    NoPage,
}

/// <param name="Quote">Word for word from the page.</param>
/// <param name="FinalUrl">Where the address leads; null: nobody has gone there yet.</param>
public sealed record ClaimSource(string Url, string Quote, QuoteCheck Check = QuoteCheck.NotChecked, string? FinalUrl = null)
{
    /// <summary>Two addresses of one page are one source.</summary>
    public string? Site => AdviceRules.SiteOf(FinalUrl ?? Url);
}

public sealed record Claim(ClaimKind Kind, string Text, ClaimResult Result, IReadOnlyList<ClaimSource> Sources);

/// <summary>What an advice has to prove. Messages are in Russian, for the agent and for the user.</summary>
public static class AdviceRules
{
    public const int MaxClaims = 8, MaxSources = 4, MaxText = 500, MinQuote = 15, MaxQuote = 300;

    /// <summary>A fact counts with sources on so many different sites.</summary>
    public const int Sites = 2;

    /// <summary>Why the advice is not taken; empty: it is.</summary>
    /// <param name="unseenFiles">The question has a picture the agent did not look at, or a file it cannot look at.</param>
    /// <param name="note">For the author of the question.</param>
    /// <param name="remark">For the reviewer alone.</param>
    public static IReadOnlyList<string> ProblemsOf(AdviceVerdict verdict, string? note, string? remark, IReadOnlyList<Claim> claims, bool unseenFiles)
    {
        var problems = new List<string>();
        if (verdict is AdviceVerdict.Fix or AdviceVerdict.Reject && string.IsNullOrWhiteSpace(note)) problems.Add("нужно замечание автору (note): что исправить или почему нет");
        if (verdict == AdviceVerdict.Unsure && string.IsNullOrWhiteSpace(remark)) problems.Add("нужно замечание ревизору (forReviewer): что проверить самому");
        // What is not wanted for another reason, a repeat for example, needs no proof.
        if (verdict != AdviceVerdict.Reject && claims.All(c => c.Kind != ClaimKind.Answer)) problems.Add($"нет утверждения {nameof(ClaimKind.Answer)}: верен ли ответ");
        if (claims.Count > MaxClaims) problems.Add($"утверждений больше {MaxClaims}");
        foreach (var claim in claims) problems.AddRange(ProblemsOf(claim));
        if (verdict == AdviceVerdict.Good)
        {
            if (claims.All(c => c.Kind != ClaimKind.OnlyAnswer)) problems.Add($"нет утверждения {nameof(ClaimKind.OnlyAnswer)}: почему другой ответ не подходит");
            if (claims.Any(c => c.Result != ClaimResult.Confirmed)) problems.Add("«хорошо» только если подтверждены все утверждения");
            if (unseenFiles) problems.Add("«хорошо» только если просмотрены все файлы: видео и звук посмотрит человек");
        }
        return problems.Distinct().ToList();
    }

    private static IEnumerable<string> ProblemsOf(Claim claim)
    {
        var text = claim.Text.Trim();
        var name = text.Length > 60 ? text[..60] + "…" : text;
        if (text.Length is 0 or > MaxText) yield return $"утверждение: от 1 до {MaxText} символов";
        if (claim.Sources.Count > MaxSources) yield return $"«{name}»: источников больше {MaxSources}";
        foreach (var source in claim.Sources)
        {
            if (SiteOf(source.Url) == null) yield return $"«{name}»: источник — полный адрес https";
            if (source.Quote.Count(char.IsLetterOrDigit) < MinQuote || source.Quote.Trim().Length > MaxQuote) yield return $"«{name}»: цитата дословно, от {MinQuote} букв и цифр до {MaxQuote} символов";
        }
        if (NeedsSources(claim) && claim.Sources.Select(s => s.Site).Distinct().Count(s => s != null) < Sites)
            yield return $"«{name}»: для «подтверждено» и «неверно» нужны источники на {Sites} разных сайтах, иначе это {nameof(ClaimResult.Unclear)}";
    }

    private static bool NeedsSources(Claim claim) => claim.Kind != ClaimKind.OnlyAnswer && claim.Result != ClaimResult.Unclear;

    /// <summary>
    /// After the program has opened the pages. A fact stands with <see cref="Sites"/> sites that do not lack its quote, at least
    /// one of which was seen to have it. A good question with a fact that does not stand is one for the reviewer.
    /// </summary>
    public static (AdviceVerdict Verdict, IReadOnlyList<Claim> Claims) Settle(AdviceVerdict verdict, IReadOnlyList<Claim> claims)
    {
        var settled = claims.Select(c => !NeedsSources(c) || Stands(c) ? c : c with { Result = ClaimResult.Unclear }).ToList();
        return (verdict == AdviceVerdict.Good && settled.Any(c => c.Result != ClaimResult.Confirmed) ? AdviceVerdict.Unsure : verdict, settled);
    }

    private static bool Stands(Claim claim)
    {
        var kept = claim.Sources.Where(s => s.Check is QuoteCheck.Found or QuoteCheck.Unreachable).ToList();
        return kept.Any(s => s.Check == QuoteCheck.Found) && kept.Select(s => s.Site).Distinct().Count() >= Sites;
    }

    /// <summary>
    /// "wikipedia.org" for every Wikipedia: pages of one site are one source. Null: not an address of a page on the web.
    /// </summary>
    public static string? SiteOf(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0 || uri.HostNameType != UriHostNameType.Dns) return null;
        var labels = uri.IdnHost.TrimEnd('.').ToLowerInvariant().Split('.');
        if (labels.Length < 2) return null;
        // "bbc.co.uk": the country has names of its own below it.
        var isBelowCountry = labels.Length > 2 && labels[^1].Length == 2 && labels[^2] is ("co" or "com" or "org" or "net" or "ac" or "gov" or "edu");
        return string.Join('.', labels[^(isBelowCountry ? 3 : 2)..]);
    }
}
