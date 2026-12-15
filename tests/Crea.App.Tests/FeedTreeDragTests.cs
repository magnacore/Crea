using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crea.Core.Model;
using Crea.Presentation;
using Crea.Presentation.Tests;

namespace Crea.App.Tests;

/// <summary>Dragging nodes in the real feed list (liferea's feed list drag and drop), on the real main window.</summary>
public sealed class FeedTreeDragTests(HeadlessSession headless)
{
    private static readonly DataFormat<string> NodeFormat = DataFormat.CreateStringApplicationFormat("crea-node-id");

    /// <summary>Runs a test against a shown main window over the test feed list (Folder: A, B, Sub: D; then C).</summary>
    private Task Run(Func<Shell, MainWindow, Node, Task> test) => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        Node sub = shell.Runtime.FeedList.Registry.Create(NodeProviders.Folder);
        sub.Title = "Sub";
        sub.IsExpanded = true;
        shell.Runtime.FeedList.AddNode(sub, shell.Folder);
        Node d = shell.Runtime.FeedList.Registry.Create(NodeProviders.Feed);
        d.Title = "D";
        d.AttachSubscription(new Subscription("https://d.example/feed"));
        shell.Runtime.FeedList.AddNode(d, sub);
        using MainViewModel vm = shell.CreateMain(new FakeUi());
        MainWindow window = new(vm, shell.Runtime.Settings, FakeWebContentView.Create) { Width = 900, Height = 700 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await test(shell, window, sub);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The row of a node.</summary>
    private static Control Row(MainWindow window, Node node) =>
        window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == "RowRoot" && control.DataContext is FeedNodeViewModel row && row.Node == node);

