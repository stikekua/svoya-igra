using System;
using System.Windows.Markup;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary>A game phase as the int that <c>GameViewModel.GamePhase</c> is: a trigger compares an enum value with it as unequal.</summary>
public class PhaseValue(GamePhaseEnum phase) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => (int)phase;
}
