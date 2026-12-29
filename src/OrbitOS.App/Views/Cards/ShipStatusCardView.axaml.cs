using Avalonia.Controls;

namespace OrbitOS.App.Views.Cards;

/// <summary>The combat console: the ship with its shield faces and hull, live and stock figures, guns, missiles and countermeasures.</summary>
public partial class ShipStatusCardView : UserControl
{
    /// <summary>Creates the view; the card is its data context.</summary>
    public ShipStatusCardView() => InitializeComponent();
}
