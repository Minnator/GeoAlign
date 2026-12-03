using System.Runtime.InteropServices;
using System.Text;

namespace GeoAlign.Core;

public static unsafe class CrsMetadata
{
    public static string GetEsriWkt(string crs, string? dataDir = null)
    {
        if (string.IsNullOrWhiteSpace(crs) ||
            string.Equals(crs, "None", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Select a valid CRS.", nameof(crs));
        }

        var ctx = ProjNative.ContextCreate();
        if (ctx == null)
            throw new InvalidOperationException("Failed to create PROJ context.");

        void* obj = null;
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

            obj = ProjNative.Create(ctx, crs);
            if (obj == null || ProjNative.IsCrs(obj) == 0)
                throw new InvalidOperationException($"Invalid CRS: {crs}.");

            // PROJ owns this pointer. Copy the text before destroying the object.
            var wkt = ProjNative.AsWkt(ctx, obj, ProjNative.PJ_WKT1_ESRI, null);
            var result = wkt == null ? null : Marshal.PtrToStringUTF8((nint)wkt);

            if (string.IsNullOrWhiteSpace(result))
                throw new InvalidOperationException($"Cannot export CRS {crs} as ESRI WKT.");

            return result;
        }
        finally
        {
            if (obj != null)
                ProjNative.Destroy(obj);

            ProjNative.ContextDestroy(ctx);
        }
    }
}
