#region

using System.Text;

#endregion

namespace GeoAlign.Core;

public delegate void PointTransformAction(Span<Point2D> points);

public unsafe struct ProjTransform : IDisposable
{
   private void* _ctx;
   private void* _pj;

   public ProjTransform(ReadOnlySpan<byte> sourceCrsUtf8, ReadOnlySpan<byte> targetCrsUtf8, ReadOnlySpan<byte> dataDirUtf8 = default)
   {
      _ctx = ProjNative.ContextCreate();
      if (_ctx == null)
         throw new InvalidOperationException("Failed to create PROJ context.");

      if (!dataDirUtf8.IsEmpty)
      {
         fixed (byte* dirPtr = dataDirUtf8)
         {
            var paths = stackalloc byte*[1];
            paths[0] = dirPtr;
            ProjNative.ContextSetSearchPaths(_ctx, 1, paths);
         }
      }

      fixed (byte* srcPtr = sourceCrsUtf8)
         fixed (byte* dstPtr = targetCrsUtf8)
         {
            var raw = ProjNative.CreateCrsToCrs(_ctx, srcPtr, dstPtr, null);
            if (raw == null)
            {
               Dispose();
               throw new InvalidOperationException("Failed to create CRS transformation.");
            }

            _pj = ProjNative.NormalizeForVisualization(_ctx, raw);
            ProjNative.Destroy(raw);

            if (_pj == null)
            {
               Dispose();
               throw new InvalidOperationException("Failed to normalize CRS transformation.");
            }
         }
   }

   public static ProjTransform Create(string sourceCrs, string targetCrs, string? dataDir = null)
   {
      Span<byte> srcBuf = stackalloc byte[Encoding.UTF8.GetMaxByteCount(charCount: sourceCrs.Length) + 1];
      var srcLen = Encoding.UTF8.GetBytes(chars: sourceCrs, bytes: srcBuf);
      srcBuf[index: srcLen] = 0;

      Span<byte> dstBuf = stackalloc byte[Encoding.UTF8.GetMaxByteCount(charCount: targetCrs.Length) + 1];
      var dstLen = Encoding.UTF8.GetBytes(chars: targetCrs, bytes: dstBuf);
      dstBuf[index: dstLen] = 0;

      if (string.IsNullOrWhiteSpace(value: dataDir))
         return new(sourceCrsUtf8: srcBuf[..(srcLen + 1)], targetCrsUtf8: dstBuf[..(dstLen + 1)]);

      Span<byte> dirBuf = stackalloc byte[Encoding.UTF8.GetMaxByteCount(charCount: dataDir.Length) + 1];
      var dirLen = Encoding.UTF8.GetBytes(chars: dataDir, bytes: dirBuf);
      dirBuf[index: dirLen] = 0;

      return new(sourceCrsUtf8: srcBuf[..(srcLen + 1)], targetCrsUtf8: dstBuf[..(dstLen + 1)], dataDirUtf8: dirBuf[..(dirLen + 1)]);
   }

   public readonly nuint TransformInPlace(Span<Point2D> points, bool inverse = false)
   {
      if (points.IsEmpty)
         return 0;

      var count = (nuint)points.Length;
      var stride = (nuint)sizeof(Point2D);
      var dir = inverse ? ProjNative.PJ_INV : ProjNative.PJ_FWD;

      fixed (Point2D* ptr = points)
         return ProjNative.TransGeneric(_pj,
                                        dir,
                                        &ptr->X,
                                        stride,
                                        count,
                                        &ptr->Y,
                                        stride,
                                        count,
                                        null,
                                        0,
                                        0,
                                        null,
                                        0,
                                        0);
   }

   public void Dispose()
   {
      if (_pj != null)
      {
         ProjNative.Destroy(_pj);
         _pj = null;
      }

      if (_ctx != null)
      {
         ProjNative.ContextDestroy(_ctx);
         _ctx = null;
      }
   }
}