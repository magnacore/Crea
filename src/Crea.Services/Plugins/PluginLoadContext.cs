using System.Reflection;
using System.Runtime.Loader;

namespace Crea.Services.Plugins;

/// <summary>
/// Loads one plugin and its own dependencies in isolation, so it can be unloaded when disabled.
/// Every assembly the host has loaded (Crea's contracts <c>Crea.Sdk</c> and <c>Crea.Core</c>,
/// Avalonia, the BCL) comes from the host, even when a plugin ships its own copy, so types match on
/// both sides.
/// </summary>
/// <param name="mainAssemblyPath">The plugin's main assembly.</param>
internal sealed class PluginLoadContext(string mainAssemblyPath)
    : AssemblyLoadContext("plugin:" + Path.GetFileNameWithoutExtension(mainAssemblyPath), isCollectible: true)
{
    private readonly AssemblyDependencyResolver _resolver = new(mainAssemblyPath);

    /// <inheritdoc />
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (IsShared(assemblyName))
        {
            return null;
        }

        string? path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromFile(path);
    }

    /// <inheritdoc />
    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        string? path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }

    private static bool IsShared(AssemblyName assemblyName) =>
        assemblyName.Name is string name && Default.Assemblies.Any(assembly => assembly.GetName().Name == name);

    /// <summary>
    /// Loads an assembly from a copy in memory, never by path: Windows keeps a file loaded by path
    /// locked for as long as its load context lives, so a plugin could not be removed or replaced
    /// while Crea ran. The symbols come along when they are there.
    /// </summary>
    /// <param name="path">The assembly file.</param>
    /// <returns>The assembly.</returns>
    public Assembly LoadFromFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using MemoryStream image = new(File.ReadAllBytes(path));
        string symbols = Path.ChangeExtension(path, ".pdb");
        if (!File.Exists(symbols))
        {
            return LoadFromStream(image);
        }

        using MemoryStream debug = new(File.ReadAllBytes(symbols));
        return LoadFromStream(image, debug);
    }
}
