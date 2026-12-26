using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Agents;
using SvoyaIgra.QuestionTool.Services;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>The access for agents of this PC: on or off, how to connect one, and what they asked. Off until the user turns it on, and then also after a restart.</summary>
public partial class AgentsViewModel : ScreenViewModel
{
    public const int MaxCalls = 100;

    private readonly AgentServer _server;
    private readonly AgentSettingsStore _store;
    private readonly AgentPort _port;
    private readonly IToolDialogs _dialogs;
    private AgentSettings _settings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleLabel), nameof(Status))]
    [NotifyCanExecuteChangedFor(nameof(CopyCommandCommand), nameof(NewKeyCommand))]
    private bool _isOn;

    /// <summary>The latest first.</summary>
    public ObservableCollection<AgentCall> Calls { get; } = [];

    public ConfirmationViewModel Confirmation { get; } = new();

    public AgentsViewModel(IAgentBank bank, AgentSettingsStore store, AgentPort port, IToolDialogs dialogs, IUiThread ui, ErrorStripViewModel errors) : base(errors)
    {
        (_store, _port, _dialogs) = (store, port, dialogs);
        _settings = store.Load();
        _server = new AgentServer(bank, call => ui.Post(() => Add(call)));
    }

    public string ToggleLabel => IsOn ? "Выключить доступ" : "Включить доступ";

    public string Status => IsOn ? $"Доступ включён: {_server.Address}" : "Доступ выключен";

    public override Task OpenAsync() => Task.CompletedTask;

    /// <summary>When the program starts: as it was when it was closed.</summary>
    public Task ResumeAsync() => _settings.IsOn && !IsOn ? RunAsync(StartAsync) : Task.CompletedTask;

    public Task StopAsync() => _server.StopAsync();

    [RelayCommand]
    private Task ToggleAsync() => RunAsync(async () =>
    {
        if (IsOn) await StopServerAsync();
        else
        {
            _settings = _store.Load(); // another copy of the program may have changed the key
            await StartAsync();
        }
        Keep(_settings with { IsOn = IsOn });
    });

    private async Task StartAsync()
    {
        try
        {
            await _server.StartAsync(new AgentServerOptions(_port.Value, _settings.Key));
        }
        catch (IOException e)
        {
            throw new IOException($"Порт {_port.Value} занят, доступ для агентов выключен. Закройте другую копию Question Tool или задайте другой порт: Agents:Port в appsettings.json", e);
        }
        SetIsOn(true);
    }

    private async Task StopServerAsync()
    {
        await _server.StopAsync();
        SetIsOn(false);
    }

    private void SetIsOn(bool isOn) => IsActive = IsOn = isOn;

    private void Keep(AgentSettings settings)
    {
        _settings = settings;
        _store.Save(settings);
    }

    /// <summary>With the key, for a terminal of the same PC.</summary>
    [RelayCommand(CanExecute = nameof(IsOn))]
    private void CopyCommand()
    {
        _dialogs.CopyText($"claude mcp add --transport http --scope user svoyaigra {_server.Address} --header \"Authorization: Bearer {_settings.Key}\"");
        Errors.Show("Команда скопирована: выполните её в терминале. В ней ключ, не показывайте её другим");
    }

    /// <summary>Only where the server runs: a copy of the program without it would leave the old key working in the other one.</summary>
    [RelayCommand(CanExecute = nameof(IsOn))]
    private void NewKey() => Confirmation.Ask("Со старым ключом агенты больше не войдут: их придётся подключить заново.", "Сменить ключ", () => RunAsync(async () =>
    {
        if (IsOn) await StopServerAsync();
        Keep(_settings with { Key = AgentSettings.NewKey() });
        await StartAsync();
    }));

    private void Add(AgentCall call)
    {
        Calls.Insert(0, call);
        if (Calls.Count > MaxCalls) Calls.RemoveAt(MaxCalls);
    }
}
