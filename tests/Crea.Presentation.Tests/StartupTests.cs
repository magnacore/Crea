using Crea.Core.Model;
using Crea.Platform;
using Crea.Rendering;

namespace Crea.Presentation.Tests;

/// <summary>The command line (liferea_application.c).</summary>
public sealed class StartupOptionsTests
{
    [Fact]
    public void NoArgumentsMeanDefaults()
    {
        Assert.Equal(new StartupOptions(null, false, null, false, [], DebugTopics.None, null) with { Subscriptions = [] }, StartupOptions.Parse([]) with { Subscriptions = [] });
        Assert.Empty(StartupOptions.Parse([]).Subscriptions);
    }

    [Theory]
    [InlineData(new[] { "-w", "hidden" }, StartupWindowState.Hidden)]
    [InlineData(new[] { "-whidden" }, StartupWindowState.Hidden)]
    [InlineData(new[] { "--mainwindow-state=shown" }, StartupWindowState.Shown)]
    [InlineData(new[] { "--mainwindow-state", "hidden" }, StartupWindowState.Hidden)]
    public void TheWindowStateTakesEveryGlibForm(string[] args, StartupWindowState expected)
    {
        Assert.Equal(expected, StartupOptions.Parse(args).WindowState);
    }

    [Fact]
    public void OptionsAndAddressesMix()
    {
        StartupOptions options = StartupOptions.Parse(["-p", "https://a.example/feed", "--add-feed=https://b.example/feed", "-a", "c.xml", "--debug-update", "--debug-html", "--", "-not-an-option"]);

        Assert.True(options.DisablePlugins);
        Assert.Equal(["https://a.example/feed", "https://b.example/feed", "c.xml", "-not-an-option"], options.Subscriptions);
        Assert.Equal(DebugTopics.Update | DebugTopics.Html, options.Debug);
        Assert.Null(options.Error);
        Assert.Equal(DebugTopics.All, StartupOptions.Parse(["--debug-all"]).Debug);
    }

    [Theory]
    [InlineData("-v")]
    [InlineData("--version")]
    public void VersionIsAsked(string arg)
    {
        Assert.True(StartupOptions.Parse([arg]).ShowVersion);
    }

    [Theory]
    [InlineData(new[] { "--frobnicate" }, "Unknown option --frobnicate")]
    [InlineData(new[] { "-w" }, "Missing argument for -w")]
    [InlineData(new[] { "--add-feed" }, "Missing argument for --add-feed")]
    [InlineData(new[] { "--mainwindow-state=iconified" }, "Unknown main window state 'iconified': use 'shown' or 'hidden'.")]
    [InlineData(new[] { "--version=2" }, "Unknown option --version=2")]
    [InlineData(new[] { "--debug-net=yes" }, "Unknown option --debug-net=yes")]
    public void MistakesAreReported(string[] args, string error)
    {
        StartupOptions options = StartupOptions.Parse(args);

        Assert.Equal(error, options.Error);
        Assert.Empty(options.Subscriptions);
    }

    [Fact]
    public void HelpListsTheGroupsAsked()
    {
        Assert.Equal(StartupHelp.Application, StartupOptions.Parse(["-h"]).Help);
        Assert.Equal(StartupHelp.All, StartupOptions.Parse(["--help-all"]).Help);
        Assert.Equal(StartupHelp.Debug, StartupOptions.Parse(["--help-debug"]).Help);

        string application = StartupOptions.HelpText(StartupHelp.Application);
        Assert.Contains("crea [OPTION…] [URI…]", application);
        Assert.Contains("-w, --mainwindow-state=STATE", application);
        Assert.Contains("-a, --add-feed=uri", application);
        Assert.DoesNotContain("--debug-net ", application);
        string all = StartupOptions.HelpText(StartupHelp.All);
        Assert.Contains("--debug-net ", all);
        Assert.Contains("-p, --disable-plugins", all);
        string debug = StartupOptions.HelpText(StartupHelp.Debug);
        Assert.Contains("--debug-vfolder", debug);
        Assert.DoesNotContain("--add-feed", debug);
        Assert.Equal("Run 'crea --help' to see a full list of available command line options.", StartupOptions.ErrorHint());
        Assert.Contains("--man ", application);
        Assert.Contains("--clean ", application);
    }

