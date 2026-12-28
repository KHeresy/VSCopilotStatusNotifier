using System.Reflection;

namespace CopilotApiProbe;

internal static class AssemblyResolver
{
    private static readonly object Gate = new();
    private static bool _installed;
    private static string[]? _searchDirectories;

    public static void Install()
    {
        lock (Gate)
        {
            if (_installed)
            {
                return;
            }

            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            _installed = true;
        }
    }

    public static void Uninstall()
    {
        lock (Gate)
        {
            if (!_installed)
            {
                return;
            }

            AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
            _installed = false;
        }
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        try
        {
            var requested = new AssemblyName(args.Name);
            var name = requested.Name;
            if (string.IsNullOrEmpty(name) || name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(assembly.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return assembly;
                }
            }

            foreach (var directory in GetSearchDirectories())
            {
                var candidate = Path.Combine(directory, name + ".dll");
                if (!File.Exists(candidate))
                {
                    continue;
                }

                try
                {
                    return Assembly.LoadFrom(candidate);
                }
                catch
                {
                    return null;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    private static string[] GetSearchDirectories()
    {
        if (_searchDirectories is not null)
        {
            return _searchDirectories;
        }

        var ide = AppDomain.CurrentDomain.BaseDirectory;
        _searchDirectories = new[]
        {
            Path.Combine(ide, @"CommonExtensions\Microsoft\Microsoft.VisualStudio.Copilot.Contracts"),
            Path.Combine(ide, @"Extensions\Microsoft\Copilot\Conversations.Service"),
            Path.Combine(ide, "PrivateAssemblies"),
            Path.Combine(ide, "PublicAssemblies"),
            Path.Combine(ide, @"CommonExtensions\Microsoft\ModelBuilder"),
            ide,
        };
        return _searchDirectories;
    }
}