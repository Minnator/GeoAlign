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

   [LibraryImport(LIB_NAME, EntryPoint = "proj_identify", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* Identify(void* ctx,
                                        void* obj,
                                        string authority,
                                        byte** options,
                                        int** confidence);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_list_get_count")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial int ListGetCount(void* list);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_list_get")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* ListGet(void* ctx, void* list, int index);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_list_destroy")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void ListDestroy(void* list);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_int_list_destroy")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void IntListDestroy(int* list);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_get_id_code")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial byte* GetIdCode(void* obj, int index);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_get_type")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial int GetObjectType(void* obj);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_crs_get_coordinate_system")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial void* GetCoordinateSystem(void* ctx, void* crs);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_cs_get_axis_count")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial int GetAxisCount(void* ctx, void* cs);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_cs_get_axis_info")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial int GetAxisInfo(void* ctx,
                                         void* cs,
                                         int index,
                                         byte** name,
                                         byte** abbreviation,
                                         byte** direction,
                                         double* factor,
                                         byte** unitName,
                                         byte** unitAuthority,
                                         byte** unitCode);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_errno_reset")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial int ResetError(void* obj);

   [LibraryImport(LIB_NAME, EntryPoint = "proj_errno")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   public static partial int GetError(void* obj);
}