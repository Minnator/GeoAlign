using System.Runtime.InteropServices;
using System.Text;

namespace GeoAlign.Core;

public static unsafe class CrsMetadata
{
    public static string GetEsriWkt(string crs, string? dataDir = null) =>
        GetWkt(crs, ProjNative.PJ_WKT1_ESRI, dataDir);

    public static string GetOgcWkt(string crs, string? dataDir = null) =>
        GetWkt(crs, ProjNative.PJ_WKT1_GDAL, dataDir);

    public static string GetWkt2(string crs, string? dataDir = null) =>
        GetWkt(crs, ProjNative.PJ_WKT2_2019, dataDir);

    private static void* CreateContext(string? dataDir)
    {
        var ctx = ProjNative.ContextCreate();
        if (ctx == null)
            throw new InvalidOperationException("Failed to create PROJ context.");
        try
        {
            if (!string.IsNullOrWhiteSpace(dataDir))
            {
                var bytes = Encoding.UTF8.GetBytes(dataDir + "\0");
                fixed (byte* dir = bytes)
                {
                    var paths = stackalloc byte*[1];
                    paths[0] = dir;
                    ProjNative.ContextSetSearchPaths(ctx, 1, paths);
                }
            }
            return ctx;
        }
        catch
        {
            ProjNative.ContextDestroy(ctx);
            throw;
        }
    }

    private static void* CreateCrs(void* ctx, string crs)
    {
        if (string.IsNullOrWhiteSpace(crs) ||
            string.Equals(crs, "None", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select a valid CRS.", nameof(crs));

        var obj = ProjNative.Create(ctx, crs);
        if (obj == null)
            throw new InvalidOperationException($"Invalid CRS: {crs}.");
        if (ProjNative.IsCrs(obj) != 0)
            return obj;
        ProjNative.Destroy(obj);
        throw new InvalidOperationException($"Invalid CRS: {crs}.");
    }

    private static string GetWkt(string crs, int format, string? dataDir)
    {
        var ctx = CreateContext(dataDir);
        void* obj = null;
        try
        {
            obj = CreateCrs(ctx, crs);
            var wkt = ProjNative.AsWkt(ctx, obj, format, null);
            var result = wkt == null ? null : Marshal.PtrToStringUTF8((nint)wkt);
            return !string.IsNullOrWhiteSpace(result) ? result :
                throw new InvalidOperationException($"Cannot export CRS {crs} as WKT.");
        }
        finally
        {
            if (obj != null) ProjNative.Destroy(obj);
            ProjNative.ContextDestroy(ctx);
        }
    }

    public static bool AreEquivalent(string first, string second, string? dataDir = null)
    {
        var ctx = CreateContext(dataDir);
        void* a = null;
        void* b = null;
        try
        {
            a = CreateCrs(ctx, first);
            b = CreateCrs(ctx, second);
            return ProjNative.IsEquivalentTo(a, b,
                ProjNative.PJ_COMP_EQUIVALENT_EXCEPT_AXIS_ORDER_GEOGCRS) != 0;
        }
        finally
        {
            if (b != null) ProjNative.Destroy(b);
            if (a != null) ProjNative.Destroy(a);
            ProjNative.ContextDestroy(ctx);
        }
    }
}
