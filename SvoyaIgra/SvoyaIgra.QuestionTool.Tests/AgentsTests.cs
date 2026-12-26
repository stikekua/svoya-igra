using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>The screen with the access for agents.</summary>
public sealed class AgentsTests : IAsyncDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"agents-{Guid.NewGuid()}", "agents.json");
    private readonly ErrorStripViewModel _errors = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly List<AgentsViewModel> _screens = [];
    private readonly int _port = FreePort();

    public async ValueTask DisposeAsync()
    {
        foreach (var screen in _screens) await screen.StopAsync();
        if (Directory.Exists(Path.GetDirectoryName(_path))) Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>The program started once more.</summary>
    private AgentsViewModel Start()
    {
        var bank = new FakeBank();
        bank.Topic("Кино");
        var store = new FakeStore();
        var state = new BankState(bank, bank, store, _errors);
        var drafts = new DraftMedia(store);
        var agents = new AgentBank(state, bank.Card(state, store, _errors, drafts: drafts).Edit, new SetImporter(bank, store), drafts, new SameThread());
        _screens.Add(new AgentsViewModel(agents, new NoReview(), new AgentSettingsStore(_path), new AgentPort(_port), _dialogs, new SameThread(), _errors));
        return _screens[^1];
    }

    private string Copied(AgentsViewModel screen)
    {
        screen.CopyCommandCommand.Execute(null);
        return _dialogs.Copied!;
    }

    private static async Task<bool> GetsInAsync(string command)
    {
        try
        {
            await using var agent = await AgentServerTests.ConnectAsync(command);
            return (await agent.CallToolAsync("bank_overview")).IsError != true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    [Fact]
    public async Task The_access_is_off_until_the_user_turns_it_on_and_then_also_after_a_restart()
    {
        var first = Start();
        await first.ResumeAsync();
        Assert.False(first.IsOn);
        Assert.False(first.CopyCommandCommand.CanExecute(null));

        await first.ToggleCommand.ExecuteAsync(null);
        Assert.Null(_errors.Text);
        Assert.True(first is { IsOn: true, IsActive: true });
        var command = Copied(first);
        Assert.Contains($":{_port}/", command);
        Assert.True(await GetsInAsync(command));
        await first.StopAsync(); // the program ends

        var second = Start();
        await second.ResumeAsync();
        Assert.True(second.IsOn);
        Assert.True(await GetsInAsync(command));

        await second.ToggleCommand.ExecuteAsync(null);
        Assert.False(second is { IsOn: true } or { IsActive: true });
        Assert.False(await GetsInAsync(command));
        var third = Start();
        await third.ResumeAsync();
        Assert.False(third.IsOn);
    }

    [Fact]
    public async Task A_new_key_shuts_the_old_one_out()
    {
        var screen = Start();
        await screen.ToggleCommand.ExecuteAsync(null);
        var old = Copied(screen);

        screen.NewKeyCommand.Execute(null);
        Assert.True(await GetsInAsync(old)); // it only asks
        await screen.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.True(screen.IsOn);
        Assert.False(await GetsInAsync(old));
        Assert.True(await GetsInAsync(Copied(screen)));
    }

    [Fact]
    public async Task Two_copies_of_the_program_do_not_bring_an_old_key_back()
    {
        var (first, second) = (Start(), Start());
        await first.ToggleCommand.ExecuteAsync(null);
        var old = Copied(first);
        await second.ToggleCommand.ExecuteAsync(null); // the port is taken
        Assert.False(second.NewKeyCommand.CanExecute(null)); // the first one would go on with the old key

        first.NewKeyCommand.Execute(null);
        await first.Confirmation.ConfirmCommand.ExecuteAsync(null);
        await first.ToggleCommand.ExecuteAsync(null);
        await second.ToggleCommand.ExecuteAsync(null);

        Assert.True(second.IsOn);
        Assert.False(await GetsInAsync(old));
    }

    [Fact]
    public async Task Turned_on_before_the_start_is_over_it_is_not_started_twice()
    {
        var first = Start();
        await first.ToggleCommand.ExecuteAsync(null);
        await first.StopAsync();
        var second = Start(); // it was on when the program was closed
        await second.ToggleCommand.ExecuteAsync(null);

        await second.ResumeAsync();

        Assert.True(second.IsOn);
        Assert.Null(_errors.Text);
    }

    [Fact]
    public async Task A_taken_port_is_said_and_the_access_stays_off()
    {
        using var other = new TcpListener(IPAddress.Loopback, _port);
        other.Start();
        var screen = Start();

        await screen.ToggleCommand.ExecuteAsync(null);

        Assert.False(screen.IsOn);
        Assert.True(_errors.IsError);
        Assert.Contains($"Порт {_port} занят", _errors.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{\"IsOn\":true}")]
    [InlineData("{\"IsOn\":true,\"Key\":\"\"}")]
    public void A_damaged_file_means_off_with_a_new_key(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, content);

        var settings = new AgentSettingsStore(_path).Load();

        Assert.False(settings.IsOn);
        Assert.Equal(64, settings.Key.Length);
    }

    [Fact]
    public async Task The_log_shows_the_latest_calls_and_never_the_key()
    {
        var screen = Start();
        await screen.ToggleCommand.ExecuteAsync(null);
        var command = Copied(screen);
        await using var agent = await AgentServerTests.ConnectAsync(command);

        for (var i = 0; i <= AgentsViewModel.MaxCalls; i++) await agent.CallToolAsync("find_questions", new Dictionary<string, object?> { ["text"] = $"№{i}" });

        Assert.Equal(AgentsViewModel.MaxCalls, screen.Calls.Count);
        Assert.Equal($"text: №{AgentsViewModel.MaxCalls}", screen.Calls[0].Summary);
        Assert.All(screen.Calls, c => Assert.DoesNotContain(command.Split("Bearer ")[1].TrimEnd('"'), c.ToString()));
    }
}
