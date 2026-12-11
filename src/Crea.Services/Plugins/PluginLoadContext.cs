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
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    /// <inheritdoc />
    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        string? path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }

    private static bool IsShared(AssemblyName assemblyName) =>
        assemblyName.Name is string name && Default.Assemblies.Any(assembly => assembly.GetName().Name == name);
}
