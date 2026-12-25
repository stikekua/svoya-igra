using Microsoft.Extensions.DependencyInjection;

namespace SvoyaIgra.Game.ViewModels;

public class ViewModelLocator
{
    public GameViewModel GameViewModel
        => App.ServiceProvider.GetRequiredService<GameViewModel>();

    public QuestionsSetupViewModel QuestionsSetupViewModel
        => App.ServiceProvider.GetRequiredService<QuestionsSetupViewModel>();

    public Services.HostMessages HostMessages
        => App.ServiceProvider.GetRequiredService<Services.HostMessages>();

    public ThemeViewModel ThemeViewModel
        => App.ServiceProvider.GetRequiredService<ThemeViewModel>();

}