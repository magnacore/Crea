using Avalonia.Controls;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crea.Presentation;
using Crea.Presentation.Tests;

namespace Crea.App.Tests;

/// <summary>The real main window, built headlessly with web views that have no browser.</summary>
public sealed class MainWindowTests(HeadlessSession headless)
{
    [Fact]
    public Task TheHeaderButtonsSayWhatTheyDoEvenWhenGreyedOut() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        using MainViewModel vm = shell.CreateMain(new FakeUi { Posting = static action => Dispatcher.UIThread.Post(action) });
        MainWindow window = new(vm, shell.Runtime.Settings, FakeWebContentView.Create);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            (string Name, string Tip)[] expected =
            [
                ("PreviousItemButton", "Previous Item"), ("NextItemButton", "Next Item"), ("NextUnreadButton", "Next Unread Item"),
                ("MarkReadButton", "Mark Items Read"), ("SearchButton", "Search All Feeds ..."), ("MenuButton", "Open Menu"),
            ];
            foreach ((string name, string tip) in expected)
            {
                Control button = window.FindControl<Control>(name)!;
                Assert.Equal(tip, ToolTip.GetTip(button));
                Assert.True(ToolTip.GetShowOnDisabled(button), name);
            }

            Assert.False(window.FindControl<Control>("PreviousItemButton")!.IsEnabled); // nothing read yet: greyed, yet explained
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task RightClickingAHeadlineOffersToCopyItsLink() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        FakeUi ui = new() { Posting = static action => Dispatcher.UIThread.Post(action) };
        shell.AddItem(shell.A, "yt:video:abc", title: "A video", link: "https://www.youtube.com/watch?v=abc");
        using MainViewModel vm = shell.CreateMain(ui);
        MainWindow window = new(vm, shell.Runtime.Settings, FakeWebContentView.Create) { Width = 900, Height = 700 };
        try
        {
            window.Show();
            shell.Runtime.FeedList.Selected = shell.A;
            Dispatcher.UIThread.RunJobs();
            Control row = window.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.DataContext is ItemRowViewModel);

            ContextRequestedEventArgs request = new() { RoutedEvent = Control.ContextRequestedEvent, Source = row };
            row.RaiseEvent(request);
            Dispatcher.UIThread.RunJobs();

