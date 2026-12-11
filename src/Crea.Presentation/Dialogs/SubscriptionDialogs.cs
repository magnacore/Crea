using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Core.Model;
using Crea.Net;
using Crea.Presentation.Resources;
using Crea.Services;

namespace Crea.Presentation.Dialogs;

/// <summary>
/// The simple subscription dialog ("New Feed": "Website or Feed URL", Cancel / Advanced... / Add):
/// adds <c>https://</c> and a path when missing, then subscribes with the duplicate check.
/// </summary>
public sealed partial class SimpleSubscriptionViewModel : DialogViewModel
{
    private readonly Func<string, Task<Node?>> _subscribe;

    /// <summary>Creates the dialog.</summary>
    /// <param name="subscribe">Subscribes to an address (with the duplicate check).</param>
    public SimpleSubscriptionViewModel(Func<string, Task<Node?>> subscribe)
    {
        _subscribe = subscribe ?? throw new ArgumentNullException(nameof(subscribe));
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get("NewFeedTitle");

    /// <inheritdoc />
    public override string AcceptLabel => PresentationText.Get("AcceptAdd");

    /// <summary>What was typed.</summary>
    [ObservableProperty]
    private string _url = string.Empty;

    /// <summary>Whether the user chose "Advanced..." (the full properties dialog follows).</summary>
    public bool AdvancedChosen { get; private set; }

    /// <summary>"Advanced...": the dialog closes and the full properties dialog opens for a new subscription.</summary>
    public void ChooseAdvanced() => AdvancedChosen = true;

    /// <summary>The new subscription the advanced dialog starts from: what was typed, else <c>https://</c>.</summary>
    /// <returns>The subscription (not in the feed list).</returns>
    public Subscription AdvancedSubscription() =>
        new(string.IsNullOrWhiteSpace(Url) ? "https://" : SubscriptionSource.CreateUrl(Url));

    /// <inheritdoc />
    public override async Task<bool> AcceptAsync()
    {
        if (string.IsNullOrWhiteSpace(Url))
        {
            return false;
        }

        await _subscribe(SubscriptionSource.CreateUrl(Url)).ConfigureAwait(true);
        return true;
    }
}

/// <summary>How a subscription's update interval is set.</summary>
public enum IntervalMode
{
    /// <summary>The global default (<c>default-update-interval</c>).</summary>
    Default,

    /// <summary>A feed specific interval.</summary>
    Specific,

    /// <summary>Never automatically.</summary>
    Never,
}

/// <summary>How many items a subscription keeps.</summary>
public enum CacheMode
{
    /// <summary>The global default (<c>maxitemcount</c>).</summary>
    Default,

    /// <summary>Nothing beyond the current feed.</summary>
    Disabled,

    /// <summary>Everything.</summary>
    Unlimited,

    /// <summary>A number of items.</summary>
    Limited,
}

/// <summary>
/// The subscription properties dialog (liferea's subscription_dialog.c "properties"): General
/// (name, update interval), Source (URL with HTTP authentication, command or local file; conversion
/// filter), Archive, Download (proxy) and Advanced options. Used for an existing subscription and
/// for a new one ("Advanced..."). Subscriptions that are not feeds show only Archive and Advanced.
/// </summary>
public sealed partial class SubscriptionPropertiesViewModel : DialogViewModel
{
    private readonly FeedList _feedList;
    private readonly FeedUpdates _updates;
    private readonly Subscription _subscription;
    private readonly Node? _node;

    /// <summary>Loads the dialog from a subscription.</summary>
    /// <param name="feedList">The feed list (title changes, saving).</param>
    /// <param name="updates">Adds a new subscription or updates a changed one.</param>
    /// <param name="subscription">The subscription: of <paramref name="node"/>, or a new one.</param>
    /// <param name="node">The subscription's node, or null for a new subscription.</param>
    /// <param name="defaultInterval">The <c>default-update-interval</c> setting, in minutes.</param>
    public SubscriptionPropertiesViewModel(FeedList feedList, FeedUpdates updates, Subscription subscription, Node? node, int defaultInterval)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        _subscription = subscription ?? throw new ArgumentNullException(nameof(subscription));
        _node = node;

