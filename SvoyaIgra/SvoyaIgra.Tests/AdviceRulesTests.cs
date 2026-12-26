using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class AdviceRulesTests
{
    private const string Quote = "the longest river of the world";

    private static ClaimSource At(string url, QuoteCheck check = QuoteCheck.NotChecked) => new(url, Quote, check);

    private static Claim Answer(ClaimResult result = ClaimResult.Confirmed, params ClaimSource[] sources) =>
        new(ClaimKind.Answer, "The Nile is the longest river", result, sources.Length > 0 ? sources : [At("https://a.com/1"), At("https://b.org/2")]);

    private static readonly Claim Only = new(ClaimKind.OnlyAnswer, "The Amazon is shorter", ClaimResult.Confirmed, []);

    private static IReadOnlyList<string> Problems(AdviceVerdict verdict, string? note, bool unseen, params Claim[] claims) => AdviceRules.ProblemsOf(verdict, note, note, claims, unseen);

    [Fact]
    public void A_good_question_has_its_answer_proved_on_two_sites_and_no_other_answer()
    {
        Assert.Empty(Problems(AdviceVerdict.Good, null, false, Answer(), Only));

        Assert.Contains("Answer", Assert.Single(Problems(AdviceVerdict.Good, null, false, Only)));
        Assert.Contains("OnlyAnswer", Assert.Single(Problems(AdviceVerdict.Good, null, false, Answer())));
        Assert.Contains("разных сайтах", Assert.Single(Problems(AdviceVerdict.Good, null, false, Answer(sources: At("https://a.com/1")), Only)));
        Assert.Contains("разных сайтах", Assert.Single(Problems(AdviceVerdict.Good, null, false, Answer(sources: [At("https://ru.wikipedia.org/1"), At("https://en.wikipedia.org/2")]), Only)));
        Assert.Contains("все утверждения", Assert.Single(Problems(AdviceVerdict.Good, null, false, Answer(ClaimResult.Unclear), Only)));
        Assert.Contains("все утверждения", Assert.Single(Problems(AdviceVerdict.Good, null, false, Answer(), Only with { Result = ClaimResult.Refuted })));
        Assert.Contains("файлы", Assert.Single(Problems(AdviceVerdict.Good, null, true, Answer(), Only)));
    }

    [Theory]
    [InlineData(AdviceVerdict.Fix)]
    [InlineData(AdviceVerdict.Unsure)]
    [InlineData(AdviceVerdict.Reject)]
    public void Any_other_verdict_says_why(AdviceVerdict verdict)
    {
        Assert.Contains("замечание", Assert.Single(Problems(verdict, " ", true, Answer(ClaimResult.Unclear))));
        Assert.Empty(Problems(verdict, "Why", true, Answer(ClaimResult.Unclear)));
        // A wrong fact is proved like a right one.
        Assert.Contains("разных сайтах", Assert.Single(Problems(verdict, "Why", false, Answer(ClaimResult.Refuted, At("https://a.com/1")))));
        Assert.Equal(verdict != AdviceVerdict.Reject, Problems(verdict, "Why", false).Count > 0); // a repeat needs no proof
    }

    [Fact]
    public void What_is_for_the_author_and_what_for_the_reviewer_are_two_things()
    {
        Claim[] claims = [Answer(ClaimResult.Unclear)];

        Assert.Contains("автору", Assert.Single(AdviceRules.ProblemsOf(AdviceVerdict.Fix, null, "For you", claims, false)));
        Assert.Contains("ревизору", Assert.Single(AdviceRules.ProblemsOf(AdviceVerdict.Unsure, "For the author", null, claims, false)));
    }

    [Fact]
    public void Sources_are_pages_with_a_quote()
    {
        IReadOnlyList<string> Of(ClaimSource source) => Problems(AdviceVerdict.Fix, "Why", false, Answer(ClaimResult.Unclear, source));

        foreach (var url in new[] { "http://a.com", "a.com/1", "", "ftp://a.com", "https://127.0.0.1/x", "https://[::1]/x", "https://localhost/x", "https://user@a.com/", "https://a.com:8443/", "file:///c:/x" })
            Assert.Contains("https", Assert.Single(Of(At(url))));
        Assert.Contains("цитата", Assert.Single(Of(new ClaimSource("https://a.com", "1912"))));
        Assert.Contains("цитата", Assert.Single(Of(new ClaimSource("https://a.com", "«… — 1912 — …» … … …")))); // long, and says nothing
        Assert.Contains("цитата", Assert.Single(Of(new ClaimSource("https://a.com", new string('x', AdviceRules.MaxQuote + 1)))));
        Assert.Contains("больше", Assert.Single(Problems(AdviceVerdict.Fix, "Why", false, [.. Enumerable.Repeat(Answer(), AdviceRules.MaxClaims + 1)])));
        Assert.Contains("источников больше", Assert.Single(Problems(AdviceVerdict.Fix, "Why", false, Answer(sources: [.. Enumerable.Range(0, AdviceRules.MaxSources + 1).Select(i => At($"https://a{i}.com"))]))));
    }

    [Theory]
    [InlineData("https://www.a.com/x", "a.com")]
    [InlineData("https://news.bbc.co.uk/x", "bbc.co.uk")]
    [InlineData("https://bbc.co.uk", "bbc.co.uk")]
    [InlineData("https://com.ru/x", "com.ru")]
    [InlineData("https://РФ.президент.рф/x", "xn--d1abbgf6aiiy.xn--p1ai")]
    public void Pages_of_one_site_are_one_source(string url, string site) => Assert.Equal(site, AdviceRules.SiteOf(url));

    [Theory]
    [InlineData(QuoteCheck.Found, QuoteCheck.Found, ClaimResult.Confirmed)]
    [InlineData(QuoteCheck.Found, QuoteCheck.Unreachable, ClaimResult.Confirmed)] // a closed site is not the fault of the agent
    [InlineData(QuoteCheck.Unreachable, QuoteCheck.Unreachable, ClaimResult.Unclear)] // nobody has seen it
    [InlineData(QuoteCheck.Found, QuoteCheck.Missing, ClaimResult.Unclear)]
    [InlineData(QuoteCheck.Found, QuoteCheck.NotChecked, ClaimResult.Unclear)]
    [InlineData(QuoteCheck.Found, QuoteCheck.NoPage, ClaimResult.Unclear)] // an invented address is no site
    public void A_fact_stands_only_with_quotes_that_are_there(QuoteCheck first, QuoteCheck second, ClaimResult expected)
    {
        var (verdict, claims) = AdviceRules.Settle(AdviceVerdict.Good, [Answer(sources: [At("https://a.com", first), At("https://b.org", second)]), Only]);

        Assert.Equal(expected, claims[0].Result);
        Assert.Equal(ClaimResult.Confirmed, claims[1].Result);
        Assert.Equal(expected == ClaimResult.Confirmed ? AdviceVerdict.Good : AdviceVerdict.Unsure, verdict);
        Assert.Equal(AdviceVerdict.Fix, AdviceRules.Settle(AdviceVerdict.Fix, claims).Verdict); // the reviewer reads why
    }

    [Fact]
    public void Two_addresses_of_one_page_are_one_source()
    {
        var claim = Answer(sources: [At("https://a.com/1", QuoteCheck.Found), At("https://short.er/x", QuoteCheck.Found) with { FinalUrl = "https://www.a.com/1" }]);

        Assert.Equal(AdviceVerdict.Unsure, AdviceRules.Settle(AdviceVerdict.Good, [claim, Only]).Verdict);
    }

    [Fact]
    public void A_missing_quote_does_not_count_beside_two_good_ones()
    {
        var claim = Answer(sources: [At("https://a.com", QuoteCheck.Missing), At("https://b.org", QuoteCheck.Found), At("https://c.net", QuoteCheck.Found)]);

        Assert.Equal(AdviceVerdict.Good, AdviceRules.Settle(AdviceVerdict.Good, [claim, Only]).Verdict);
    }
}
