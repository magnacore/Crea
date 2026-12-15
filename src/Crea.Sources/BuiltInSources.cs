using Crea.Services.Sources;
using Crea.Sources.GoogleReader;
using Crea.Sources.Opml;
using Crea.Sources.TinyTinyRss;
using Crea.Sources.WebDav;

namespace Crea.Sources;

/// <summary>The node source types Crea ships, in liferea's registration order (the order of the "Select source" dialog).</summary>
public static class BuiltInSources
{
    /// <summary>Creates one instance of every built-in type.</summary>
    /// <returns>The types.</returns>
    public static IReadOnlyList<NodeSourceType> Create() =>
    [
        new OpmlSourceType(),
        new GoogleReaderSourceType(GoogleReaderFlavor.Google),
        new GoogleReaderSourceType(GoogleReaderFlavor.Reedah),
        new TtrssSourceType(),
        new GoogleReaderSourceType(GoogleReaderFlavor.TheOldReader),
        new WebDavSourceType(),
        new GoogleReaderSourceType(GoogleReaderFlavor.Miniflux),
    ];
}
