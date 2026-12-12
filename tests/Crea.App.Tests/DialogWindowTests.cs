using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crea.App.Dialogs;
using Crea.Core.Model;
using Crea.Presentation.Dialogs;
using Crea.Presentation.Tests;

namespace Crea.App.Tests;

/// <summary>Every dialog's window builds, binds without errors and shows its view model's values.</summary>
public sealed class DialogWindowTests(HeadlessSession headless)
{
    /// <summary>Shows a window, lets it lay out, saves a frame when <c>CREA_UI_SNAPSHOTS</c> names a folder, and returns its binding errors.</summary>
    private static IReadOnlyList<string> Show(HeadlessSession headless, Window window, string name)
    {
        headless.Errors.Take();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        if (Environment.GetEnvironmentVariable("CREA_UI_SNAPSHOTS") is string folder && window.CaptureRenderedFrame() is WriteableBitmap frame)
        {
            frame.Save(Path.Combine(folder, name + ".png"));
        }

        // A label's access key underscore must not show as text (only labels and buttons process it).
        string[] raw = [.. window.GetVisualDescendants().OfType<TextBlock>().Where(static text => text is not Avalonia.Controls.Primitives.AccessText && text.IsEffectivelyVisible && text.Text?.Contains('_') == true).Select(static text => text.Text!)];
        List<string> errors = [.. headless.Errors.Take(), .. raw.Select(static text => "Raw access key in: " + text)];
        return errors;
    }

    /// <summary>
    /// Runs a test on the UI thread. The lambda returns a value so the task overload of Dispatch is
    /// chosen: an async lambda without one becomes an async void Action, and its failures are lost.
    /// </summary>
    private Task Run(Func<Shell, Task> test) => headless.Session.Dispatch(async () =>
    {
        await using Shell shell = new();
        await test(shell);
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TheSubscriptionPropertiesShowAndBindEveryPage() => Run(async shell =>
    {
        shell.A.Subscription!.SetSource("https://jo:pw@a.example/feed");
        shell.A.Subscription.UpdateInterval = 120;
        SubscriptionPropertiesViewModel dialog = new(shell.Runtime.FeedList, shell.Runtime.Updates, shell.A.Subscription, shell.A, 60);
        DialogWindow window = new(dialog);

        Assert.Empty(Show(headless, window, "properties"));
        TabControl tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
        Assert.Equal(5, tabs.Items.Count);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), static box => box.Text == "A");
        window.Close();
        await Task.CompletedTask;
    });

    [Fact]
    public Task ANewSubscriptionOpensOnTheSourcePage() => Run(async shell =>
    {
        SubscriptionPropertiesViewModel dialog = new(shell.Runtime.FeedList, shell.Runtime.Updates, new Subscription("https://"), null, 60);
        DialogWindow window = new(dialog);

        Assert.Empty(Show(headless, window, "properties-new"));
        Assert.Equal(1, window.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex);
        window.Close();
        await Task.CompletedTask;
    });

    [Fact]
    public Task TheSearchFolderDialogShowsItsRules() => Run(async shell =>
    {
        Node folder = shell.Runtime.FeedList.Registry.Create(NodeProviders.SearchFolder);
        folder.Title = "Important";
        folder.SearchFolder = new SearchFolderDefinition { AnyMatch = false };
        folder.SearchFolder.Rules.Add(new SearchRule("flagged", string.Empty, true));
        folder.SearchFolder.Rules.Add(new SearchRule("exact_title", "news", false));
        SearchFolderViewModel dialog = new(shell.Runtime.FeedList, shell.Runtime.SearchFolders, shell.Runtime.ItemList, folder);
        DialogWindow window = new(dialog);

        Assert.Empty(Show(headless, window, "search-folder"));
        Assert.Equal(4, window.GetVisualDescendants().OfType<ComboBox>().Count());
        Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), static box => box.Text == "news" && box.IsVisible);
        Assert.True(window.GetVisualDescendants().OfType<RadioButton>().Single(static radio => radio.GroupName == "Match" && radio.IsChecked == true).Content!.ToString()!.Contains("All", StringComparison.Ordinal));
        dialog.Rules.AddRule();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(6, window.GetVisualDescendants().OfType<ComboBox>().Count());
        window.Close();
        await Task.CompletedTask;
    });

    [Fact]
    public Task TheSmallDialogsShowAndBind() => Run(async shell =>
    {
        DialogViewModel[] dialogs =
        [
            new SimpleSubscriptionViewModel(static _ => Task.FromResult<Node?>(null)),
            NameDialogViewModel.NewFolder(shell.Runtime.Sources),
            NameDialogViewModel.Rename(shell.Runtime.FeedList, shell.Folder),
            new NewsBinViewModel(shell.Runtime.FeedList, shell.Runtime.NewsBins, null),
            new AuthViewModel(shell.Runtime.Updates, shell.Runtime.Plugins, shell.A.Subscription!),
            new AdvancedSearchViewModel("query", static (_, _) => Task.CompletedTask, static _ => Task.CompletedTask, static () => { }),
            new SourceTypeChooserViewModel(Crea.Sources.BuiltInSources.Create()),
            new SourceAccountViewModel(shell.Runtime.Sources, new Crea.Sources.TinyTinyRss.TtrssSourceType()),
            new OpmlSourceViewModel(shell.Runtime.Sources, new Crea.Sources.Opml.OpmlSourceType(), new FakeUi()),
        ];
        foreach (DialogViewModel dialog in dialogs)
        {
            DialogWindow window = new(dialog);
            Assert.Empty(Show(headless, window, dialog.GetType().Name));
            Assert.Equal(dialog.Title, window.Title);
            window.Close();
        }

        await Task.CompletedTask;
    });

    [Fact]
    public Task CancellingADialogDoesNotApplyIt() => Run(async shell =>
    {
        NameDialogViewModel dialog = NameDialogViewModel.Rename(shell.Runtime.FeedList, shell.Folder);
        DialogWindow window = new(dialog);
        Show(headless, window, "rename");
        dialog.Name = "Changed";

        window.GetVisualDescendants().OfType<Button>().Single(static button => button.IsCancel).Command?.Execute(null);
        window.Close();

        Assert.Equal("Folder", shell.Folder.Title);
        await Task.CompletedTask;
    });

    [Fact]
    public Task ThePreferencesShowAndBind() => Run(async shell =>
    {
        PreferencesWindow window = new(new PreferencesViewModel(shell.Runtime, shell.CreateMain(new FakeUi())));

        Assert.Empty(Show(headless, window, "preferences"));
        Assert.Equal(6, window.GetVisualDescendants().OfType<TabControl>().Single().Items.Count - 1);
        window.Close();
        await Task.CompletedTask;
    });
}
