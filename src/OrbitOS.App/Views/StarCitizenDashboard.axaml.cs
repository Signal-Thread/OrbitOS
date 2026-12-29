using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OrbitOS.App.Resources;
using OrbitOS.App.ViewModels;
using OrbitOS.App.Settings;
using Nexus.UI.Views;
using Nexus.UI.Dashboard;
using Nexus.UI.Controls;
using Nexus.Core.Dashboard;

namespace OrbitOS.App.Views;

/// <summary>A way to move a card without dragging it.</summary>
public enum CardMove
{
    /// <summary>One place up its column.</summary>
    Up,
    /// <summary>One place down its column.</summary>
    Down,
    /// <summary>To the column on the left.</summary>
    Left,
    /// <summary>To the column on the right.</summary>
    Right,
}

/// <summary>
/// The Star Citizen dashboard, OrbitOS's main window content. Cards are dragged by their title between
/// masonry columns or moved from the keyboard, and the tab strip has the shared workspace tab menu.
/// </summary>
public partial class StarCitizenDashboard : UserControl
{
    /// <summary>Drag payload: the id of the card being carried.</summary>
    internal static readonly DataFormat<string> CardFormat =
        DataFormat.CreateInProcessFormat<string>("orbitos-dashboard-card");

    /// <summary>Creates the view.</summary>
    public StarCitizenDashboard()
    {
        InitializeComponent();

        // Tunnelling: the press has to be seen before the card's own controls get it.
        AddHandler(PointerPressedEvent, OnCardPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnCardKeyDown);
        AddHandler(DragDrop.DragOverEvent, OnCardDragOver);
        AddHandler(DragDrop.DropEvent, OnCardDrop);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearIndicator());
    }

    private StarCitizenViewModel? Vm => DataContext as StarCitizenViewModel;

    private Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;

    /// <summary>A press on a card's title starts a drag; anywhere else on a card is left to its controls.</summary>
    private async void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is not TextBlock title || !title.Classes.Contains("cardHeader")) return;
        if (CardOf(title) is not { } card) return;

        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(CardFormat, card.Id));
        try
        {
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        finally
        {
            ClearIndicator();
        }
    }

    private void OnCardDragOver(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(CardFormat)) return;
        e.Handled = true;
        if (Target(e) is not { } target)
        {
            e.DragEffects = DragDropEffects.None;
            ClearIndicator();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        ShowIndicator(target.Panel, target.Panel.IndicatorFor(target.Column, target.Before));
    }

    private void OnCardDrop(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(CardFormat)) return;
        e.Handled = true;
        ClearIndicator();

        if (e.DataTransfer.TryGetValue(CardFormat) is not { } id) return;
        if (Target(e) is not { } target || Vm is not { } vm) return;

        vm.PlaceCard(id, target.Column, target.Before is null ? null : CardOf(target.Before)?.Id, RenderedColumns(target.Panel));
    }

    /// <summary>Where every card is drawn right now, by card id.</summary>
    private static Dictionary<string, int> RenderedColumns(MasonryPanel panel)
    {
        var rendered = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in panel.Children)
            if (CardOf(child) is { } card) rendered[card.Id] = panel.RenderedColumn(child);
        return rendered;
    }

    // --- Moving a card without dragging it: Ctrl+Shift+arrow on one of its header buttons, or the menu of its "⋯" button.

    private const string CardButton = "cardButton";

    private void OnCardKeyDown(object? sender, KeyEventArgs e)
    {
        // Only on the header's own buttons: in a text box these keys select text.
        if (e.KeyModifiers != (KeyModifiers.Control | KeyModifiers.Shift)) return;
        if (e.Source is not Button button || !button.Classes.Contains(CardButton) || CardOf(button) is not { } card) return;
        CardMove? move = e.Key switch
        {
            Key.Up => CardMove.Up,
            Key.Down => CardMove.Down,
            Key.Left => CardMove.Left,
            Key.Right => CardMove.Right,
            _ => null,
        };
        if (move is not { } way) return;
        e.Handled = true;
        var focused = CardButtons(card).IndexOf(button);
        if (MoveCard(card, way)) FocusCardButton(card, focused);
    }

    private void OnMoveMenuOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout menu || (menu.Target?.DataContext as ScCardViewModel) is not { } card) return;
        foreach (var item in menu.Items.OfType<MenuItem>())
            item.IsEnabled = item.Tag is CardMove way && CanMoveCard(card, way);
    }

    private void OnMoveCard(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: CardMove way, DataContext: ScCardViewModel card } || !MoveCard(card, way)) return;
        // Once the menu has closed and tried to give the focus back to the button it came from, which is gone.
        Dispatcher.UIThread.Post(() => FocusCardButton(card, 0), DispatcherPriority.Loaded);
    }

    private bool CanMoveCard(ScCardViewModel card, CardMove way)
    {
        if (Vm is not { } vm || CardsPanel is not { } panel) return false;
        return way is CardMove.Up or CardMove.Down
            ? vm.CanStepCard(card.Id, way == CardMove.Up, RenderedColumns(panel))
            : SideTarget(panel, card, way == CardMove.Left ? -1 : 1) is not null;
    }

    private bool MoveCard(ScCardViewModel card, CardMove way)
    {
        if (Vm is not { } vm || CardsPanel is not { } panel) return false;
        if (way is CardMove.Up or CardMove.Down) return vm.StepCard(card.Id, way == CardMove.Up, RenderedColumns(panel));
        if (SideTarget(panel, card, way == CardMove.Left ? -1 : 1) is not { } target) return false;
        vm.PlaceCard(card.Id, target.Column, target.Before, RenderedColumns(panel));
        return true;
    }

    /// <summary>Where a card lands one column over at the height it is at now, as if dropped there; null past the edge.</summary>
    private (int Column, string? Before)? SideTarget(MasonryPanel panel, ScCardViewModel card, int step)
    {
        if (ScCardHost.ContainerFromItem(card) is not { } container || panel.RenderedColumn(container) is var from && from < 0) return null;
        var columns = panel.DropTargetAt(new Point(panel.Bounds.Width, 0)).Column + 1;
        var column = from + step;
        if (column < 0 || column + Math.Min(card.ColumnSpan, columns) > columns) return null;
        var (_, before) = panel.DropTargetAt(new Point((column + 0.5) * panel.Bounds.Width / columns, container.Bounds.Top));
        return (column, before is null ? null : CardOf(before)?.Id);
    }

    private List<Button> CardButtons(ScCardViewModel card)
        => ScCardHost.ContainerFromItem(card)?.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains(CardButton)).ToList() ?? [];

    /// <summary>Focus a moved card's button, which also scrolls to it. A move draws the cards afresh, so it is a new button.</summary>
    private void FocusCardButton(ScCardViewModel card, int index)
    {
        ScCardHost.UpdateLayout(); // at once, so that a held-down arrow key keeps moving the card
        CardButtons(card).ElementAtOrDefault(index)?.Focus(NavigationMethod.Tab);
    }

    private (MasonryPanel Panel, int Column, Control? Before)? Target(DragEventArgs e)
    {
        if (CardsPanel is not { } panel) return null;
        var point = e.GetPosition(panel);
        if (point.X < 0 || point.Y < 0 || point.X > panel.Bounds.Width) return null;
        var (column, before) = panel.DropTargetAt(point);
        return (panel, column, before);
    }

    private void ShowIndicator(MasonryPanel panel, Rect bar)
    {
        if (ScDropLine.Parent is not Visual overlay || panel.TranslatePoint(bar.Position, overlay) is not { } origin)
        {
            ClearIndicator();
            return;
        }

        Canvas.SetLeft(ScDropLine, origin.X);
        Canvas.SetTop(ScDropLine, origin.Y);
        ScDropLine.Width = bar.Width;
        ScDropLine.Height = bar.Height;
        ScDropLine.IsVisible = true;
    }

    private void ClearIndicator() => ScDropLine.IsVisible = false;

    private MasonryPanel? CardsPanel => ScCardHost.GetVisualDescendants().OfType<MasonryPanel>().FirstOrDefault();

    /// <summary>Walk out to the card whose template the visual belongs to.</summary>
    private static ScCardViewModel? CardOf(Visual source)
    {
        for (Visual? v = source; v is not null; v = v.GetVisualParent())
            if (v is ContentPresenter { DataContext: ScCardViewModel card } && v.GetVisualParent() is MasonryPanel) return card;
        return null;
    }

    /// <summary>Explains what the fabricator reader looks at, and turns it on only when the player agrees.</summary>
    private async void OnTurnOnFabricatorReader(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || OwnerWindow is not { } owner) return;
        if (await new ConsentWindow(OrbitOSApp.Identity, ConsentPrompts.FabricatorReader).ShowDialog<bool?>(owner) == true)
            vm.SetFabricatorReader(true);
    }

    private void OnTurnOffFabricatorReader(object? sender, RoutedEventArgs e) => Vm?.SetFabricatorReader(false);

    // --- Workspace tab menu. Each item carries its tab id in Tag.

    private static string? TabId(object? sender) => (sender as Control)?.Tag as string;

    private WorkspaceTabViewModel? Tab(object? sender)
        => Vm is { } vm && TabId(sender) is { } id ? vm.WorkspaceTabs.Tabs.FirstOrDefault(t => t.Id == id) : null;

    private async void OnRenameTab(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || Tab(sender) is not { } tab || OwnerWindow is not { } owner) return;
        var name = await Dialogs.PromptAsync(owner, WorkspaceStrings.MenuRename, tab.Name, WorkspaceStrings.RenameOk,
            WorkspaceLayout.MaxNameLength);
        if (name is not null) vm.WorkspaceTabs.Rename(tab.Id, name);
    }

    private async void OnTabCards(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || Tab(sender) is not { } tab || OwnerWindow is not { } owner) return;
        await Dialogs.CardPickerAsync(owner, WorkspaceStrings.CardsTitle(tab.Name), vm.WorkspaceTabs.CardPicker(tab.Id));
    }

    private void OnResetTabCards(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && TabId(sender) is { } id) vm.ResetTabCards(id);
    }

    private async void OnResetAllTabs(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || OwnerWindow is not { } owner) return;
        if (await Dialogs.ConfirmAsync(owner, WorkspaceStrings.ConfirmResetAll)) vm.ResetAllTabs();
    }

    private void OnMoveTabLeft(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && TabId(sender) is { } id) vm.WorkspaceTabs.MoveLeft(id);
    }

    private void OnMoveTabRight(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && TabId(sender) is { } id) vm.WorkspaceTabs.MoveRight(id);
    }

    private async void OnDeleteTab(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || Tab(sender) is not { } tab || OwnerWindow is not { } owner) return;
        if (vm.WorkspaceTabs.Tabs.Count <= 1) return;
        if (await Dialogs.ConfirmAsync(owner, WorkspaceStrings.ConfirmDelete(tab.Name))) vm.WorkspaceTabs.Delete(tab.Id);
    }
}
