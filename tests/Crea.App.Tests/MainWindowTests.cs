using Avalonia.Controls;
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
        using MainViewModel vm = shell.CreateMain(new FakeUi());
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
        FakeUi ui = new();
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

}
