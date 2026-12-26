using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Game.Services;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary><c>play:Media.Role="Intro"</c> on a MediaElement hands it to <see cref="PlayScreenMedia"/> once it is loaded. Outside the game (the preview of the Question tool) nothing plays it.</summary>
public static class Media
{
    public static readonly DependencyProperty RoleProperty = DependencyProperty.RegisterAttached("Role", typeof(MediaRole?), typeof(Media),
        new PropertyMetadata(null, (d, e) => ((MediaElement)d).Loaded += (_, _) => App.ServiceProvider?.GetRequiredService<PlayScreenMedia>().Attach((MediaRole)e.NewValue, (MediaElement)d)));

    public static MediaRole? GetRole(MediaElement element) => (MediaRole?)element.GetValue(RoleProperty);
    public static void SetRole(MediaElement element, MediaRole? role) => element.SetValue(RoleProperty, role);
}
