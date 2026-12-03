#region

using System.Reflection;
using System.Runtime.InteropServices;

#endregion

namespace GeoAlign.Core;

internal static class NativeLibraryResolver
{
   static NativeLibraryResolver()
   {
      NativeLibrary.SetDllImportResolver(typeof(NativeLibraryResolver).Assembly,
                                         ResolveLibrary);
   }

   // Ensures that the resolver is registered exactly once.
   internal static void EnsureRegistered()
   {
   }

   private static nint ResolveLibrary(
      string libraryName,
      Assembly assembly,
      DllImportSearchPath? searchPath)
   {
      var candidates = libraryName switch
      {
         "proj" => GetProjCandidates(),
         "sqlite3" => GetSqliteCandidates(),
         _ => [],
      };

      foreach (var candidate in candidates)
      {
         var localPath = Path.Combine(AppContext.BaseDirectory, candidate);
         if (File.Exists(localPath) && NativeLibrary.TryLoad(localPath, out var localHandle))
            return localHandle;

         if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle))
            return handle;
      }

      return nint.Zero;
   }

   private static string[] GetProjCandidates()
   {
      if (OperatingSystem.IsWindows())
         return ["proj.dll", "proj_9.dll"];

      if (OperatingSystem.IsMacOS())
         return ["libproj.dylib", "libproj.25.dylib"];

      if (OperatingSystem.IsLinux())
         return ["libproj.so", "libproj.so.25"];

      return [];
   }

   private static string[] GetSqliteCandidates()
   {
      if (OperatingSystem.IsWindows())
         return ["sqlite3.dll"];

      if (OperatingSystem.IsMacOS())
         return ["libsqlite3.dylib"];

      if (OperatingSystem.IsLinux())
         return ["libsqlite3.so.0", "libsqlite3.so"];

      return [];
   }
}