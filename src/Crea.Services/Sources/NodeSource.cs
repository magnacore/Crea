using Crea.Core.Model;
using Crea.Net;

namespace Crea.Services.Sources;

/// <summary>
/// One node source in the feed list (liferea's nodeSource and the callbacks of its type): the root
/// node, its login state, and what happens when the user changes something below it. The base
/// class implements a source that only reads; online accounts override what they sync. Every
/// member runs on the model thread.
/// </summary>
public abstract class NodeSource : IDisposable
{
    /// <summary>Creates the instance.</summary>
    /// <param name="type">The type.</param>
    /// <param name="root">The root node.</param>
    /// <param name="sources">The node source manager.</param>
    protected NodeSource(NodeSourceType type, Node root, NodeSources sources)
    {
        Type = type ?? throw new ArgumentNullException(nameof(type));
        Root = root ?? throw new ArgumentNullException(nameof(root));
        Sources = sources ?? throw new ArgumentNullException(nameof(sources));
    }

    /// <summary>The type.</summary>
    public NodeSourceType Type { get; }

    /// <summary>The root node in the feed list.</summary>
    public Node Root { get; }

    /// <summary>The root's subscription: the server or document the source reads.</summary>
    public Subscription? Subscription => Root.Subscription;

    /// <summary>The login state (liferea's loginState); changed through <see cref="SetActive"/> and <see cref="SetAuthFailed"/>.</summary>
    public NodeSourceLoginState LoginState { get; internal set; }

    /// <summary>The token a login returned (liferea's authToken), or null.</summary>
    public string? AuthToken { get; private set; }

    /// <summary>How the root's subscription is fetched and processed; null parses it as a feed.</summary>
    public virtual ISubscriptionType? SourceSubscriptionType => null;

    /// <summary>How the subscriptions below the root are fetched and processed; null treats them as plain feeds.</summary>
    public virtual ISubscriptionType? FeedSubscriptionType => null;

    /// <summary>Whether anything of the source may be fetched; false for a source of an unknown type.</summary>
    public virtual bool CanUpdate => true;

    /// <summary>Whether the tree below the root is written to its own file on every feed list save.</summary>
    public virtual bool ExportsTree => true;

