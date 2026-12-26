using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using SvoyaIgra.Agents;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>The real server on a free port and the client of the same library: who gets in and who does not.</summary>
public sealed class AgentServerTests : IAsyncLifetime
{
    private const string Key = "test-key";
    private readonly OneTopic _bank = new();
    private readonly ConcurrentQueue<AgentCall> _calls = new();
    private readonly AgentServer _server;

    public AgentServerTests() => _server = new AgentServer(_bank, _calls.Enqueue);

    public async ValueTask InitializeAsync() => await _server.StartAsync(new AgentServerOptions(0, Key));
    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task An_agent_with_the_key_calls_the_tools_and_the_calls_are_logged()
    {
        await using var agent = await ConnectAsync(_server, Key);

        Assert.Contains(await agent.ListToolsAsync(), t => t.Name == "bank_overview" && t.ProtocolTool.Annotations?.ReadOnlyHint == true);
        var result = await agent.CallToolAsync("bank_overview", new Dictionary<string, object?> { ["lang"] = "ru" });

        Assert.NotEqual(true, result.IsError);
        Assert.Contains("Кино", TextOf(result)); // readable, not as \u041a…: every letter costs the agent
        Assert.Equal(("bank_overview", false, "lang: ru"), _calls.Select(c => (c.Tool, c.IsError, c.Summary)).Single());
    }

    [Fact]
    public async Task A_refusal_reaches_the_agent_in_words_and_a_failure_without_its_details()
    {
        await using var agent = await ConnectAsync(_server, Key);

        _bank.Fails = new AgentRefusedException("Такой темы нет");
        Assert.Contains("Такой темы нет", TextOf(await agent.CallToolAsync("bank_overview")));

        _bank.Fails = new InvalidOperationException("Server=secret-host");
        var failure = await agent.CallToolAsync("bank_overview");
        Assert.True(failure.IsError);
        Assert.DoesNotContain("secret-host", TextOf(failure));

        Assert.Equal(["Такой темы нет", "Server=secret-host"], _calls.Where(c => c.IsError).Select(c => c.Summary));
    }

    [Theory]
    [InlineData(null, null, null, HttpStatusCode.Unauthorized)]
    [InlineData("Bearer another", null, null, HttpStatusCode.Unauthorized)]
    [InlineData(Key, null, null, HttpStatusCode.Unauthorized)] // the key without "Bearer"
    [InlineData("Bearer " + Key, "http://localhost:3000", null, HttpStatusCode.Forbidden)]
    [InlineData("Bearer " + Key, "null", null, HttpStatusCode.Forbidden)]
    [InlineData("Bearer " + Key, null, "evil.example", HttpStatusCode.BadRequest)]
    [InlineData("Bearer " + Key, null, null, HttpStatusCode.OK)]
    public async Task Nobody_else_gets_in(string? authorization, string? origin, string? host, HttpStatusCode expected)
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, _server.Address)
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (authorization != null) request.Headers.TryAddWithoutValidation("Authorization", authorization);
        if (origin != null) request.Headers.Add("Origin", origin);
        if (host != null) request.Headers.Host = host;

        using var response = await http.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task The_environment_cannot_open_it_to_the_network()
    {
        var before = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://0.0.0.0:0");
        try
        {
            await using var server = new AgentServer(_bank, _ => { });
            await server.StartAsync(new AgentServerOptions(0, Key));

            Assert.Equal("127.0.0.1", server.Address!.Host);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", before);
        }
    }

    [Fact]
    public async Task A_taken_port_is_an_error_and_a_stopped_server_leaves_its_port()
    {
        var port = _server.Address!.Port;
        await using var second = new AgentServer(_bank, _ => { });

        await Assert.ThrowsAsync<IOException>(() => second.StartAsync(new AgentServerOptions(port, Key)));
        Assert.Null(second.Address);

        await _server.StopAsync();
        Assert.Null(_server.Address);
        await Assert.ThrowsAnyAsync<SocketException>(async () =>
        {
            using var socket = new TcpClient();
            await socket.ConnectAsync(IPAddress.Loopback, port);
        });

        await second.StartAsync(new AgentServerOptions(port, "another"));
        await using var agent = await ConnectAsync(second, "another");
        Assert.NotEmpty(await agent.ListToolsAsync());
    }

    /// <summary>With what the user copies for Claude Code.</summary>
    internal static Task<McpClient> ConnectAsync(string command)
    {
        var parts = System.Text.RegularExpressions.Regex.Match(command, "^claude mcp add --transport http --scope user svoyaigra (http://127.0.0.1:[0-9]+/mcp) --header \"Authorization: Bearer ([0-9a-f]{64})\"$");
        Assert.True(parts.Success, command);
        return ConnectAsync(new Uri(parts.Groups[1].Value), parts.Groups[2].Value);
    }

    internal static Task<McpClient> ConnectAsync(AgentServer server, string key) => ConnectAsync(server.Address!, key);

    private static Task<McpClient> ConnectAsync(Uri address, string key) => McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
    {
        Endpoint = address,
        TransportMode = HttpTransportMode.StreamableHttp,
        AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {key}" },
    }));

    internal static string TextOf(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    private sealed class OneTopic : IAgentBank
    {
        public Exception? Fails { get; set; }

        public Task<IReadOnlyList<AgentTopic>> GetTopicsAsync(string? lang, bool onlyIncomplete) =>
            Fails != null ? throw Fails : Task.FromResult<IReadOnlyList<AgentTopic>>([new AgentTopic(1, "Кино", "ru", "Round", [], 5, [])]);

        public Task<AgentPage> FindAsync(AgentSearch search) => throw new NotSupportedException();
        public Task<AgentCheck> CheckAsync(AgentQuestion question, int? questionId) => throw new NotSupportedException();
        public Task<AgentSetCheck> CheckSetAsync(string csv, string lang) => throw new NotSupportedException();
        public Task<AgentDraft> DraftNewAsync(AgentQuestion question, AgentNewTopic? newTopic, IReadOnlyList<AgentFile> files) => throw new NotSupportedException();
        public Task<AgentDraft> DraftChangeAsync(int id, string? version, AgentChange change, IReadOnlyList<AgentFile> files) => throw new NotSupportedException();
        public Task<IReadOnlyList<AgentDraft>> GetDraftsAsync() => throw new NotSupportedException();
    }
}
