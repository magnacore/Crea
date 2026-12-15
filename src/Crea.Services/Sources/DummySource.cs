using Crea.Core.Model;

namespace Crea.Services.Sources;

/// <summary>
/// The stand-in for a node source whose type Crea does not know (liferea's dummy_source.c): its
/// tree is shown but never fetched, its file is kept as it is, and it can be converted to local
/// subscriptions. The real type id stays in <see cref="Node.SourceType"/>, so the feed list keeps it.
/// </summary>
public sealed class DummySourceType : NodeSourceType
{
    /// <summary>liferea's NODE_SOURCE_TYPE_DUMMY_ID.</summary>
    public const string TypeId = "fl_dummy";

    /// <inheritdoc />
    public override string Id => TypeId;

    /// <inheritdoc />
    public override string Name => "Dummy Feed List Source";

    /// <inheritdoc />
    public override NodeSourceCapabilities Capabilities => NodeSourceCapabilities.None;

    /// <inheritdoc />
    public override NodeSource Create(Node root, NodeSources sources) => new DummySource(this, root, sources);

    private sealed class DummySource(NodeSourceType type, Node root, NodeSources sources) : NodeSource(type, root, sources)
    {
        public override bool CanUpdate => false;

        // liferea did not rewrite the file either: it belongs to the unknown type.
        public override bool ExportsTree => false;

        protected internal override void Initialize()
        {
            Root.IsAvailable = false;
            LoginState = NodeSourceLoginState.AuthFailed;
        }
    }
}
