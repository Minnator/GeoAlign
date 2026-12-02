
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace GeoAlign.Tests;

internal static class TestNativeLibraryResolver
{
    [ModuleInitializer]
    internal static void Register()
    {
        NativeLibrary.SetDllImportResolver(
            typeof(TestNativeLibraryResolver).Assembly,
            ResolveLibrary);
    }

    private static nint ResolveLibrary(
        string libraryName,
        Assembly assembly,
        DllImportSearchPath? searchPath)
    {
        if (libraryName != "sqlite3")
            return nint.Zero;

        string[] candidates;

        if (OperatingSystem.IsWindows())
            candidates = ["sqlite3.dll"];
        else if (OperatingSystem.IsLinux())
            candidates = ["libsqlite3.so.0", "libsqlite3.so"];
        else if (OperatingSystem.IsMacOS())
            candidates = ["libsqlite3.dylib"];
        else
            return nint.Zero;

        foreach (var candidate in candidates)
        {
            var localPath = Path.Combine(
                AppContext.BaseDirectory, candidate);

            if (NativeLibrary.TryLoad(localPath, out var handle))
                return handle;
        }

        foreach (var candidate in candidates)
        {
            if (NativeLibrary.TryLoad(
                candidate, assembly, searchPath, out var handle))
                return handle;
        }

        return nint.Zero;
    }
}