        _name = node?.Title ?? string.Empty;
        int interval = subscription.UpdateInterval;
        int suggested = subscription.UpdateState.MinIntervalMinutes;
        _intervalMode = interval <= UpdateInterval.Never ? IntervalMode.Never : interval == UpdateInterval.UseDefault ? IntervalMode.Default : IntervalMode.Specific;
        (_intervalValue, _intervalUnit) = Intervals.Split(_intervalMode == IntervalMode.Specific ? interval : suggested > 0 ? suggested : defaultInterval);
        SuggestedIntervalText = suggested == -1
            ? PresentationText.Get("NoSuggestedInterval")
            : PresentationText.Get(suggested == 1 ? "SuggestedIntervalOne" : "SuggestedInterval", suggested);

        SourceParts parts = SubscriptionSource.Decode(subscription.Source ?? string.Empty);
        _sourceKind = parts.Kind;
        _source = parts.Text;
        _useAuthentication = parts.Username is not null;
        _username = parts.Username ?? string.Empty;
        _password = parts.Password ?? string.Empty;
        _useFilter = subscription.FilterCommand is not null;
        _filter = subscription.FilterCommand ?? string.Empty;

        _cacheMode = subscription.CacheLimit switch
        {
            CacheLimit.Disabled => CacheMode.Disabled,
            CacheLimit.Default => CacheMode.Default,
            CacheLimit.Unlimited => CacheMode.Unlimited,
            _ => CacheMode.Limited,
        };
        _cacheItems = subscription.CacheLimit > 0 ? subscription.CacheLimit : 0;

        _dontUseProxy = subscription.UpdateOptions.DontUseProxy;
        _autoDownloadEnclosures = subscription.AutoDownloadEnclosures;
        _loadItemLink = subscription.LoadItemLink;
        _ignoreComments = subscription.IgnoreComments;
        _markAsRead = subscription.MarkAsRead;
        _html5Extract = subscription.Html5Extract;
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get("PropertiesTitle");

    /// <inheritdoc />
    public override string AcceptLabel => PresentationText.Get("AcceptApply");

    /// <summary>Whether this is a new subscription (the name is disabled; the Source page opens first).</summary>
    public bool IsNew => _node is null;

    /// <summary>Whether the subscription is a feed (General, Source and Download are shown only for feeds).</summary>
    public bool IsFeed => _node is null || ReferenceEquals(_node.Provider, NodeProviders.Feed);

    /// <summary>"This feed provider suggests an update interval of n minutes." or that it suggests none.</summary>
    public string SuggestedIntervalText { get; }

    /// <summary>Whether HTTP authentication can be used (URL sources only).</summary>
    public bool CanUseAuthentication => SourceKind == SourceKind.Url;

    /// <summary>Whether the interval spin button and unit are enabled.</summary>
    public bool IsIntervalEditable => IntervalMode == IntervalMode.Specific;

    /// <summary>Whether the item count is enabled.</summary>
    public bool IsCacheItemsEditable => CacheMode == CacheMode.Limited;

    /// <summary>The feed name.</summary>
    [ObservableProperty]
    private string _name;

    /// <summary>How the interval is set.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIntervalEditable))]
    private IntervalMode _intervalMode;

    /// <summary>The specific interval's value.</summary>
    [ObservableProperty]
    private int _intervalValue;

    /// <summary>The specific interval's unit.</summary>
    [ObservableProperty]
    private IntervalUnit _intervalUnit;

    /// <summary>URL, command or local file.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseAuthentication))]
    private SourceKind _sourceKind;

    /// <summary>The address, command or path.</summary>
    [ObservableProperty]
    private string _source;

    /// <summary>"Use HTTP authentication".</summary>
    [ObservableProperty]
    private bool _useAuthentication;

