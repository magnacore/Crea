namespace Crea.Core.Model;

/// <summary>
/// Creates nodes and maps ids to them (liferea's global node table). Ids are seven random
/// lowercase letters, as in liferea, and never collide with a registered id. Thread-safe.
/// </summary>
public sealed class NodeRegistry
{
    private const int IdLength = 7;
    private readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private readonly Random _random;

    /// <summary>Creates a registry that draws ids from <see cref="Random.Shared"/>.</summary>
    public NodeRegistry()
        : this(Random.Shared)
    {
    }

    /// <summary>Creates a registry that draws ids from <paramref name="random"/> (tests pass a predictable one).</summary>
    /// <param name="random">The random source.</param>
    public NodeRegistry(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        _random = random;
    }

    /// <summary>Creates and registers a node of the given kind with a fresh id.</summary>
    /// <param name="provider">The node kind.</param>
    /// <returns>The new node.</returns>
    public Node Create(INodeProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_lock)
        {
            Node node = new(NewId(), provider);
            _nodes.Add(node.Id, node);
            return node;
        }
    }

    /// <summary>Finds a registered node.</summary>
    /// <param name="id">The node id.</param>
    /// <returns>The node, or <see langword="null"/>.</returns>
    public Node? Find(string? id)
    {
        if (id is null)
        {
            return null;
        }

        lock (_lock)
        {
            return _nodes.GetValueOrDefault(id);
        }
    }

    /// <summary>
    /// Gives <paramref name="node"/> a specific id (an id read from the feed list), unless another
    /// node already has it; liferea then keeps the fresh id.
    /// </summary>
    /// <param name="node">A registered node.</param>
    /// <param name="id">The wanted id.</param>
    /// <returns>True if the node now has <paramref name="id"/>.</returns>
    public bool TryChangeId(Node node, string id)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrEmpty(id);
        lock (_lock)
        {
            if (node.Id == id)
            {
                return true;
            }

            if (_nodes.ContainsKey(id))
            {
                return false;
            }

            _nodes.Remove(node.Id);
            node.Id = id;
            _nodes.Add(id, node);
            return true;
        }
    }

    /// <summary>Forgets a node's id (after the node is removed from the feed list).</summary>
    /// <param name="node">The node.</param>
    public void Remove(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        lock (_lock)
        {
            if (_nodes.TryGetValue(node.Id, out Node? registered) && registered == node)
            {
                _nodes.Remove(node.Id);
            }
        }
    }

    /// <summary>A random unused id. Uses 'a'-'z'; liferea's off-by-one never produced 'z'.</summary>
    private string NewId()
    {
        Span<char> id = stackalloc char[IdLength];
        string candidate;
        do
        {
            for (int i = 0; i < IdLength; i++)
            {
                id[i] = (char)('a' + _random.Next(26));
            }

            candidate = new string(id);
        }
        while (_nodes.ContainsKey(candidate));

        return candidate;
    }
}
