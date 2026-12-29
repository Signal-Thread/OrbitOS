using Avalonia.Controls;

namespace OrbitOS.App.Views.Cards;

/// <summary>The shard, the connection, and the server and client frame rates.</summary>
public partial class PerformanceCardView : UserControl
{
    /// <summary>Creates the view; the card is its data context.</summary>
    public PerformanceCardView() => InitializeComponent();
}
