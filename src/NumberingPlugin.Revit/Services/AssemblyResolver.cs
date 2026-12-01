#if NETFRAMEWORK
using System.IO;
using System.Reflection;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Подгружает сопутствующие NuGet-зависимости из директории плагина в общем AppDomain Revit 2021-2024.
/// </summary>
internal static class AssemblyResolver
{
    private static int _registered;
    private static string _pluginDirectory = string.Empty;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        _pluginDirectory = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location) ?? string.Empty;
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
    }

    public static void Unregister()
    {
        if (Interlocked.Exchange(ref _registered, 0) == 0)
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        if (string.IsNullOrEmpty(_pluginDirectory))
        {
            return null;
        }

        var requestedName = new AssemblyName(args.Name);
        if (string.IsNullOrEmpty(requestedName.Name))
        {
            return null;
        }

        string candidatePath = Path.Combine(_pluginDirectory, requestedName.Name + ".dll");
        if (!File.Exists(candidatePath))
        {
            return null;
        }

        try
        {
            return Assembly.LoadFrom(candidatePath);
        }
        catch
        {
            return null;
        }
    }
}
#endif
