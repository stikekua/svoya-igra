using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.RegularExpressions;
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
    private readonly ConcurrentDictionary<string, (DateTime At, Task<string?> Text)> _pages = new(StringComparer.Ordinal);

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
                if (addresses.Length == 0) throw new HttpRequestException("Not a public address");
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
        claim with { Sources = await Task.WhenAll(claim.Sources.Select(async s => s with { Check = await CheckAsync(s) })) }));

    private async Task<QuoteCheck> CheckAsync(ClaimSource source)
    {
        if (!Uri.TryCreate(source.Url.Trim(), UriKind.Absolute, out var uri)) return QuoteCheck.Unreachable;
        var text = await PageAsync(uri);
        return text == null ? QuoteCheck.Unreachable
            : PageText.Letters(source.Quote) is { Length: > 0 } quote && text.Contains(quote, StringComparison.Ordinal) ? QuoteCheck.Found : QuoteCheck.Missing;
    }

    /// <summary>One page is often the source of several claims, and of the next try.</summary>
    private Task<string?> PageAsync(Uri uri)
    {
        var now = DateTime.UtcNow;
        foreach (var (key, page) in _pages) if (now - page.At > MaxAge) _pages.TryRemove(key, out _);
        return _pages.GetOrAdd(uri.GetLeftPart(UriPartial.Query), _ => (now, Task.Run(() => ReadAsync(uri)))).Text;
    }

    /// <summary>Null: it does not open, or has no text.</summary>
    private async Task<string?> ReadAsync(Uri uri)
    {
        try
        {
            for (var step = 0; step <= MaxRedirects; step++)
            {
                if (!_isPage(uri)) return null;
                using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
                {
                    uri = new Uri(uri, next);
                    continue;
                }
                if (!response.IsSuccessStatusCode) return null;
                var kind = response.Content.Headers.ContentType;
                var isPlain = kind?.MediaType == "text/plain";
                if (!isPlain && kind?.MediaType is not (null or "text/html" or "application/xhtml+xml")) return null;
                var page = PageText.Decode(await FirstBytesAsync(response), kind?.CharSet);
                return isPlain ? PageText.OfPlain(page) : PageText.OfHtml(page);
            }
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or SocketException or RegexMatchTimeoutException or UriFormatException or InvalidOperationException)
        {
            return null;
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
