using Avalonia.Controls;
using Avalonia.Threading;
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
}
