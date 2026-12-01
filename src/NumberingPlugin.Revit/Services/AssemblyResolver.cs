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

    /// <summary>Регистрирует обработчик AssemblyResolve ровно один раз (защита Interlocked) и запоминает каталог плагина.</summary>
    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        _pluginDirectory = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location) ?? string.Empty;
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
    }

    /// <summary>Снимает обработчик AssemblyResolve; если регистрации не было — ничего не делает.</summary>
    public static void Unregister()
    {
        if (Interlocked.Exchange(ref _registered, 0) == 0)
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
    }

    /// <summary>
    /// Ищет запрошенную сборку по имени в каталоге плагина и грузит LoadFrom.
    /// Если файла нет — возвращает null, и поиск продолжается стандартным механизмом AppDomain.
    /// </summary>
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
