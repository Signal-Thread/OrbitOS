using Avalonia.Controls;

namespace OrbitOS.App.Views.Cards;

/// <summary>Where to sell or refine a material. Shared by the Mining and Salvage cards.</summary>
public partial class MaterialMarketView : UserControl
{
    /// <summary>Creates the view; the market is its data context.</summary>
    public MaterialMarketView() => InitializeComponent();
}
