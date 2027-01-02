using Avalonia.Controls;
using Avalonia.Interactivity;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Views.Cards;

/// <summary>The player's rank with each faction, and the switch of its reader.</summary>
public partial class ReputationCardView : UserControl
{
    /// <summary>Creates the view; the card is its data context.</summary>
    public ReputationCardView() => InitializeComponent();

    private async void OnTurnOn(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ScReputationCard card) await ConsentPrompts.AskForReaderAsync(this, card.Sc, ScreenFeature.Reputation);
    }

    private void OnTurnOff(object? sender, RoutedEventArgs e) => (DataContext as ScReputationCard)?.Sc.SetReader(ScreenFeature.Reputation, false);
}
