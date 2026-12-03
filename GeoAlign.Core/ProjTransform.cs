#region

using System.Text;

#endregion

namespace GeoAlign.Core;

public delegate void PointTransformAction(Span<Point2D> points);

/// <summary>Owns one native PROJ context and transformation. Not thread-safe.</summary>
public sealed unsafe class ProjTransform : IDisposable
{
   private void* _ctx;
   private void* _pj;

   public ProjTransform(ReadOnlySpan<byte> sourceCrsUtf8, ReadOnlySpan<byte> targetCrsUtf8, ReadOnlySpan<byte> dataDirUtf8 = default)
   {
      ValidateCString(sourceCrsUtf8, nameof(sourceCrsUtf8));
      ValidateCString(targetCrsUtf8, nameof(targetCrsUtf8));
      if (!dataDirUtf8.IsEmpty)
         ValidateCString(dataDirUtf8, nameof(dataDirUtf8));
      _ctx = ProjNative.ContextCreate();
      if (_ctx == null)
         throw new InvalidOperationException("Failed to create PROJ context.");

      try
      {
         if (!dataDirUtf8.IsEmpty)
         {
            fixed (byte* dir = dataDirUtf8)
            {
               var paths = stackalloc byte*[1];
               paths[0] = dir;
               ProjNative.ContextSetSearchPaths(_ctx, 1, paths);
            }
         }

         fixed (byte* src = sourceCrsUtf8)
            fixed (byte* dst = targetCrsUtf8)
            {
               var raw = ProjNative.CreateCrsToCrs(_ctx, src, dst, null);
               if (raw == null)
                  throw new InvalidOperationException("Failed to create CRS transformation.");

               try
               {
                  _pj = ProjNative.NormalizeForVisualization(_ctx, raw);
                  if (_pj == null)
                     throw new InvalidOperationException("Failed to normalize CRS transformation.");
               }
               finally
               {
                  ProjNative.Destroy(raw);
               }
            }
      }
      catch
      {
         Dispose();
         throw;
      }
   }

   private static void ValidateCString(ReadOnlySpan<byte> bytes, string name)
   {
      if (bytes.Length < 2 || bytes[^1] != 0 || bytes[..^1].Contains((byte)0))
         throw new ArgumentException("Expected a non-empty null-terminated UTF-8 string.", name);
   }

   public static ProjTransform Create(string sourceCrs, string targetCrs, string? dataDir = null)
   {
      if (string.IsNullOrWhiteSpace(sourceCrs) || string.IsNullOrWhiteSpace(targetCrs))
         throw new ArgumentException("Source and target CRS are required.");

      var source = Encoding.UTF8.GetBytes(sourceCrs + "\0");
      var target = Encoding.UTF8.GetBytes(targetCrs + "\0");
      return string.IsNullOrWhiteSpace(dataDir)
                ? new(source, target)
                : new(source, target, Encoding.UTF8.GetBytes(dataDir + "\0"));
   }

   public nuint TransformInPlace(Span<Point2D> points, bool inverse = false)
   {
      if (_pj == null)
         throw new ObjectDisposedException(nameof(ProjTransform));

      if (points.IsEmpty)
         return 0;

      var count = (nuint)points.Length;
      var stride = (nuint)sizeof(Point2D);
      var direction = inverse ? ProjNative.PJ_INV : ProjNative.PJ_FWD;
      ProjNative.ResetError(_pj);
      nuint transformed;
      fixed (Point2D* ptr = points)
         transformed = ProjNative.TransGeneric(_pj,
                                               direction,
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
      var error = ProjNative.GetError(_pj);
      if (error != 0)
         throw new InvalidOperationException($"PROJ coordinate transformation failed (error {error}). Check the CRS and coordinates.");

      return transformed;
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