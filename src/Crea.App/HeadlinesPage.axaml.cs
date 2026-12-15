using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Crea.App.Resources;
using Crea.Core.Model;
using Crea.Presentation;

namespace Crea.App;

/// <summary>
/// The Headlines page (liferea's item list view and item view): Normal puts the item list above the
/// item view, Wide beside it. Item gestures: double click or Enter opens the link, middle click
/// toggles the read state, a click on the state icon or favicon toggles the flag, right click shows
/// the item menu.
/// </summary>
public sealed partial class HeadlinesPage : UserControl
{
    private MainViewModel? _main;

    /// <summary>Creates the page.</summary>
    public HeadlinesPage()
    {
        InitializeComponent();
        ItemList.DoubleTapped += OnDoubleTapped;
        ItemList.AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        ItemList.ContextRequested += OnContextRequested;
    }

    /// <summary>The size of the item list along the split (height in Normal, width in Wide).</summary>
    public double ListSize => LayoutGrid.RowDefinitions.Count > 1 ? LayoutGrid.RowDefinitions[0].ActualHeight : LayoutGrid.ColumnDefinitions.Count > 1 ? LayoutGrid.ColumnDefinitions[0].ActualWidth : 0;

    /// <summary>Connects the page to the window model and the item view.</summary>
    /// <param name="main">The window model.</param>
    /// <param name="itemView">The item view control.</param>
    public void Attach(MainViewModel main, Control itemView)
    {
        _main = main ?? throw new ArgumentNullException(nameof(main));
        DataContext = main.Items;
        ItemViewHost.Child = itemView;
    }

    /// <summary>Arranges the list and the item view (liferea moves its views between the Normal and Wide panes).</summary>
    /// <param name="wide">Wide (side by side) or Normal (stacked).</param>
    /// <param name="listSize">The saved list size (<c>last-wpane-pos</c> or <c>last-vpane-pos</c>), 0 for the default.</param>
    public void SetLayout(bool wide, double listSize)
    {
        LayoutGrid.RowDefinitions.Clear();
        LayoutGrid.ColumnDefinitions.Clear();
        GridLength first = listSize > 0 ? new GridLength(listSize) : new GridLength(wide ? 0.4 : 0.35, GridUnitType.Star);
        GridLength rest = new(1, GridUnitType.Star);
        if (wide)
        {
            LayoutGrid.ColumnDefinitions.Add(new ColumnDefinition(first));
            LayoutGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(4)));
            LayoutGrid.ColumnDefinitions.Add(new ColumnDefinition(rest));
        }
        else
        {
            LayoutGrid.RowDefinitions.Add(new RowDefinition(first));
            LayoutGrid.RowDefinitions.Add(new RowDefinition(new GridLength(4)));
            LayoutGrid.RowDefinitions.Add(new RowDefinition(rest));
        }

        Place(ItemList, 0, wide);
        Place(Splitter, 1, wide);
        Place(ItemViewHost, 2, wide);
        Splitter.ResizeDirection = wide ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        ItemList.ItemTemplate = (IDataTemplate)Resources[wide ? "WideRow" : "NormalRow"]!;
    }

    private static void Place(Control control, int index, bool wide)
    {
        Grid.SetRow(control, wide ? 0 : index);
        Grid.SetColumn(control, wide ? index : 0);
    }

    private static ItemRowViewModel? RowOf(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().Select(static control => control.DataContext).OfType<ItemRowViewModel>().FirstOrDefault();

    private static bool IsOnStateIcon(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().Any(static control => control.Name is "StateIcon" or "Favicon") == true;

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_main is not null && RowOf(e.Source) is ItemRowViewModel row)
        {
            _main.OpenItem(row);
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_main is null || RowOf(e.Source) is not ItemRowViewModel row)
        {
            return;
        }

        PointerPointProperties pointer = e.GetCurrentPoint(this).Properties;
        if (pointer.IsMiddleButtonPressed)
        {
            _main.Items.ToggleRead(row);
            e.Handled = true;
        }
        else if (pointer.IsLeftButtonPressed && IsOnStateIcon(e.Source))
        {
            _main.Items.ToggleFlag(row);
            e.Handled = true;
        }
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_main is not MainViewModel main || RowOf(e.Source) is not ItemRowViewModel row)
        {
            return;
        }

        ItemListViewModel items = main.Items;
        List<object> entries =
        [
            Entry("OpenInTab", () => main.OpenItem(row, LinkTarget.NewTab)),
            Entry("OpenInBrowser", () => main.OpenItem(row)),
            Entry("OpenInExternalBrowser", () => main.OpenItem(row, LinkTarget.External)),
        ];
        if (row.Item.Author is not null)
        {
            entries.Add(Entry("EmailTheAuthor", () => main.EmailAuthor(row)));
        }

        entries.Add(new Separator());
        IReadOnlyList<Node> bins = main.NewsBinTargets;
        if (bins.Count > 0)
        {
            entries.Add(new MenuItem { Header = AppText.Get("CopyToNewsBin"), ItemsSource = bins.Select(bin => Entry(bin.Title, () => main.CopyToNewsBin(row, bin), literal: true)).ToList() });
            entries.Add(new Separator());
        }

        entries.Add(Entry(main.BookmarkLabel, () => main.BookmarkItem(row), literal: true));
        entries.Add(Entry("CopyItemLocation", () => main.CopyItemLocation(row)));
        entries.Add(new Separator());
        entries.Add(Entry("ToggleReadStatus", () => items.ToggleRead(row)));
        entries.Add(Entry("ToggleItemFlag", () => items.ToggleFlag(row)));
        entries.Add(Entry("RemoveItem", () => items.Remove(row)));
        entries.Add(new Separator());
        entries.Add(new MenuItem
        {
            Header = AppText.Get("Sort"),
            ItemsSource = new object[]
            {
                Entry("SortByDate", () => items.SortBy(NodeSortColumn.Time)),
                Entry("SortByTitle", () => items.SortBy(NodeSortColumn.Title)),
                Entry("SortByFeed", () => items.SortBy(NodeSortColumn.Parent)),
                Entry("SortByStatus", () => items.SortBy(NodeSortColumn.State)),
                new Separator(),
                Entry("ReverseOrder", items.ToggleReverse),
            },
        });

        ContextMenu menu = new() { ItemsSource = entries };
        LastItemMenu = menu;
        menu.Open(ItemList);
        e.Handled = true;
    }

    /// <summary>The item menu opened last (tests look into it).</summary>
    internal ContextMenu? LastItemMenu { get; private set; }

    private static MenuItem Entry(string label, Action action, bool literal = false)
    {
        MenuItem item = new() { Header = literal ? label : AppText.Get(label) };
        item.Click += (_, _) => action();
        return item;
    }
}