    [Fact]
    public void TheManualIsAskedForWithManAndCleanOnlyGoesWithIt()
    {
        StartupOptions manual = StartupOptions.Parse(["--man"]);
        Assert.True(manual.ShowManual);
        Assert.False(manual.Clean);
        Assert.Null(manual.Error);

        StartupOptions clean = StartupOptions.Parse(["--clean", "--man"]);
        Assert.True(clean.ShowManual && clean.Clean);

        Assert.Equal("--clean only applies to --man", StartupOptions.Parse(["--clean"]).Error);
        Assert.NotNull(StartupOptions.Parse(["--man=yes"]).Error);
        Assert.False(StartupOptions.Parse(["https://a.example/feed"]).ShowManual);
    }
}

/// <summary>Crea's manual page (crea --man): liferea's liferea.1, generated from the command line's own table.</summary>
public sealed class ManualPageTests
{
    private static readonly Crea.Platform.AppDirectories Defaults = ManualPage.DefaultFolders(Crea.Platform.OperatingSystemKind.Linux);

    [Fact]
    public void ThePageHasTheVersionAndNoDate()
    {
        string page = ManualPage.Render("1.2.3", Defaults);

        Assert.StartsWith(".TH CREA 1 \"\" \"Crea 1.2.3\" \"User Commands\"\n", page.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Equal(page, ManualPage.Render("1.2.3", Defaults)); // the same binary prints the same page
    }

    [Fact]
    public void EveryOptionOfTheCommandLineIsDocumented()
    {
        string page = ManualPage.Render("1.0", Defaults);

        foreach (string option in (string[])["\\-h, \\-\\-help", "\\-\\-help\\-all", "\\-\\-help\\-debug", "\\-\\-mainwindow\\-state=", "\\-v, \\-\\-version", "\\-\\-add\\-feed=", "\\-\\-disable\\-plugins", "\\-\\-man", "\\-\\-clean", "\\-\\-debug\\-all", "\\-\\-debug\\-update", "\\-\\-debug\\-vfolder"])
        {
            Assert.Contains(option, page, StringComparison.Ordinal);
        }

        Assert.Contains(".BI \"\\-a, \\-\\-add\\-feed=\" \"uri\"", page, StringComparison.Ordinal); // the value's name follows without a space
        Assert.Contains("Start with all plugins disabled.", page, StringComparison.Ordinal);
    }

    [Fact]
    public void CleanNamesTheDefaultFoldersNotThisMachines()
    {
        Assert.Equal(System.IO.Path.Combine("~", ".config", "crea"), Defaults.Config);
        string clean = ManualPage.Render("1.0", Defaults);
        Crea.Platform.AppDirectories mine = new("/home/someone/conf/crea", "/home/someone/data/crea", "/home/someone/cache/crea");
        string personal = ManualPage.Render("1.0", mine);

        Assert.Contains(ManualPage.Escape(System.IO.Path.Combine("~", ".config", "crea", "feedlist.opml")), clean, StringComparison.Ordinal); // ~/.config/crea/feedlist.opml on Unix
        Assert.Contains(ManualPage.Escape(System.IO.Path.Combine("~", ".local", "share", "crea", "crea.db")), clean, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", clean, StringComparison.Ordinal); // roff lines end in \n everywhere
        Assert.DoesNotContain("someone", clean, StringComparison.Ordinal);
        Assert.Contains(ManualPage.Escape(mine.SettingsFile), personal, StringComparison.Ordinal);
    }

    [Fact]
    public void TheManualIsEnglishWhateverTheUsersLanguage()
    {
        System.Globalization.CultureInfo before = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("de");
            Assert.Equal(ManualPage.Render("1.0", Defaults), ManualPage.Render("1.0", Defaults));
            Assert.Contains("Start with all plugins disabled.", ManualPage.Render("1.0", Defaults), StringComparison.Ordinal);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = before;
        }
    }

    [Theory]
    [InlineData("a-b", "a\\-b")]
    [InlineData(".start", "\\&.start")]
    [InlineData("'quote", "\\&'quote")]
    [InlineData("back\\slash", "back\\eslash")]
    public void TextIsEscapedForRoff(string text, string expected) => Assert.Equal(expected, ManualPage.Escape(text));
}

/// <summary>Addresses from outside Crea (liferea's on_app_open and dbus Subscribe).</summary>
public sealed class ExternalAddressTests
{
    private static string? Accept(string argument, bool allowFiles = true) =>
        ExternalAddress.Accept(argument, "/home/someone", allowFiles, static path => path is "/home/someone/feed.xml" or "/tmp/other.xml");

