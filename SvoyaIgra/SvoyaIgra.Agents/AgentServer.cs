using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

namespace SvoyaIgra.Agents;

/// <summary>
/// The MCP server for agents on this PC. It listens on 127.0.0.1 only and reads no configuration but its options: neither
/// appsettings.json nor ASPNETCORE_* can open it to the network.
/// </summary>
/// <param name="log">Told of every call, from any thread.</param>
public sealed class AgentServer(IAgentBank bank, Action<AgentCall> log) : IAsyncDisposable
{
    public const string Path = "/mcp";
    private const int MaxRequestBytes = 1024 * 1024, MaxArgument = 80;
    private static readonly TimeSpan StopTime = TimeSpan.FromSeconds(2);

    /// <summary>Russian as it is, not as \u041a…: every character costs the agent.</summary>
    private static readonly JsonSerializerOptions Json = new(McpJsonUtilities.DefaultOptions) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private WebApplication? _app;

    /// <summary>Null while it is off.</summary>
    public Uri? Address { get; private set; }

    /// <param name="review">Null: agents do not hear of the questions of the bot.</param>
    /// <exception cref="IOException">The port is taken.</exception>
    public async Task StartAsync(AgentServerOptions options, IAgentReview? review = null)
    {
        if (_app != null) throw new InvalidOperationException("The server is running already");
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Key);

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = MaxRequestBytes;
            kestrel.Listen(IPAddress.Loopback, options.Port);
        });
        builder.Services.AddRoutingCore();
        builder.Services.AddHostFiltering(o => (o.AllowedHosts, o.AllowEmptyHosts) = (["localhost", "127.0.0.1"], false));
        builder.Services.AddSingleton(bank);
        var server = builder.Services.AddMcpServer(o => (o.ServerInfo, o.ServerInstructions) =
                (new Implementation { Name = "svoya-igra", Title = "Svoya Igra: question bank", Version = "1.0" }, AgentInstructions.Text + (review == null ? "" : AgentInstructions.Review)))
            .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<BankTools>(Json)
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (request, cancellationToken) =>
            {
                var tool = request.Params.Name;
                try
                {
                    var result = await next(request, cancellationToken);
                    log(new AgentCall(DateTime.Now, tool, result.IsError == true, Summary(request.Params)));
                    return result;
                }
                catch (Exception e)
                {
                    log(new AgentCall(DateTime.Now, tool, true, e.GetBaseException().Message));
                    throw;
                }
            }));
        if (review != null)
        {
            builder.Services.AddSingleton(review);
            server.WithTools<SubmissionTools>(Json).WithPrompts<SubmissionPrompts>();
        }

        var app = builder.Build();
        app.UseHostFiltering(); // a page can give its own name the address 127.0.0.1
        app.Use((context, next) => CheckAsync(context, next, Encoding.UTF8.GetBytes($"Bearer {options.Key}")));
        app.MapMcp(Path);
        try
        {
            await app.StartAsync();
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
        _app = app;
        Address = new Uri(new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()), Path);
    }

    /// <summary>Running calls get two seconds to end.</summary>
    public async Task StopAsync()
    {
        if (_app is not { } app) return;
        (_app, Address) = (null, null);
        using var time = new CancellationTokenSource(StopTime);
        await app.StopAsync(time.Token);
        await app.DisposeAsync();
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private static Task CheckAsync(HttpContext context, RequestDelegate next, byte[] expected)
    {
        // Only a browser sends an Origin, and no page has any business here.
        if (context.Request.Headers.Origin.Count > 0) return Refuse(context, StatusCodes.Status403Forbidden);
        var given = Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString());
        return CryptographicOperations.FixedTimeEquals(given, expected) ? next(context) : Refuse(context, StatusCodes.Status401Unauthorized);
    }

    private static Task Refuse(HttpContext context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    private static string Summary(CallToolRequestParams call) => string.Join(", ", (call.Arguments ?? new Dictionary<string, JsonElement>())
        .Select(a => (a.Key, Value: a.Value.ToString().ReplaceLineEndings(" "))).Where(a => a.Value.Length > 0)
        .Select(a => $"{a.Key}: {(a.Value.Length > MaxArgument ? a.Value[..MaxArgument] + "…" : a.Value)}"));
}
