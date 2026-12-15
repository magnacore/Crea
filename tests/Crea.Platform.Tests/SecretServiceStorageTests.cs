using System.Text;

namespace Crea.Platform.Tests;

/// <summary>The freedesktop Secret Service flow, against a fake service.</summary>
public sealed class SecretServiceStorageTests
{
    private sealed class FakeBus : ISecretServiceBus
    {
        private int _next;

        public Dictionary<string, (Dictionary<string, string> Attributes, byte[] Secret, string Label)> Items { get; } = [];

        public HashSet<string> Locked { get; } = [];

        public string DefaultCollection { get; set; } = "/org/freedesktop/secrets/collection/login";

        public bool PromptsAnswered { get; set; } = true;

        public bool CreateNeedsPrompt { get; set; }

        public List<string> Calls { get; } = [];

        public Task<string> OpenSessionAsync()
        {
            Calls.Add("session");
            return Task.FromResult("/session/1");
        }

        public Task<string> ReadAliasAsync(string alias) => Task.FromResult(alias == "default" ? DefaultCollection : "/");

        public Task<(string[] Unlocked, string[] Locked)> SearchItemsAsync(IReadOnlyDictionary<string, string> attributes)
        {
            string[] matching = [.. Items.Where(item => attributes.All(pair => item.Value.Attributes.GetValueOrDefault(pair.Key) == pair.Value)).Select(static item => item.Key)];
            return Task.FromResult((matching.Where(path => !Locked.Contains(path)).ToArray(), matching.Where(Locked.Contains).ToArray()));
        }

        public Task<(string[] Unlocked, string Prompt)> UnlockAsync(string[] objects)
        {
            Calls.Add("unlock " + string.Join(",", objects));
            string[] already = [.. objects.Where(path => !Locked.Contains(path))];
            return Task.FromResult((already, already.Length == objects.Length ? "/" : "/prompt/unlock:" + string.Join(",", objects)));
        }

        public Task<bool> PromptAsync(string prompt)
        {
            Calls.Add("prompt " + prompt);
            if (PromptsAnswered && prompt.StartsWith("/prompt/unlock:", StringComparison.Ordinal))
            {
                foreach (string path in prompt["/prompt/unlock:".Length..].Split(','))
                {
                    Locked.Remove(path);
                }
            }

            return Task.FromResult(PromptsAnswered);
        }

        public Task<byte[]> GetSecretAsync(string item, string session)
        {
            Assert.Equal("/session/1", session);
            Assert.DoesNotContain(item, Locked);
            return Task.FromResult(Items[item].Secret);
        }

        public Task<(string Item, string Prompt)> CreateItemAsync(string collection, string label, IReadOnlyDictionary<string, string> attributes, string session, byte[] secret)
        {
            Assert.Equal(DefaultCollection, collection);
            Assert.DoesNotContain(collection, Locked);
            foreach (string old in Items.Where(item => item.Value.Attributes.Count == attributes.Count && attributes.All(pair => item.Value.Attributes.GetValueOrDefault(pair.Key) == pair.Value)).Select(static item => item.Key).ToList())
            {
                Items.Remove(old);
            }

            string path = $"{collection}/{++_next}";
            Items[path] = (new Dictionary<string, string>(attributes), secret, label);
            return Task.FromResult(CreateNeedsPrompt ? ("/", "/prompt/create") : (path, "/"));
        }

        public Task<string> DeleteAsync(string item)
        {
            Calls.Add("delete " + item);
            Items.Remove(item);
            return Task.FromResult("/");
        }
    }

    private static readonly Dictionary<string, string> Key = new() { ["application"] = "crea", ["crea-key"] = "subscription:abc" };

    private readonly FakeBus _bus = new();

    private SecretServiceStorage Storage => new(_bus);

    [Fact]
    public async Task AStoredSecretIsFoundAgainAndReplaced()
    {
        SecretServiceStorage storage = Storage;

        Assert.True(await storage.StoreAsync("Crea subscription abc", Key, "first", TestContext.Current.CancellationToken));
        Assert.True(await storage.StoreAsync("Crea subscription abc", Key, "second", TestContext.Current.CancellationToken));

        Assert.Equal("second", await storage.LookupAsync(Key, TestContext.Current.CancellationToken));
        Assert.Single(_bus.Items);
        Assert.Equal("Crea subscription abc", _bus.Items.Values.Single().Label);
        Assert.Single(_bus.Calls, static call => call == "session"); // one session for everything
    }

    [Fact]
    public async Task NothingIsFoundForOtherAttributes()
    {
        await Storage.StoreAsync("x", Key, "secret", TestContext.Current.CancellationToken);

        Assert.Null(await Storage.LookupAsync(new Dictionary<string, string> { ["application"] = "crea", ["crea-key"] = "subscription:other" }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ALockedItemIsUnlockedThroughThePrompt()
    {
        _bus.Items["/item/1"] = (new Dictionary<string, string>(Key), Encoding.UTF8.GetBytes("pässword"), "x");
        _bus.Locked.Add("/item/1");

        Assert.Equal("pässword", await Storage.LookupAsync(Key, TestContext.Current.CancellationToken));
        Assert.Contains("prompt /prompt/unlock:/item/1", _bus.Calls);
    }

    [Fact]
    public async Task ADismissedPromptGivesNothing()
    {
        _bus.Items["/item/1"] = (new Dictionary<string, string>(Key), Encoding.UTF8.GetBytes("secret"), "x");
        _bus.Locked.Add("/item/1");
        _bus.PromptsAnswered = false;

        Assert.Null(await Storage.LookupAsync(Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task StoringUnlocksTheDefaultCollectionFirst()
    {
        _bus.Locked.Add(_bus.DefaultCollection);

        Assert.True(await Storage.StoreAsync("x", Key, "secret", TestContext.Current.CancellationToken));
        Assert.Contains("unlock " + _bus.DefaultCollection, _bus.Calls);

        _bus.Locked.Add(_bus.DefaultCollection);
        _bus.PromptsAnswered = false;
        Assert.False(await Storage.StoreAsync("x", Key, "other", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WithoutADefaultCollectionNothingIsStored()
    {
        _bus.DefaultCollection = "/";

        Assert.False(await Storage.StoreAsync("x", Key, "secret", TestContext.Current.CancellationToken));
        Assert.Empty(_bus.Items);
    }

    [Fact]
    public async Task ACreationThatNeedsAPromptCountsOnlyWhenAnswered()
    {
        _bus.CreateNeedsPrompt = true;
        Assert.True(await Storage.StoreAsync("x", Key, "secret", TestContext.Current.CancellationToken));

        _bus.PromptsAnswered = false;
        Assert.False(await Storage.StoreAsync("x", Key, "secret", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeletingRemovesLockedItemsToo()
    {
        _bus.Items["/item/1"] = (new Dictionary<string, string>(Key), [1], "x");
        _bus.Items["/item/2"] = (new Dictionary<string, string>(Key), [2], "x");
        _bus.Locked.Add("/item/2");

        await Storage.DeleteAsync(Key, TestContext.Current.CancellationToken);

        Assert.Empty(_bus.Items);
    }
}