    [Theory]
    [InlineData("https://a.example/feed", "https://a.example/feed")]
    [InlineData("feed:https://a.example/feed", "https://a.example/feed")]
    [InlineData("feed://a.example/feed", "http://a.example/feed")]
    [InlineData("feed:///https:/a.example/feed", "https://a.example/feed")] // what GLib made of feed:https://
    [InlineData("  http://a.example/feed  ", "http://a.example/feed")]
    public void WebAddressesAreTaken(string argument, string expected)
    {
        Assert.Equal(expected, Accept(argument, allowFiles: false));
    }

    [Theory]
    [InlineData("feed.xml", "/home/someone/feed.xml")]
    [InlineData("/tmp/other.xml", "/tmp/other.xml")]
    [InlineData("file:///tmp/other.xml", "/tmp/other.xml")]
    public void LocalFilesComeOnlyFromTheCommandLine(string argument, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths; LocalWindowsFilesComeOnlyFromTheCommandLine covers Windows.");
        Assert.Equal(expected, Accept(argument));
        Assert.Null(Accept(argument, allowFiles: false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")] // liferea bug #1359: the working folder was subscribed to
    [InlineData("|rm -rf ~")]
    [InlineData("feed:|rm -rf ~")]
    [InlineData("missing.xml")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://a.example/feed")]
    public void EverythingElseIsRefused(string argument)
    {
        Assert.Null(OperatingSystem.IsWindows() ? WindowsAccept(argument) : Accept(argument));
    }

    private static string? WindowsAccept(string argument, bool allowFiles = true) =>
        ExternalAddress.Accept(argument, @"C:\Users\someone", allowFiles, static path => path is @"C:\Users\someone\feed.xml" or @"C:\Temp\other.xml");

    [Theory]
    [InlineData("feed.xml", @"C:\Users\someone\feed.xml")]
    [InlineData(@"C:\Temp\other.xml", @"C:\Temp\other.xml")]
    [InlineData("file:///C:/Temp/other.xml", @"C:\Temp\other.xml")]
    public void LocalWindowsFilesComeOnlyFromTheCommandLine(string argument, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows paths; LocalFilesComeOnlyFromTheCommandLine covers Unix.");
        Assert.Equal(expected, WindowsAccept(argument));
        Assert.Null(WindowsAccept(argument, allowFiles: false));
    }
}

/// <summary>A later start, the command line's addresses and the feed reader D-Bus methods in the window.</summary>
public sealed class ExternalRequestTests : IAsyncDisposable
{
    private readonly Shell _shell = new();
    private readonly FakeUi _ui = new();
    private readonly MainViewModel _vm;

    public ExternalRequestTests() => _vm = _shell.CreateMain(_ui);

    public async ValueTask DisposeAsync()
    {
        _vm.Dispose();
        await _shell.DisposeAsync();
    }

    [Fact]
    public async Task ALaterStartShowsTheWindowAndSubscribes()
    {
        await _vm.ActivateAsync(new InstanceMessage(null, ["https://new.example/feed", "|evil", ""], "/"));

        Assert.Equal([true], _ui.WindowVisibility);
        Assert.NotNull(_shell.Runtime.FeedList.FindByUrl("https://new.example/feed"));
        Assert.Equal("Only web addresses and local files can be subscribed to from outside Crea: |evil", _vm.Toast); // the empty argument is skipped silently
    }

    [Fact]
    public async Task ALaterHiddenStartHidesTheWindow()
    {
        await _vm.ActivateAsync(new InstanceMessage("hidden", [], "/"));

        Assert.Equal([false], _ui.WindowVisibility);
    }

    [Fact]
    public async Task ALaterStartsFilesAreFoundInItsWorkingFolder()
    {
        string folder = Directory.CreateTempSubdirectory("crea-later-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "later.xml"), "<rss/>");

            await _vm.ActivateAsync(new InstanceMessage(null, ["later.xml"], folder));

            Assert.NotNull(_shell.Runtime.FeedList.FindByUrl(Path.Combine(folder, "later.xml")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task ACommandLineFileIsSubscribedTo()
    {
        string folder = Directory.CreateTempSubdirectory("crea-cli-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "local.xml"), "<rss/>");

            Assert.True(await _vm.SubscribeFromOutsideAsync("local.xml", folder, allowFiles: true));

            Assert.NotNull(_shell.Runtime.FeedList.FindByUrl(Path.Combine(folder, "local.xml")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task TheFeedReaderInterfaceWorksOnTheWindowsModel()
    {
        FeedReaderCommands commands = new(_vm);
        _shell.AddItem(_shell.A, "one");
        _shell.Runtime.FeedList.AddNewItems(1);

        Assert.Equal(1, await commands.UnreadItemsAsync());
        Assert.Equal(1, await commands.NewItemsAsync());
        Assert.True(await commands.SetOnlineAsync(false));
        Assert.False(_shell.Runtime.Network.IsOnline);
        Assert.True(await commands.SubscribeAsync("https://bus.example/feed"));
        Assert.False(await commands.SubscribeAsync("/etc/passwd")); // no files over D-Bus
        Assert.Equal([true, true], _ui.WindowVisibility);
        Assert.NotNull(_shell.Runtime.FeedList.FindByUrl("https://bus.example/feed"));

        await commands.SetOnlineAsync(true);
        Assert.True(await commands.RefreshAsync());
        await _shell.Runtime.WhenIdleAsync();
        Assert.Contains("https://a.example/feed", _shell.Fetcher.Requested);
    }
}

/// <summary>The --debug-* topics.</summary>
public sealed class DebugOutputTests : IAsyncDisposable
{
    private readonly Shell _shell = new();

    public async ValueTask DisposeAsync() => await _shell.DisposeAsync();

    [Fact]
    public void AnUpdateLineSaysWhatHappened()
    {
        Subscription subscription = _shell.A.Subscription!;
        subscription.HttpErrorCode = 200;

        Assert.Equal("UPDATE: |https://a.example/feed| \"A\" HTTP 200, ok, 3 items", DebugOutput.UpdateLine(subscription, 3));
        subscription.Error = FetchError.Net;
        Assert.EndsWith("net, nothing parsed", DebugOutput.UpdateLine(subscription, null));
    }

    [Fact]
    public async Task UpdatesAreWrittenAndPagesDumpedForTheirTopics()
    {
        StringWriter error = new();
        DebugOutput.Attach(_shell.Runtime, DebugTopics.Update | DebugTopics.Html, error);
        _shell.Network.SetOnline(true);

        _shell.Runtime.Updates.UpdateNow(_shell.A.Subscription!, Crea.Net.UpdateFlags.PriorityHigh);
        await _shell.Runtime.WhenIdleAsync();
        _shell.Runtime.FeedList.Selected = _shell.C;
        await _shell.Runtime.ContentView.WhenIdleAsync();

        Assert.Contains("UPDATE: |https://a.example/feed|", error.ToString());
        string dump = Path.Combine(_shell.Runtime.Directories.Cache, DebugOutput.HtmlFileName);
        Assert.Contains("<html", File.ReadAllText(dump), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NothingIsWrittenWithoutTheTopics()
    {
        StringWriter error = new();
        DebugOutput.Attach(_shell.Runtime, DebugTopics.Net, error);

        _shell.Runtime.Updates.UpdateNow(_shell.A.Subscription!, Crea.Net.UpdateFlags.PriorityHigh);
        await _shell.Runtime.WhenIdleAsync();
        _shell.Runtime.FeedList.Selected = _shell.C;
        await _shell.Runtime.ContentView.WhenIdleAsync();

        Assert.Empty(error.ToString());
        Assert.False(File.Exists(Path.Combine(_shell.Runtime.Directories.Cache, DebugOutput.HtmlFileName)));
        Assert.NotNull(new RenderedPage("node", "t", "<html/>", null));
    }
}
