namespace Crea.Platform.Tests;

/// <summary>liferea's org.gnome.feed.Reader methods (dbus.c), without a bus.</summary>
public sealed class FeedReaderBusTests
{
    private sealed class Commands : IFeedReaderCommands
    {
        public List<string> Calls { get; } = [];

        public Task<bool> SetOnlineAsync(bool online)
        {
            Calls.Add("online " + online);
            return Task.FromResult(true);
        }

        public Task<bool> SubscribeAsync(string url)
        {
            Calls.Add("subscribe " + url);
            return Task.FromResult(url.StartsWith("https:", StringComparison.Ordinal));
        }

        public Task<int> UnreadItemsAsync() => Task.FromResult(7);

        public Task<int> NewItemsAsync() => Task.FromResult(3);

        public Task<bool> RefreshAsync()
        {
            Calls.Add("refresh");
            return Task.FromResult(true);
        }
    }

    private readonly Commands _commands = new();

    private Task<FeedReaderReply> Invoke(string member, string signature, params object[] arguments) =>
        FeedReaderBus.InvokeAsync(_commands, member, signature, arguments);

    [Fact]
    public async Task EveryMethodAnswersAsLifereasDid()
    {
        Assert.Equal(new FeedReaderReply("b", true, null), await Invoke("Ping", string.Empty));
        Assert.Equal(new FeedReaderReply("b", true, null), await Invoke("SetOnline", "b", false));
        Assert.Equal(new FeedReaderReply("b", true, null), await Invoke("Subscribe", "s", "https://a.example/feed"));
        Assert.Equal(new FeedReaderReply("b", false, null), await Invoke("Subscribe", "s", "|rm -rf ~"));
        Assert.Equal(new FeedReaderReply("i", 7, null), await Invoke("GetUnreadItems", string.Empty));
        Assert.Equal(new FeedReaderReply("i", 3, null), await Invoke("GetNewItems", string.Empty));
        Assert.Equal(new FeedReaderReply("b", true, null), await Invoke("Refresh", string.Empty));
        Assert.Equal(["online False", "subscribe https://a.example/feed", "subscribe |rm -rf ~", "refresh"], _commands.Calls);
    }

    [Theory]
    [InlineData("Subscribe", "")]
    [InlineData("SetOnline", "s")]
    [InlineData("Ping", "b")]
    [InlineData("Quit", "")]
    public async Task UnknownMethodsAndWrongArgumentsAreErrors(string member, string signature)
    {
        FeedReaderReply reply = await Invoke(member, signature, signature == "s" ? "x" : signature == "b" ? true : "ignored");

        Assert.Equal("org.freedesktop.DBus.Error.UnknownMethod", reply.Error); // liferea logged them and left the caller waiting
        Assert.Empty(_commands.Calls);
    }

    [Fact]
    public void TheIntrospectionIsLifereas()
    {
        System.Xml.Linq.XElement xml = System.Xml.Linq.XElement.Parse(FeedReaderBus.IntrospectionXml);
        Assert.Equal("org.gnome.feed.Reader", (string?)xml.Attribute("name"));
        Assert.Equal(["Ping", "SetOnline", "Subscribe", "GetUnreadItems", "GetNewItems", "Refresh"], xml.Elements("method").Select(static method => (string)method.Attribute("name")!));
        Assert.Equal(("org.gnome.feed.Reader", "/org/gnome/feed/Reader"), (FeedReaderBus.ServiceName, FeedReaderBus.ObjectPath));
    }
}
