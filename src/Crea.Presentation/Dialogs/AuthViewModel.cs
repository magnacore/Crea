using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Core.Model;
using Crea.Net;
using Crea.Presentation.Resources;
using Crea.Services;
using Crea.Services.Plugins;

namespace Crea.Presentation.Dialogs;

/// <summary>
/// "Authentication required" (liferea's auth_dialog.c), shown when a server answers 401: the
/// credentials are kept with the subscription, handed to the credential store plugin, and the
/// feed is updated again. The user name comes from the address or from the credentials tried
/// (liferea filled it into a widget the dialog no longer had: UI bug 8).
/// </summary>
public sealed partial class AuthViewModel : DialogViewModel
{
    private readonly FeedUpdates _updates;
    private readonly PluginManager _plugins;
    private readonly Subscription _subscription;

    /// <summary>Creates the dialog.</summary>
    /// <param name="updates">Updates the feed again.</param>
    /// <param name="plugins">Stores the credentials.</param>
    /// <param name="subscription">The subscription that needs credentials.</param>
    public AuthViewModel(FeedUpdates updates, PluginManager plugins, Subscription subscription)
    {
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        _plugins = plugins ?? throw new ArgumentNullException(nameof(plugins));
        _subscription = subscription ?? throw new ArgumentNullException(nameof(subscription));
        SourceParts parts = SubscriptionSource.Decode(subscription.Source ?? string.Empty);
        _username = parts.Username ?? subscription.UpdateOptions.Username ?? string.Empty;
        string source = parts.Kind == SourceKind.Url ? parts.Text : PresentationText.Get("UnknownSource");
        Prompt = PresentationText.Get("AuthPrompt", subscription.Node?.Title ?? string.Empty, source);
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get("AuthTitle");

    /// <summary>"Credentials requested by "title" (address):".</summary>
    public string Prompt { get; }

    /// <summary>The user name.</summary>
    [ObservableProperty]
    private string _username;

    /// <summary>The password.</summary>
    [ObservableProperty]
    private string _password = string.Empty;

    /// <summary>Completes when the credentials have been stored (tests).</summary>
    public Task Stored { get; private set; } = Task.CompletedTask;

    /// <inheritdoc />
    public override Task<bool> AcceptAsync()
    {
        _subscription.UpdateOptions.Username = Username;
        _subscription.UpdateOptions.Password = Password;
        if (_subscription.Node is Node node)
        {
            Stored = _plugins.StoreCredentialsAsync(node);
        }

        _updates.UpdateNow(_subscription, UpdateFlags.PriorityHigh);
        return Task.FromResult(true);
    }
}
