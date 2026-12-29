using Avalonia.Controls;

namespace OrbitOS.App.Views.Cards;

/// <summary>The tracked contract from telemetry, then the contracts from Game.log.</summary>
public partial class ContractsCardView : UserControl
{
    /// <summary>Creates the view; the card is its data context.</summary>
    public ContractsCardView() => InitializeComponent();
}
