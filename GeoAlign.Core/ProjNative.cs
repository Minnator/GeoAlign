#region

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#endregion

namespace GeoAlign.Core;

internal static unsafe partial class ProjNative
{
   private const string LIB_NAME = "proj";

   public const int PJ_FWD = 1;
   public const int PJ_INV = -1;

   static ProjNative()
   {
      NativeLibrary.SetDllImportResolver(typeof(ProjNative).Assembly, ResolveLibrary);
   }

   private static nint ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
   {
      if (libraryName != LIB_NAME)
         return nint.Zero;

      ReadOnlySpan<string> candidates = OperatingSystem.IsWindows()
                                           ? ["proj.dll", "proj_9.dll"]
                                           : OperatingSystem.IsMacOS()
                                              ? ["libproj.dylib", "libproj.25.dylib"]
                                              : ["libproj.so", "libproj.so.25"];

      foreach (var candidate in candidates)
         if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle))
            return handle;

      return nint.Zero;
   }

   [LibraryImport(LIB_NAME, EntryPoint = "proj_context_create")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* ContextCreate();

   [LibraryImport(LIB_NAME, EntryPoint = "proj_context_destroy")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* ContextDestroy(void* ctx);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_context_set_search_paths")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void ContextSetSearchPaths(void* ctx, int countPaths, byte** paths);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_create_crs_to_crs")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* CreateCrsToCrs(void* ctx, byte* sourceCrs, byte* targetCrs, void* area);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_normalize_for_visualization")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* NormalizeForVisualization(void* ctx, void* obj);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_destroy")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* Destroy(void* p);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_trans_generic")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial nuint TransGeneric(
      void* p,
      int direction,
      double* x,
      nuint sx,
      nuint nx,
      double* y,
      nuint sy,
      nuint ny,
      double* z,
      nuint sz,
      nuint nz,
      double* t,
      nuint st,
      nuint nt);
}