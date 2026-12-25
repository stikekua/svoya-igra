using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Game.Views;
using SvoyaIgra.Game.Views.Questions;

namespace SvoyaIgra.Game.Services;

/// <summary>The windows beside the cockpit.</summary>
public interface IGameWindows
{
    bool IsPlayScreenOpen { get; }

    /// <summary>The play screen was opened or closed, also with the ✕ of its window.</summary>
    event Action PlayScreenChanged;

    void OpenPlayScreen();
    void ClosePlayScreen();

    /// <summary>Over everything and without a frame, or a window like any other.</summary>
    void LockPlayScreen(bool locked);

    void ShowQuestionsSetup();
    void CloseApp();
}

public sealed class GameWindows(IServiceProvider services) : IGameWindows
{
    private PlayScreenWindow _playScreen;

    public bool IsPlayScreenOpen => _playScreen != null;
    public event Action PlayScreenChanged;

    public void OpenPlayScreen()
    {
        if (_playScreen != null) return;
        _playScreen = services.GetRequiredService<PlayScreenWindow>();
        _playScreen.Closed += (_, _) =>
        {
            _playScreen = null;
            PlayScreenChanged?.Invoke();
        };
        _playScreen.WindowState = WindowState.Maximized;
        _playScreen.Show();
        PlayScreenChanged?.Invoke();
    }

    public void ClosePlayScreen() => _playScreen?.Close();

    public void LockPlayScreen(bool locked)
    {
        if (_playScreen == null) return;
        if (locked)
        {
            _playScreen.WindowState = WindowState.Normal; // maximized without a frame covers the taskbar only from normal
            _playScreen.WindowStyle = WindowStyle.None;
            _playScreen.WindowState = WindowState.Maximized;
            _playScreen.Topmost = true;
        }
        else
        {
            _playScreen.Topmost = false;
            _playScreen.WindowStyle = WindowStyle.SingleBorderWindow;
        }
    }

    public void ShowQuestionsSetup() => services.GetRequiredService<QuestionsSetupWindow>().ShowDialog();

    public void CloseApp() => Application.Current.Shutdown();
}