            Assert.True(request.Handled);
            ContextMenu menu = window.GetVisualDescendants().OfType<HeadlinesPage>().Single().LastItemMenu!;
            Assert.True(menu.IsOpen);
            MenuItem copy = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Crea.App.Resources.AppText.Get("CopyItemLocation")));
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Equal(["https://www.youtube.com/watch?v=abc"], ui.Copied);
        }
        finally
        {
            window.Close();
        }
    });


    [Fact]
    public Task ClickingAHeadlineAfterReversingTheOrderDoesNotCrash() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        for (int day = 0; day < 60; day++)
        {
            shell.AddItem(shell.A, "item" + day, day: day, title: "Item " + day);
        }

        using MainViewModel vm = shell.CreateMain(new FakeUi { Posting = static action => Dispatcher.UIThread.Post(action) });
        MainWindow window = new(vm, shell.Runtime.Settings, FakeWebContentView.Create) { Width = 900, Height = 700 };
        try
        {
            window.Show();
            shell.Runtime.FeedList.Selected = shell.A;
            Dispatcher.UIThread.RunJobs();
            Click(window, Rows(window)[1]); // the user selects a headline
            Click(window, Rows(window)[2], Avalonia.Input.MouseButton.Right); // and right-clicks one for the menu (which selects it too)

            vm.Items.ToggleReverse(); // the item menu's Reverse Order
            Dispatcher.UIThread.RunJobs();
            ListBoxItem first = Rows(window)[0];
            Click(window, first); // crashed: the list's selection held an index the rows no longer had

            Assert.Same(first.DataContext, vm.Items.Selected); // the row clicked is the row selected
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The headline rows the user can see, top to bottom (not recycled ones parked outside the list).</summary>
    [Fact]
    public Task ClickingFromHeadlineToHeadlineInAFolderThatHidesReadOnesDoesNotCrash() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        for (int day = 0; day < 20; day++)
        {
            shell.AddItem(day % 2 == 0 ? shell.A : shell.B, "item" + day, day: day, title: "Item " + day);
        }

        Assert.True(shell.Runtime.Settings.FolderDisplayHideRead); // liferea's default: a folder lists only unread headlines
        using MainViewModel vm = shell.CreateMain(new FakeUi { Posting = static action => Dispatcher.UIThread.Post(action) });
        MainWindow window = new(vm, shell.Runtime.Settings, FakeWebContentView.Create) { Width = 900, Height = 700 };
        try
        {
            window.Show();
            shell.Runtime.FeedList.Selected = shell.Folder;
            Dispatcher.UIThread.RunJobs();
            Click(window, Rows(window)[0]); // the newest, read: reversing makes it the last row, and it leaves the list once another headline is selected
            vm.Items.ToggleReverse();
            Dispatcher.UIThread.RunJobs();

            ItemRowViewModel read = vm.Items.Selected!;
            ListBoxItem first = Rows(window).First(row => row.DataContext != read);
            Click(window, first); // the read headline was removed inside the list's own selection change: crash

            Assert.Same(first.DataContext, vm.Items.Selected);
            Assert.DoesNotContain(read, vm.Items.Rows); // a read headline leaves a folder that hides them
        }
        finally
        {
            window.Close();
        }
    });

    private static List<ListBoxItem> Rows(Window window)
    {
        ListBox list = window.GetVisualDescendants().OfType<ListBox>().Single(static box => box.Name == "ItemList");
        Rect visible = new(list.TranslatePoint(default, window)!.Value, list.Bounds.Size);
        return [.. window.GetVisualDescendants().OfType<ListBoxItem>()
            .Where(item => item.DataContext is ItemRowViewModel && item.IsEffectivelyVisible && visible.Contains(new Rect(item.TranslatePoint(default, window)!.Value, item.Bounds.Size)))
            .OrderBy(item => item.TranslatePoint(default, window)!.Value.Y)];
    }

    private static void Click(Window window, Control control, Avalonia.Input.MouseButton button = Avalonia.Input.MouseButton.Left)
    {
        Avalonia.Point at = control.TranslatePoint(new Avalonia.Point(10, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, button);
        window.MouseUp(at, button);
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task TheAppsPostRunsAfterTheCurrentInputNotDuringIt() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        AvaloniaUiServices ui = new(shell.Runtime, Crea.Platform.OperatingSystemKind.Linux);
        bool ran = false;

        ui.Post(() => ran = true);
        Assert.False(ran); // a list's selection change finishes first

        Dispatcher.UIThread.RunJobs();
        Assert.True(ran);
    });

    [Fact]
    public Task WithoutATrayHostPluginsGetNoTrayIcon() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        using MainViewModel vm = shell.CreateMain(new FakeUi());
        MainWindow window = new(vm, shell.Runtime.Settings, FakeWebContentView.Create);
        try
        {
            WindowShell plugins = new(window, new FakeUi(), vm, new Border()) { HasNotificationArea = false };

            // No icon, so the tray plugin cannot make closing the window hide it: Crea quits.
            Assert.Null(plugins.CreateTrayIcon("Crea"));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task TheSaveLinkButtonSitsInTheHeaderAndSavesTheSelectedLink() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        string folder = Directory.CreateTempSubdirectory("crea-savelink-").FullName;
        using MainViewModel vm = shell.CreateMain(new FakeUi { Posting = static action => Dispatcher.UIThread.Post(action) });
        MainWindow window = new(vm, shell.Runtime.Settings, FakeWebContentView.Create) { Width = 900, Height = 700 };
        try
        {
            shell.Runtime.Settings.SaveLinkFile = Path.Combine(folder, "youtube.txt");
            shell.AddItem(shell.A, "v1", link: "https://www.youtube.com/watch?v=abc");
            window.Show();
            shell.Runtime.FeedList.Selected = shell.A;
            Dispatcher.UIThread.RunJobs();
            Click(window, Rows(window)[0]);

            Button button = window.FindControl<Button>("SaveLinkButton")!;
            Assert.Equal("Save Link", button.Content);
            Assert.Equal(Crea.App.Resources.AppText.Get("SaveLinkTip"), ToolTip.GetTip(button));
            button.Command!.Execute(button.CommandParameter);

            Assert.Equal("https://www.youtube.com/watch?v=abc\n", File.ReadAllText(Path.Combine(folder, "youtube.txt")));
        }
        finally
        {
            window.Close();
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public Task AToastIsItsOwnWindowAboveTheWebViewAndGoesWithTheWindow() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        using MainViewModel vm = shell.CreateMain(new FakeUi());
        MainWindow window = new(vm, shell.Runtime.Settings, FakeWebContentView.Create) { Width = 900, Height = 700 };
        try
        {
            window.Show();
            Avalonia.Controls.Primitives.Popup toast = window.FindControl<Avalonia.Controls.Primitives.Popup>("ToastPopup")!;
            Assert.False(toast.IsOpen);

            vm.ShowToast("Link saved to youtube.txt.");
            Dispatcher.UIThread.RunJobs();
            // A popup, not an overlay: Chromium's native view is drawn above anything inside the window.
            Assert.True(toast.IsOpen);
            TextBlock text = toast.Child!.GetVisualDescendants().OfType<TextBlock>().Single();
            Assert.Equal("Link saved to youtube.txt.", text.Text);
            // Easy to read: large white text on the accent colour, not grey on the dark background.
            Assert.Equal(16, text.FontSize);
            Border card = text.GetVisualAncestors().OfType<Border>().First(static border => border.Background is not null);
            Assert.Equal(Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(window.FindResource("SystemControlHighlightAccentBrush")).Color, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(card.Background).Color);

            vm.ShowToast("“Second” saved to youtube.txt."); // a quick second toast shows below the first
            Dispatcher.UIThread.RunJobs();
            TextBlock[] texts = [.. toast.Child!.GetVisualDescendants().OfType<TextBlock>().OrderBy(block => block.TranslatePoint(default, toast.Child!)!.Value.Y)];
            Assert.Equal(["Link saved to youtube.txt.", "“Second” saved to youtube.txt."], texts.Select(static block => block.Text));

            window.Hide(); // to the tray, say: the popup must not stay on screen alone
            Dispatcher.UIThread.RunJobs();
            Assert.False(toast.IsOpen);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(toast.IsOpen);
        }
        finally
        {
            window.Close();
        }
    });
}
