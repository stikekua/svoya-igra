using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Agents;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>Pages of a small server on this PC, which the real checker would not open.</summary>
public sealed class SourceCheckerTests : IAsyncLifetime
{
    private const string Quote = "Нил — самая длинная река мира";
    private static readonly string Filler = string.Concat(Enumerable.Repeat("<p>Ещё немного текста на странице.</p>", 20));

    private readonly SourceChecker _checker = new(_ => true, uri => uri.Host != "forbidden.example", TimeSpan.FromSeconds(1));
    private readonly List<string> _asked = [];
    private WebApplication _site = null!;
    private string _address = "";

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRoutingCore();
        _site = builder.Build();
        void Page(string path, string html, string type = "text/html; charset=utf-8", Encoding? encoding = null) => _site.MapGet(path, async context =>
        {
            lock (_asked) _asked.Add(path);
            context.Response.ContentType = type;
            await context.Response.Body.WriteAsync((encoding ?? Encoding.UTF8).GetBytes(html));
        });
        Page("/plain", $"<html><body><p>{Quote}.</p>{Filler}</body></html>");
        // As Wikipedia writes it: tags and references inside, stresses, hard spaces, other quotation marks and dashes.
        Page("/wiki", $"<body><p><b>Ни́л</b>&nbsp;— <a href='/x'>самая</a> <i>длинная</i>&#160;река<sup id='c' class=\"reference\"><a>[12]</a></sup> мира</p>{Filler}</body>");
        Page("/without", $"<body><p>Амазонка — самая полноводная река.</p><script>var x = '{Quote}'</script><!-- {Quote} -->{Filler}</body>");
        Page("/old", $"<html><head><meta charset=windows-1251></head><body>{Quote}{Filler}</body></html>", "text/html", Windows1251());
        Page("/scripts", $"<body><div id=root></div><script>{Quote}</script></body>");
        Page("/pdf", Quote + Filler, "application/pdf");
        Page("/endless", $"<body>{Filler}" + new string('x', SourceChecker.MaxBytes) + Quote);
        Page("/numbers", $"<body>Население 1,5 млн человек, это 1 500 000 жителей. В 1912 году было −40 градусов, счёт 3:15.{Filler}</body>");
        Page("/marks", "<body>" + string.Concat(Enumerable.Repeat("\u0301\u0316", 300_000)) + Quote + Filler + "</body>");
        Page("/utf7", Quote + Filler, "text/html; charset=utf-7");
        Page("/strange", $"<body>&#xFFFE;&#xD800;{Quote}{Filler}</body>");
        _site.MapGet("/zip", context => { context.Response.Headers.ContentEncoding = "gzip"; context.Response.ContentType = "text/html"; return context.Response.WriteAsync(Quote + Filler); });
        _site.MapGet("/closed", context => { context.Response.StatusCode = 403; return context.Response.WriteAsync(Quote + Filler); });
        _site.MapGet("/moved", context => { context.Response.Redirect("/plain"); return Task.CompletedTask; });
        _site.MapGet("/circle", context => { context.Response.Redirect("/circle"); return Task.CompletedTask; });
        _site.MapGet("/away", context => { context.Response.Redirect("http://forbidden.example/"); return Task.CompletedTask; });
        _site.MapGet("/slow", async context => { await context.Response.WriteAsync("<body>"); await context.Response.Body.FlushAsync(); await Task.Delay(5000, context.RequestAborted).ContinueWith(_ => { }); });
        await _site.StartAsync();
        _address = _site.Urls.Single();
    }

    public async ValueTask DisposeAsync()
    {
        _checker.Dispose();
        await _site.DisposeAsync();
    }

    private static Encoding Windows1251()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1251);
    }

    private async Task<QuoteCheck[]> CheckAsync(SourceChecker checker, params (string Path, string Quote)[] sources) =>
        (await checker.CheckAsync([new Claim(ClaimKind.Fact, "T", ClaimResult.Confirmed, sources.Select(s => new ClaimSource(s.Path.StartsWith('/') ? _address + s.Path : s.Path, s.Quote)).ToList())]))[0]
        .Sources.Select(s => s.Check).ToArray();

    [Theory]
    [InlineData("/plain", QuoteCheck.Found)]
    [InlineData("/wiki", QuoteCheck.Found)]
    [InlineData("/old", QuoteCheck.Found)]
    [InlineData("/moved", QuoteCheck.Found)]
    [InlineData("/without", QuoteCheck.Missing)] // in a script or a comment nobody reads it
    [InlineData("/endless", QuoteCheck.Unreachable)] // of a page that long only the beginning is read
    [InlineData("/scripts", QuoteCheck.Unreachable)]
    [InlineData("/pdf", QuoteCheck.Unreachable)]
    [InlineData("/closed", QuoteCheck.Unreachable)]
    [InlineData("/nowhere", QuoteCheck.NoPage)]
    [InlineData("/marks", QuoteCheck.Found)] // in no time
    [InlineData("/utf7", QuoteCheck.Found)]
    [InlineData("/strange", QuoteCheck.Found)]
    [InlineData("/zip", QuoteCheck.Unreachable)]
    [InlineData("/circle", QuoteCheck.Unreachable)]
    [InlineData("/away", QuoteCheck.NoPage)]
    [InlineData("/slow", QuoteCheck.Unreachable)]
    public async Task A_quote_is_looked_for_on_the_page_itself(string path, QuoteCheck expected) => Assert.Equal([expected], await CheckAsync(_checker, (path, Quote)));

    [Fact]
    public async Task What_the_page_does_not_say_is_missing_and_a_page_is_opened_once()
    {
        Assert.Equal([QuoteCheck.Found, QuoteCheck.Missing, QuoteCheck.Found],
            await CheckAsync(_checker, ("/plain", "«нил» - САМАЯ длинная   река мира"), ("/plain", "Амазонка — самая длинная река мира"), ("/plain#part", Quote)));

        Assert.Equal(["/plain"], _asked);
    }

    [Theory]
    [InlineData("Население 1,5 млн человек", true)]
    [InlineData("население 1.5 млн человек", true)]
    [InlineData("Население 15 млн человек", false)]
    [InlineData("5 млн человек, это 1500000 жителей", false)] // the middle of a number
    [InlineData("это 1500000 жителей", true)]
    [InlineData("это 1 500 жителей в городе", false)]
    [InlineData("912 году было −40 градусов", false)]
    [InlineData("1912 году было -40 градусов", true)]
    [InlineData("1912 году было 40 градусов", false)]
    [InlineData("градусов, счёт 3:15", true)]
    [InlineData("градусов, счёт 315", false)]
    public async Task Numbers_are_what_they_are(string quote, bool isThere) =>
        Assert.Equal([isThere ? QuoteCheck.Found : QuoteCheck.Missing], await CheckAsync(_checker, ("/numbers", quote)));

    [Fact]
    public async Task A_host_that_is_not_there_is_no_page()
    {
        using var patient = new SourceChecker(_ => true, _ => true, TimeSpan.FromSeconds(20)); // some networks take their time to say no

        Assert.Equal([QuoteCheck.NoPage], await CheckAsync(patient, ("http://no-such-host.invalid/", Quote)));
    }

    [Fact]
    public async Task Where_an_address_leads_is_told()
    {
        var checkedClaims = await _checker.CheckAsync([new Claim(ClaimKind.Fact, "T", ClaimResult.Confirmed, [new ClaimSource(_address + "/moved", Quote)])]);

        Assert.Equal(_address + "/plain", checkedClaims[0].Sources[0].FinalUrl);
    }

    [Fact]
    public async Task Pages_of_this_PC_are_not_opened()
    {
        using var onlyPublic = new SourceChecker(SourceChecker.IsPublic, _ => true, TimeSpan.FromSeconds(1));
        using var real = new SourceChecker();

        Assert.Equal([QuoteCheck.NoPage, QuoteCheck.NoPage], await CheckAsync(onlyPublic, ("/plain", Quote), (_address.Replace("127.0.0.1", "localhost") + "/plain", Quote)));
        Assert.Equal([QuoteCheck.NoPage], await CheckAsync(real, ("/plain", Quote))); // not https either
        Assert.Empty(_asked);
    }

    /// <summary>The networks at home and at work, by their first two numbers, and their neighbours.</summary>
    [Theory]
    [InlineData(9, 255, true)]
    [InlineData(10, 0, false)]
    [InlineData(10, 255, false)]
    [InlineData(11, 0, true)]
    [InlineData(172, 15, true)]
    [InlineData(172, 16, false)]
    [InlineData(172, 31, false)]
    [InlineData(172, 32, true)]
    [InlineData(192, 167, true)]
    [InlineData(192, 168, false)]
    [InlineData(192, 169, true)]
    public void Private_networks_are_not_opened(byte first, byte second, bool expected) => Assert.Equal(expected, SourceChecker.IsPublic(new IPAddress([first, second, 1, 1])));

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("100.128.0.1", true)]
    [InlineData("192.0.1.1", true)]
    [InlineData("2a00:1450:4001:81b::200e", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("192.0.2.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::1", false)]
    [InlineData("::", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("64:ff9b::7f00:1", false)]
    [InlineData("2002:7f00:1::", false)]
    [InlineData("2001:0:7f00:1::", false)]
    [InlineData("2001:db8::1", false)]
    public void Only_public_addresses_are_opened(string address, bool expected) => Assert.Equal(expected, SourceChecker.IsPublic(IPAddress.Parse(address)));
}
