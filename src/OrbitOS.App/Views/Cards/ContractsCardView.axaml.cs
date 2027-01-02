using Avalonia.Controls;
using Avalonia.Interactivity;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Views.Cards;

/// <summary>The tracked contract from telemetry, then the contracts from Game.log.</summary>
public partial class ContractsCardView : UserControl
{
    /// <summary>Creates the view; the card is its data context.</summary>
    public ContractsCardView() => InitializeComponent();

    private async void OnTurnOn(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ScContractsCard card) await ConsentPrompts.AskForReaderAsync(this, card.Sc, ScreenFeature.Contract);
    }

    private void OnTurnOff(object? sender, RoutedEventArgs e) => (DataContext as ScContractsCard)?.Sc.SetReader(ScreenFeature.Contract, false);
}
