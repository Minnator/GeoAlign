#region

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
      NativeLibraryResolver.EnsureRegistered();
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

   // PJ_WKT_TYPE.PJ_WKT1_ESRI in proj.h.
   internal const int PJ_WKT1_ESRI = 5;
   internal const int PJ_WKT1_GDAL = 4;
   internal const int PJ_WKT2_2019 = 2;
   internal const int PJ_COMP_EQUIVALENT_EXCEPT_AXIS_ORDER_GEOGCRS = 2;

   [LibraryImport(LIB_NAME, EntryPoint = "proj_is_equivalent_to")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial int IsEquivalentTo(void* first, void* second, int criterion);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_create", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* Create(void* ctx, string definition);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_is_crs")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial int IsCrs(void* obj);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_as_wkt")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial byte* AsWkt(void* ctx, void* obj, int type, byte** options);
}
