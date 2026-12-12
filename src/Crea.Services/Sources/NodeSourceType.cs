using Crea.Core.Model;

namespace Crea.Services.Sources;

/// <summary>How the user sets up a new node source of a type.</summary>
public enum NodeSourceSetup
{
    /// <summary>The account dialog: title, server (unless the type has a fixed one), username and password (liferea's new_node_source dialog).</summary>
    Account,

    /// <summary>The location dialog: a local file or an address of an OPML document (liferea's opml_source dialog).</summary>
    Location,
}

/// <summary>
/// A kind of node source (liferea's nodeSourceType): a feed list Crea keeps in step with somewhere
/// else, such as an OPML document or an online reader account. Types are registered with
/// <see cref="NodeSources"/>; each node source in the feed list is an instance created by
/// <see cref="Create"/>.
/// </summary>
public abstract class NodeSourceType
{
    /// <summary>The id stored in the feed list as <c>sourceType</c>, such as <c>fl_opml</c>.</summary>
    public abstract string Id { get; }

    /// <summary>The name shown in the "Select source" dialog and given to new accounts as their title.</summary>
    public abstract string Name { get; }

    /// <summary>The title a new source gets (the account dialog starts with it): the type's name unless the type says otherwise.</summary>
    public virtual string DefaultTitle => Name;

    /// <summary>Text shown above the account fields (liferea's addInfo, markup), or null.</summary>
    public virtual string? AddInfo => null;

    /// <summary>The fixed server address of a hosted service (liferea's url); null asks the user for it.</summary>
    public virtual string? ServerUrl => null;

    /// <summary>What instances of the type can do.</summary>
    public abstract NodeSourceCapabilities Capabilities { get; }

    /// <summary>Which dialog creates an instance.</summary>
    public virtual NodeSourceSetup Setup => NodeSourceSetup.Account;

    /// <summary>Whether the type has every one of <paramref name="capabilities"/>.</summary>
    /// <param name="capabilities">The capabilities.</param>
    /// <returns>True if all are present.</returns>
    public bool Has(NodeSourceCapabilities capabilities) => (Capabilities & capabilities) == capabilities;

    /// <summary>Creates the instance behind a node source root (liferea's source_new, without the setup it shares with every type).</summary>
    /// <param name="root">The node source root.</param>
    /// <param name="sources">The node source manager: the services an instance uses.</param>
    /// <returns>The instance.</returns>
    public abstract NodeSource Create(Node root, NodeSources sources);
}
