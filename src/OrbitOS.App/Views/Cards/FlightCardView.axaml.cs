using Avalonia.Controls;

namespace OrbitOS.App.Views.Cards;

/// <summary>The vehicle being flown: dials, flight figures, IFCS switches, warning lamps and the quantum drive.</summary>
public partial class FlightCardView : UserControl
{
    /// <summary>Creates the view; the card is its data context.</summary>
    public FlightCardView() => InitializeComponent();
}