    /// <summary>The manager: the feed list, updater, queue and item services a source uses.</summary>
    protected NodeSources Sources { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Called once the root and its stored tree are in the feed list (liferea's source_new), at creation and at every start.</summary>
    protected internal virtual void Initialize()
    {
    }

    /// <summary>
    /// Starts logging in (liferea's source_login), only for types that can log in; the state is
    /// <see cref="NodeSourceLoginState.InProgress"/>. It must end in <see cref="SetActive"/> (and
    /// usually an update of the root) or <see cref="SetAuthFailed"/>.
    /// </summary>
    /// <param name="flags">The flags of the update that needed the login.</param>
    protected internal virtual void Login(UpdateFlags flags) => SetActive();

    /// <summary>An automatic update pass reached the root, logged in (liferea's node_source_auto_update): updates the root if due.</summary>
    protected internal virtual void AutoUpdate()
    {
        if (Subscription is Subscription subscription)
        {
            Sources.AutoUpdateSubscription(subscription);
        }
    }

    /// <summary>Subscribes below this source (liferea's add_subscription).</summary>
    /// <param name="subscription">The new subscription.</param>
    /// <returns>The new node, or null when the source does not add feeds or adds them later.</returns>
    protected internal virtual Node? AddSubscription(Subscription subscription) => null;

    /// <summary>Creates a folder below this source (liferea's add_folder).</summary>
    /// <param name="title">The title.</param>
    /// <returns>The folder, or null when the source has no folders or adds them later.</returns>
    protected internal virtual Node? AddFolder(string title) => null;

    /// <summary>The user removes a node below the root (liferea's remove_node).</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether the source took care of it; false leaves the node.</returns>
    protected internal virtual bool RemoveNode(Node node) => false;

    /// <summary>The user marked an item below the root read or unread; the item is already changed locally (liferea's item_mark_read).</summary>
    /// <param name="item">The item.</param>
    /// <param name="read">The new state.</param>
    protected internal virtual void ItemReadChanged(Item item, bool read)
    {
    }

    /// <summary>The user flagged or unflagged an item below the root; the item is already changed locally (liferea's item_set_flag).</summary>
    /// <param name="item">The item.</param>
    /// <param name="flagged">The new state.</param>
    protected internal virtual void ItemFlagChanged(Item item, bool flagged)
    {
    }

    /// <summary>The user moved a node within this source (liferea's reparent_node and the webdav move hook).</summary>
    /// <param name="node">The node, already moved.</param>
    /// <param name="oldParent">Where it was.</param>
    /// <param name="newParent">Where it is now.</param>
    protected internal virtual void NodeMoved(Node node, Node oldParent, Node newParent)
    {
    }

    /// <summary>The root was removed from the feed list (liferea's source_delete); its tree file is deleted afterwards.</summary>
    protected internal virtual void Deleted()
    {
    }

    /// <summary>Releases what the instance holds (liferea's source_free).</summary>
    /// <param name="disposing">True when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
    }

    /// <summary>The login succeeded, or no login is needed (liferea's node_source_set_active).</summary>
    protected void SetActive() => Sources.SetState(this, NodeSourceLoginState.Active);

    /// <summary>The login failed (liferea's node_source_set_auth_failed).</summary>
    /// <param name="challenge">True to ask the user for credentials, false to wait for a manual update.</param>
    protected void SetAuthFailed(bool challenge) =>
        Sources.SetState(this, challenge ? NodeSourceLoginState.AuthChallenge : NodeSourceLoginState.AuthFailed);

    /// <summary>Keeps the token a login returned (liferea's node_source_set_auth_token); a new login replaces it.</summary>
    /// <param name="token">The token.</param>
    protected void SetAuthToken(string? token) => AuthToken = token;

    /// <summary>
    /// The folder a remote folder id maps to, created below <paramref name="parent"/> if missing
    /// (liferea's node_source_find_or_create_folder). Ids are <c>&lt;root id&gt;-folder-&lt;id&gt;</c>:
    /// liferea used the type id, so two accounts of one type shared folders.
    /// </summary>
    /// <param name="parent">Where a new folder goes.</param>
    /// <param name="id">The remote folder id, or null for the root.</param>
    /// <param name="name">The folder title.</param>
    /// <returns>The folder, or the root when <paramref name="id"/> is null.</returns>
    protected Node FindOrCreateFolder(Node parent, string? id, string name) => Sources.FindOrCreateFolder(this, parent, id, name);

    /// <summary>Moves a node into a folder of this source, or the root (liferea's node_source_update_folder); no remote sync.</summary>
    /// <param name="node">The node.</param>
    /// <param name="folder">The folder, or null for the root.</param>
    protected void MoveToFolder(Node node, Node? folder) => Sources.MoveToFolder(this, node, folder);

    /// <summary>Writes the tree below the root to its file now (liferea's opml_source_export).</summary>
    protected void ExportTree() => Sources.ExportTree(this);

    /// <summary>Updates the subscriptions below the root whose interval allows it (liferea's node_foreach_child_data with node_update_subscription).</summary>
    /// <param name="flags">The update flags.</param>
    protected void UpdateChildren(UpdateFlags flags) => Sources.UpdateChildren(this, flags);

    /// <summary>Updates a node and everything below it whose feed allows an update now (liferea's node_update_subscription).</summary>
    /// <param name="node">The node.</param>
    /// <param name="flags">The update flags.</param>
    protected void UpdateNode(Node node, UpdateFlags flags) => Sources.UpdateNode(node, flags);

    /// <summary>Updates the subscriptions below the root whose own interval is due (an automatic update pass over the tree).</summary>
    protected void AutoUpdateTree() => Sources.AutoUpdateTree(this);

    /// <summary>Updates one subscription now, whatever its interval (liferea's subscription_update).</summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="flags">The update flags.</param>
    protected void Update(Subscription subscription, UpdateFlags flags) => Sources.SubmitUpdate(subscription, flags);

    /// <summary>Shows an error to the user (liferea's ui_show_error_box).</summary>
    /// <param name="message">The message.</param>
    protected void ShowError(string message) => Sources.ShowError(message);

    /// <summary>The server ended the session: the next update logs in again (liferea never did).</summary>
    protected void ResetLogin()
    {
        AuthToken = null;
        Sources.SetState(this, NodeSourceLoginState.None);
    }
}
