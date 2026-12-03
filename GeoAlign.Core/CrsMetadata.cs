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
    // Only accept an unambiguous, equivalent EPSG match for a 2D CRS.
    public static string? IdentifyEpsg(string? definition, string? dataDir = null)
    {
        if (string.IsNullOrWhiteSpace(definition) ||
            definition.Equals("undefined", StringComparison.OrdinalIgnoreCase))
            return null;

        var ctx = CreateContext(dataDir);
        void* obj = null;
        void* list = null;
        int* confidence = null;
        try
        {
            obj = ProjNative.Create(ctx, definition);
            if (obj == null || ProjNative.IsCrs(obj) == 0)
                return null;

            list = ProjNative.Identify(ctx, obj, "EPSG", null, &confidence);
            if (list == null || confidence == null)
                return null;

            string? match = null;
            for (var i = 0; i < ProjNative.ListGetCount(list); i++)
            {
                if (confidence[i] < 90)
                    continue;
                var candidate = ProjNative.ListGet(ctx, list, i);
                if (candidate == null)
                    continue;
                try
                {
                    // PJ_TYPE_GEOGRAPHIC_2D_CRS = 12; PJ_TYPE_PROJECTED_CRS = 15.
                    if (ProjNative.GetObjectType(candidate) is not (12 or 15) ||
                        ProjNative.IsEquivalentTo(obj, candidate,
                            ProjNative.PJ_COMP_EQUIVALENT_EXCEPT_AXIS_ORDER_GEOGCRS) == 0)
                        continue;
                    var ptr = ProjNative.GetIdCode(candidate, 0);
                    var code = ptr == null ? null : Marshal.PtrToStringUTF8((nint)ptr);
                    if (!int.TryParse(code, out var epsg) || epsg <= 0)
                        continue;
                    var value = $"EPSG:{epsg}";
                    if (match is not null && match != value)
                        return null;
                    match = value;
                }
                finally { ProjNative.Destroy(candidate); }
            }
            return match;
        }
        finally
        {
            if (confidence != null) ProjNative.IntListDestroy(confidence);
            if (list != null) ProjNative.ListDestroy(list);
            if (obj != null) ProjNative.Destroy(obj);
            ProjNative.ContextDestroy(ctx);
        }
    }

    /// <summary>Read the native axis unit. GeoAlign supports degree-based geographic
    /// 2D and projected 2D CRS with a shared linear unit on both axes.</summary>
    public static CoordinateUnit? GetCoordinateUnit(string? crs, string? dataDir = null)
    {
        if (string.IsNullOrWhiteSpace(crs) || crs.Equals("None", StringComparison.OrdinalIgnoreCase))
            return null;
        var ctx = CreateContext(dataDir);
        void* obj = null;
        void* cs = null;
        try
        {
            obj = CreateCrs(ctx, crs);
            var type = ProjNative.GetObjectType(obj);
            if (type is not (12 or 15))
                throw new NotSupportedException("Only geographic and projected 2D CRS are supported.");
            cs = ProjNative.GetCoordinateSystem(ctx, obj);
            if (cs == null || ProjNative.GetAxisCount(ctx, cs) != 2)
                throw new NotSupportedException("A two-dimensional coordinate system is required.");
            double xFactor = 0, yFactor = 0;
            byte* unitName = null;
            byte* unitCode = null;
            if (ProjNative.GetAxisInfo(ctx, cs, 0, null, null, null, &xFactor, &unitName, null, &unitCode) == 0 ||
                ProjNative.GetAxisInfo(ctx, cs, 1, null, null, null, &yFactor, null, null, null) == 0 ||
                !double.IsFinite(xFactor) || xFactor <= 0 || xFactor != yFactor)
                throw new NotSupportedException("The two CRS axes must use the same known unit.");
            if (type == 12)
            {
                // PROJ's visualization-normalized operations use longitude/latitude in degrees.
                // Reject other angular units rather than silently misinterpreting source files.
                if (Math.Abs(xFactor - Math.PI / 180) > 1e-14)
                    throw new NotSupportedException("Geographic CRS with non-degree angular units are not supported.");
                return new CoordinateUnit("°", true, xFactor);
            }
            var name = unitName == null ? null : Marshal.PtrToStringUTF8((nint)unitName);
            var code = unitCode == null ? null : Marshal.PtrToStringUTF8((nint)unitCode);
            var symbol = code switch { "9001" => "m", "9002" => "ft", "9003" => "US survey ft", _ => name };
            if (string.IsNullOrWhiteSpace(symbol))
                throw new NotSupportedException("Unknown projected CRS unit.");
            return new CoordinateUnit(symbol, false, xFactor);
        }
        finally
        {
            if (cs != null) ProjNative.Destroy(cs);
            if (obj != null) ProjNative.Destroy(obj);
            ProjNative.ContextDestroy(ctx);
        }
    }
}
