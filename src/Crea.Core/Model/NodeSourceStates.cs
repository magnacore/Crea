namespace Crea.Core.Model;

/// <summary>What a node source type can do (liferea's nodeSourceCapability; the values are liferea's).</summary>
[Flags]
public enum NodeSourceCapabilities
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>The default feed list source (the root).</summary>
    IsRoot = 1 << 0,

    /// <summary>The user can create sources of this type ("New Source...").</summary>
    DynamicCreation = 1 << 1,

    /// <summary>The source's feed list can be changed.</summary>
    WritableFeedList = 1 << 2,

    /// <summary>Feeds can be added.</summary>
    AddFeed = 1 << 3,

    /// <summary>Folders can be added.</summary>
    AddFolder = 1 << 4,

    /// <summary>Folders can nest.</summary>
    HierarchicFeedList = 1 << 5,

    /// <summary>Item read and flag states are synchronised with the remote side.</summary>
    ItemStateSync = 1 << 6,

    /// <summary>The source can be converted to local subscriptions.</summary>
    ConvertToLocal = 1 << 7,

    /// <summary>A Google Reader API clone.</summary>
    GoogleReaderApi = 1 << 8,

    /// <summary>The source logs in (its login state matters).</summary>
    CanLogin = 1 << 9,

    /// <summary>Moving a node to another parent is synchronised.</summary>
    ReparentNode = 1 << 10,
}

/// <summary>A node source's login state (liferea's nodeSourceState; the values are liferea's and appear in the update monitor).</summary>
public enum NodeSourceLoginState
{
    /// <summary>No login tried yet.</summary>
    None = 0,

    /// <summary>Logging in.</summary>
    InProgress = 1,

    /// <summary>Logged in.</summary>
    Active = 2,

    /// <summary>The login failed; only the user retries it.</summary>
    AuthFailed = 3,

    /// <summary>The login failed and the user is asked for credentials.</summary>
    AuthChallenge = 4,

    /// <summary>The source is being converted to local subscriptions; nothing more happens.</summary>
    Migrate = 5,
}

/// <summary>How far a node of an online account is in sync (liferea's NODE_SYNC_STATE_*).</summary>
[Flags]
public enum NodeSyncState
{
    /// <summary>In sync.</summary>
    InSync = 0,

    /// <summary>The node itself must be uploaded.</summary>
    DirtyFeed = 1,

    /// <summary>Item states must be uploaded.</summary>
    DirtyItems = 2,

    /// <summary>Loaded from the local copy and not yet matched with the remote list.</summary>
    InitialImport = 4,
}
