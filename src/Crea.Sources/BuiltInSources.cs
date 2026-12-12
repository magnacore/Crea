using Crea.Services.Sources;
using Crea.Sources.Opml;

namespace Crea.Sources;

/// <summary>The node source types Crea ships, in liferea's registration order (the order of the "Select source" dialog).</summary>
public static class BuiltInSources
{
    /// <summary>Creates one instance of every built-in type.</summary>
    /// <returns>The types.</returns>
    public static IReadOnlyList<NodeSourceType> Create() =>
    [
        new OpmlSourceType(),
    ];
}