    /// <summary>A point in a node's row, <paramref name="fraction"/> of the way down, in window coordinates.</summary>
    private static Point In(MainWindow window, Node node, double fraction)
    {
        Control row = Row(window, node);
        return row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height * fraction), window)!.Value;
    }

    private static DataTransfer Data(Node dragged)
    {
        DataTransfer data = new();
        data.Add(DataTransferItem.Create(NodeFormat, dragged.Id));
        return data;
    }

    /// <summary>Drags a node over a point without dropping it.</summary>
    private static void Over(MainWindow window, Node dragged, Point at)
    {
        DataTransfer data = Data(dragged);
        window.DragDrop(at, RawDragEventType.DragEnter, data, DragDropEffects.Move, RawInputModifiers.None);
        window.DragDrop(at, RawDragEventType.DragOver, data, DragDropEffects.Move, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Drags a node over a point and drops it there, as the platform's drag and drop would.</summary>
    private static void Drop(MainWindow window, Node dragged, Point at)
    {
        Over(window, dragged, at);
        window.DragDrop(at, RawDragEventType.Drop, Data(dragged), DragDropEffects.Move, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static Border Marker(MainWindow window) => window.FindControl<Border>("DropMarker")!;

    /// <summary>The marker's top edge relative to a node's row.</summary>
    private static double MarkerTopIn(MainWindow window, Node node)
    {
        Border marker = Marker(window);
        return marker.TranslatePoint(default, Row(window, node))!.Value.Y;
    }

    /// <summary>A point in the empty area below every row.</summary>
    private static Point BelowTheRows(MainWindow window)
    {
        TreeView tree = window.FindControl<TreeView>("FeedTree")!;
        return tree.TranslatePoint(new Point(tree.Bounds.Width / 2, tree.Bounds.Height - 10), window)!.Value;
    }

    [Fact]
    public Task AFolderIsTakenOutOfItsParentByDroppingItBeforeATopLevelRow() => Run((shell, window, sub) =>
    {
        Drop(window, sub, In(window, shell.Folder, 0.1));

        Assert.Same(shell.Runtime.FeedList.Root, sub.Parent);
        Assert.Equal(["Sub", "Folder", "C"], shell.Runtime.FeedList.Root.Children.Select(static node => node.Title));
        return Task.CompletedTask;
    });

    [Fact]
    public Task DroppingBelowEveryRowTakesAFolderToTheEndOfTheTopLevel() => Run((shell, window, sub) =>
    {
        Over(window, sub, BelowTheRows(window));
        Border marker = Marker(window);
        Assert.True(marker.IsVisible);
        Assert.Equal(2, marker.Height); // a line under the last row
        Assert.Equal(Row(window, shell.C).Bounds.Height - 1, MarkerTopIn(window, shell.C), 0);

        Drop(window, sub, BelowTheRows(window));

        Assert.Equal(["Folder", "C", "Sub"], shell.Runtime.FeedList.Root.Children.Select(static node => node.Title));
        Assert.False(Marker(window).IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheLineBelowEveryRowStartsAtTheTopLevelEvenUnderANestedRow() => Run((shell, window, sub) =>
    {
        shell.Runtime.FeedList.Move(shell.C, sub, -1); // the last row is now nested two levels deep
        Dispatcher.UIThread.RunJobs();

        Over(window, shell.A, BelowTheRows(window));

        Border marker = Marker(window);
        Assert.True(marker.IsVisible);
        Assert.Equal(0, marker.TranslatePoint(default, Row(window, shell.Folder))!.Value.X, 0); // indented as a top-level row
        Assert.Equal(Row(window, shell.C).Bounds.Height - 1, MarkerTopIn(window, shell.C), 0);
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheMarkerShowsALineBeforeAndAFrameForInto() => Run((shell, window, sub) =>
    {
        Over(window, shell.C, In(window, shell.Folder, 0.1));
        Assert.True(Marker(window).IsVisible);
        Assert.Equal(2, Marker(window).Height);
        Assert.Equal(-1, MarkerTopIn(window, shell.Folder), 0); // on the row's top edge

        Over(window, shell.C, In(window, sub, 0.5));
        Assert.True(Marker(window).IsVisible);
        Assert.Equal(new Thickness(2), Marker(window).BorderThickness); // a frame around the folder
        Assert.Equal(Row(window, sub).Bounds.Height, Marker(window).Height);

        Drop(window, shell.C, In(window, sub, 0.5));
        Assert.Same(sub, shell.C.Parent);
        Assert.Same(shell.C, sub.Children[^1]); // at the end, as liferea appended
        return Task.CompletedTask;
    });

    [Fact]
    public Task AFolderCannotGoIntoItsOwnChildAndNoMarkerSaysOtherwise() => Run((shell, window, sub) =>
    {
        Over(window, shell.Folder, In(window, sub, 0.5));
        Assert.False(Marker(window).IsVisible);

        Drop(window, shell.Folder, In(window, sub, 0.5));
        Assert.Same(shell.Runtime.FeedList.Root, shell.Folder.Parent);
        Assert.Same(shell.Folder, sub.Parent);
        return Task.CompletedTask;
    });

    [Fact]
    public Task FoldersAreReorderedAmongThemselves() => Run((shell, window, sub) =>
    {
        Drop(window, sub, In(window, shell.A, 0.1)); // before A, inside Folder

        Assert.Equal(["Sub", "A", "B"], shell.Folder.Children.Select(static node => node.Title));
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheMarkerGoesWhenTheDragLeaves() => Run((shell, window, sub) =>
    {
        Over(window, sub, In(window, shell.C, 0.1));
        Assert.True(Marker(window).IsVisible);

        window.DragDrop(new Point(800, 600), RawDragEventType.DragLeave, Data(sub), DragDropEffects.Move, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(Marker(window).IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ALinkDroppedFromElsewhereSubscribes() => Run((shell, window, sub) =>
    {
        DataTransfer link = new();
        link.Add(DataTransferItem.Create(DataFormat.Text, "https://dropped.example/feed"));
        Point at = In(window, shell.C, 0.5);
        window.DragDrop(at, RawDragEventType.DragEnter, link, DragDropEffects.Copy | DragDropEffects.Move, RawInputModifiers.None);
        window.DragDrop(at, RawDragEventType.DragOver, link, DragDropEffects.Copy | DragDropEffects.Move, RawInputModifiers.None);
        Assert.False(Marker(window).IsVisible); // nothing moves
        window.DragDrop(at, RawDragEventType.Drop, link, DragDropEffects.Copy | DragDropEffects.Move, RawInputModifiers.None);

        Settle(() => Subscribed(shell, "https://dropped.example/feed"));

        Assert.True(Subscribed(shell, "https://dropped.example/feed"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task TextThatIsNoWebAddressIsIgnored() => Run((shell, window, sub) =>
    {
        int before = shell.Runtime.FeedList.Nodes().Count();
        DataTransfer text = new();
        text.Add(DataTransferItem.Create(DataFormat.Text, "feed:|touch /tmp/owned"));
        Point at = In(window, shell.C, 0.5);
        window.DragDrop(at, RawDragEventType.DragOver, text, DragDropEffects.Copy, RawInputModifiers.None);
        window.DragDrop(at, RawDragEventType.Drop, text, DragDropEffects.Copy, RawInputModifiers.None);
        Settle(static () => false, rounds: 10);

        Assert.Equal(before, shell.Runtime.FeedList.Nodes().Count());
        return Task.CompletedTask;
    });

    /// <summary>
    /// Runs UI jobs until a condition holds or the rounds run out. Synchronous on purpose: awaiting
    /// inside a headless dispatch can stall, which turns a failing test into a hang.
    /// </summary>
    private static void Settle(Func<bool> done, int rounds = 100)
    {
        for (int round = 0; round < rounds && !done(); round++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static bool Subscribed(Shell shell, string url) =>
        shell.Runtime.FeedList.Nodes().Any(node => node.Subscription?.Source == url);
}