    /// <summary>The user name.</summary>
    [ObservableProperty]
    private string _username;

    /// <summary>The password.</summary>
    [ObservableProperty]
    private string _password;

    /// <summary>"Use conversion filter".</summary>
    [ObservableProperty]
    private bool _useFilter;

    /// <summary>The filter command.</summary>
    [ObservableProperty]
    private string _filter;

    /// <summary>How many items are kept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCacheItemsEditable))]
    private CacheMode _cacheMode;

    /// <summary>The number of items to keep (Limited).</summary>
    [ObservableProperty]
    private int _cacheItems;

    /// <summary>"Don't use proxy for download".</summary>
    [ObservableProperty]
    private bool _dontUseProxy;

    /// <summary>"Automatically download all enclosures of this feed."</summary>
    [ObservableProperty]
    private bool _autoDownloadEnclosures;

    /// <summary>"Auto-load item link in configured browser when selecting articles."</summary>
    [ObservableProperty]
    private bool _loadItemLink;

    /// <summary>"Ignore comment feeds for this subscription."</summary>
    [ObservableProperty]
    private bool _ignoreComments;

    /// <summary>"Mark downloaded items as read."</summary>
    [ObservableProperty]
    private bool _markAsRead;

    /// <summary>"Extract full content from HTML5 and Google AMP".</summary>
    [ObservableProperty]
    private bool _html5Extract;

    /// <summary>
    /// Applies the dialog (liferea's on_dialog_response): an existing subscription is saved and
    /// updated at once when its source or filter changed; a new one is added to the feed list.
    /// liferea read the command choice from a widget that did not exist, so a command source could
    /// never be set (UI bug 7).
    /// </summary>
    /// <returns>False when the source is empty.</returns>
    public override Task<bool> AcceptAsync()
    {
        bool needsUpdate = false;
        if (IsFeed)
        {
            if (string.IsNullOrWhiteSpace(Source))
            {
                return Task.FromResult(false);
            }

            if (_node is not null)
            {
                _node.Title = Name;
            }

            string source = SubscriptionSource.Encode(SourceKind, Source.Trim(), SourceKind == SourceKind.Url && UseAuthentication ? Username : null, Password);
            if (source != _subscription.Source)
            {
                _subscription.SetSource(source);
                _subscription.IsDiscontinued = false;
                needsUpdate = true;
            }

            _subscription.UpdateInterval = IntervalMode switch
            {
                IntervalMode.Never => UpdateInterval.Never,
                IntervalMode.Default => UpdateInterval.UseDefault,
                _ => Math.Max(1, Intervals.ToMinutes(IntervalValue, IntervalUnit)),
            };

            string? filter = UseFilter && Filter.Trim().Length > 0 ? Filter.Trim() : null;
            if (filter != _subscription.FilterCommand)
            {
                _subscription.FilterCommand = filter;
                needsUpdate = true;
            }

            _subscription.UpdateOptions.DontUseProxy = DontUseProxy;
        }

        _subscription.CacheLimit = CacheMode switch
        {
            CacheMode.Disabled => CacheLimit.Disabled,
            CacheMode.Unlimited => CacheLimit.Unlimited,
            CacheMode.Limited => Math.Max(1, CacheItems),
            _ => CacheLimit.Default,
        };
        _subscription.AutoDownloadEnclosures = AutoDownloadEnclosures;
        _subscription.LoadItemLink = LoadItemLink;
        _subscription.IgnoreComments = IgnoreComments;
        _subscription.MarkAsRead = MarkAsRead;
        _subscription.Html5Extract = Html5Extract;

        if (_node is null)
        {
            _updates.AddSubscription(_subscription);
        }
        else
        {
            _feedList.NodeWasUpdated(_node);
            if (needsUpdate)
            {
                _updates.UpdateNow(_subscription, UpdateFlags.PriorityHigh);
            }
        }

        return Task.FromResult(true);
    }
}
