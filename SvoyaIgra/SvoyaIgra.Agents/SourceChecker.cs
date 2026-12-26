using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Agents;

/// <summary>
/// Opens the pages an agent names and looks for its quotes. The addresses come from outside, so only public ones are opened: the
/// address the connection really goes to is checked, also after a redirect.
/// </summary>
public sealed class SourceChecker : ISourceChecker, IDisposable
{
    public const int MaxBytes = 2 * 1024 * 1024;
    private const int MaxRedirects = 5;
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    private readonly HttpClient _http;
    private readonly Func<Uri, bool> _isPage;
    /// <param name="Check">When there is no text: why.</param>
    /// <param name="IsCut">Only the beginning was read.</param>
    private sealed record Page(string? Text, string? Url = null, bool IsCut = false, QuoteCheck Check = QuoteCheck.Unreachable);

    private static readonly Page Unreachable = new(null), Nowhere = new(null, Check: QuoteCheck.NoPage);

    private sealed class NotPublicException() : HttpRequestException("Not a public address");

    private readonly ConcurrentDictionary<string, (DateTime At, Task<Page> Page)> _pages = new(StringComparer.Ordinal);

    public SourceChecker() : this(IsPublic, uri => AdviceRules.SiteOf(uri.AbsoluteUri) != null, TimeSpan.FromSeconds(10)) { }

    /// <summary>For the tests, whose pages are on this PC.</summary>
    internal SourceChecker(Func<IPAddress, bool> isAllowed, Func<Uri, bool> isPage, TimeSpan time)
    {
        _isPage = isPage;
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, // each step is checked
            UseCookies = false,
            UseProxy = false, // behind one nobody knows where the connection goes
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = time,
            ConnectCallback = async (context, cancellationToken) =>
            {
                var addresses = (await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken)).Where(isAllowed).ToArray();
                if (addresses.Length == 0) throw new NotPublicException();
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        }) { Timeout = time };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; SourceCheck/1.0)");
        _http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,text/plain;q=0.8");
        _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ru,en;q=0.8");
    }

    public void Dispose() => _http.Dispose();

    /// <summary>All pages at the same time.</summary>
    public async Task<IReadOnlyList<Claim>> CheckAsync(IReadOnlyList<Claim> claims) => await Task.WhenAll(claims.Select(async claim =>
        claim with { Sources = await Task.WhenAll(claim.Sources.Select(CheckAsync)) }));

    private async Task<ClaimSource> CheckAsync(ClaimSource source)
    {
        if (!Uri.TryCreate(source.Url.Trim(), UriKind.Absolute, out var uri)) return source with { Check = QuoteCheck.NoPage };
        var page = await PageAsync(uri);
        return source with
        {
            FinalUrl = page.Url,
            Check = page.Text == null ? page.Check
                : PageText.Letters(source.Quote) is { Length: > 0 } quote && PageText.Contains(page.Text, quote) ? QuoteCheck.Found
                : page.IsCut ? QuoteCheck.Unreachable : QuoteCheck.Missing, // it may be further down
        };
    }

    /// <summary>One page is often the source of several claims, and of the next try.</summary>
    private Task<Page> PageAsync(Uri uri)
    {
        var now = DateTime.UtcNow;
        foreach (var (key, known) in _pages) if (now - known.At > MaxAge) _pages.TryRemove(key, out _);
        return _pages.GetOrAdd(uri.GetLeftPart(UriPartial.Query), _ => (now, Task.Run(() => ReadAsync(uri)))).Page;
    }

    private async Task<Page> ReadAsync(Uri uri)
    {
        try
        {
            for (var step = 0; step <= MaxRedirects; step++)
            {
                if (!_isPage(uri)) return Nowhere;
                using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
                {
                    uri = new Uri(uri, next);
                    continue;
                }
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return Nowhere;
                if (!response.IsSuccessStatusCode) return Unreachable;
                var kind = response.Content.Headers.ContentType;
                var isPlain = kind?.MediaType == "text/plain";
                if (!isPlain && kind?.MediaType is not (null or "text/html" or "application/xhtml+xml")) return Unreachable;
                var bytes = await FirstBytesAsync(response);
                var text = PageText.Decode(bytes, kind?.CharSet);
                return new Page(isPlain ? PageText.OfPlain(text) : PageText.OfHtml(text), uri.AbsoluteUri, bytes.Length == MaxBytes);
            }
            return Unreachable;
        }
        catch (HttpRequestException e) when (e is NotPublicException || e.InnerException is NotPublicException || e.HttpRequestError == HttpRequestError.NameResolutionError
            || e.InnerException is SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData })
        {
            return Nowhere;
        }
        catch (Exception)
        {
            return Unreachable; // whatever a page can do wrong, it is only one source
        }
    }

    private async Task<byte[]> FirstBytesAsync(HttpResponseMessage response)
    {
        // The timeout of the client ends with the headers.
        using var time = new CancellationTokenSource(_http.Timeout);
        await using var stream = await response.Content.ReadAsStreamAsync(time.Token);
        var page = new byte[MaxBytes];
        var length = await stream.ReadAtLeastAsync(page, MaxBytes, throwOnEndOfStream: false, time.Token);
        return page[..length];
    }

    /// <summary>Not this PC, not its network, and nothing that leads there by another way of writing it.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return b[0] switch
            {
                0 or 10 or 127 or >= 224 => false,
                100 => b[1] is < 64 or > 127,
                169 => b[1] != 254,
                172 => b[1] is < 16 or > 31,
                192 => b[1] != 168 && !(b[1] == 0 && b[2] is 0 or 2) && !(b[1] == 88 && b[2] == 99),
                198 => b[1] is not (18 or 19) && !(b[1] == 51 && b[2] == 100),
                203 => !(b[1] == 0 && b[2] == 113),
                _ => true,
            };
        // 2000::/3 is what is given out; of it 2001::/23 and 2002::/16 are tunnels and special uses, 2001:db8::/32 is for examples.
        return b[0] is >= 0x20 and <= 0x3f && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && (b[2] < 2 || (b[2] == 0x0d && b[3] == 0xb8)))
            && !(b[0] == 0x3f && b[1] == 0xff);
    }
}
