#region

using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

/// <summary>Lightweight pure-C# polynomial fit for instant UI feedback (sync views, predicted reticles, drag preview).</summary>
internal sealed class RasterLocalTransform
{
   private readonly PolynomialFit _forward;
   private readonly PolynomialFit _inverse;

   private RasterLocalTransform(PolynomialFit forward, PolynomialFit inverse)
   {
      _forward = forward;
      _inverse = inverse;
   }

   public static RasterLocalTransform? TryFit(IReadOnlyList<RasterControlPoint> points, RasterModel model)
   {
      if (points.Count < 3)
         return null;

      var order = model == RasterModel.Polynomial2 && points.Count >= 7 ? 2 : 1;

      var src = points.Select(p => p.SourcePixel).ToArray();
      var dst = points.Select(p => p.ReferencePixel).ToArray();

      var fwd = PolynomialFit.TryCreate(src, dst, order) ?? (order == 2 ? PolynomialFit.TryCreate(src, dst, 1) : null);
      var inv = PolynomialFit.TryCreate(dst, src, order) ?? (order == 2 ? PolynomialFit.TryCreate(dst, src, 1) : null);

      return fwd is not null && inv is not null ? new RasterLocalTransform(fwd, inv) : null;
   }

   public Point2D Forward(Point2D sourcePixel) => _forward.Evaluate(sourcePixel);
   public Point2D Inverse(Point2D referencePixel) => _inverse.Evaluate(referencePixel);

   public double ForwardScaleAt(Point2D sourcePixel)
   {
      var p0 = _forward.Evaluate(sourcePixel);
      var px = _forward.Evaluate(new(sourcePixel.X + 1, sourcePixel.Y));
      var py = _forward.Evaluate(new(sourcePixel.X, sourcePixel.Y + 1));
      var area = Math.Abs((px.X - p0.X) * (py.Y - p0.Y) - (px.Y - p0.Y) * (py.X - p0.X));
      var s = Math.Sqrt(area);
      return double.IsFinite(s) && s > 1e-6 ? s : 1.0;
   }

   public double InverseScaleAt(Point2D referencePixel)
   {
      var p0 = _inverse.Evaluate(referencePixel);
      var px = _inverse.Evaluate(new(referencePixel.X + 1, referencePixel.Y));
      var py = _inverse.Evaluate(new(referencePixel.X, referencePixel.Y + 1));
      var area = Math.Abs((px.X - p0.X) * (py.Y - p0.Y) - (px.Y - p0.Y) * (py.X - p0.X));
      var s = Math.Sqrt(area);
      return double.IsFinite(s) && s > 1e-6 ? s : 1.0;
   }

   private sealed class PolynomialFit
   {
      private readonly double _cx,
                              _cy,
                              _scale;

      private readonly double[] _cu,
                                _cv;

      private readonly int _order;

      private PolynomialFit(double cx, double cy, double scale, double[] cu, double[] cv, int order)
      {
         _cx = cx;
         _cy = cy;
         _scale = scale;
         _cu = cu;
         _cv = cv;
         _order = order;
      }

      public Point2D Evaluate(Point2D p)
      {
         var x = (p.X - _cx) / _scale;
         var y = (p.Y - _cy) / _scale;
         if (_order == 1)
         {
            return new(_cu[0] + _cu[1] * x + _cu[2] * y,
                       _cv[0] + _cv[1] * x + _cv[2] * y);
         }

         var x2 = x * x;
         var xy = x * y;
         var y2 = y * y;
         return new(_cu[0] + _cu[1] * x + _cu[2] * y + _cu[3] * x2 + _cu[4] * xy + _cu[5] * y2,
                    _cv[0] + _cv[1] * x + _cv[2] * y + _cv[3] * x2 + _cv[4] * xy + _cv[5] * y2);
      }

      public static PolynomialFit? TryCreate(Point2D[] from, Point2D[] to, int order)
      {
         var n = from.Length;
         var k = order == 2 ? 6 : 3;
         if (n < k)
            return null;

         double cx = 0,
                cy = 0;
         for (var i = 0; i < n; i++)
         {
            cx += from[i].X;
            cy += from[i].Y;
         }

         cx /= n;
         cy /= n;

         double scale = 0;
         for (var i = 0; i < n; i++)
            scale = Math.Max(scale, Math.Max(Math.Abs(from[i].X - cx), Math.Abs(from[i].Y - cy)));
         if (!(scale > 0) || !double.IsFinite(scale))
            return null;

         var a = new double[k, k];
         var bu = new double[k];
         var bv = new double[k];
         Span<double> row = stackalloc double[k];

         for (var i = 0; i < n; i++)
         {
            var x = (from[i].X - cx) / scale;
            var y = (from[i].Y - cy) / scale;
            row[0] = 1;
            row[1] = x;
            row[2] = y;
            if (k == 6)
            {
               row[3] = x * x;
               row[4] = x * y;
               row[5] = y * y;
            }

            var u = to[i].X;
            var v = to[i].Y;
            for (var r = 0; r < k; r++)
            {
               bu[r] += row[r] * u;
               bv[r] += row[r] * v;
               for (var c = r; c < k; c++)
                  a[r, c] += row[r] * row[c];
            }
         }

         for (var r = 1; r < k; r++)
            for (var c = 0; c < r; c++)
               a[r, c] = a[c, r];

         if (!SolveLinear(a, bu, bv, k))
            return null;

         return new(cx, cy, scale, bu, bv, order);
      }

      private static bool SolveLinear(double[,] a, double[] bu, double[] bv, int k)
      {
         for (var col = 0; col < k; col++)
         {
            var pivot = col;
            var max = Math.Abs(a[col, col]);
            for (var r = col + 1; r < k; r++)
            {
               var val = Math.Abs(a[r, col]);
               if (val > max)
               {
                  max = val;
                  pivot = r;
               }
            }

            if (!(max > 1e-12) || !double.IsFinite(max))
               return false;

            if (pivot != col)
            {
               for (var c = col; c < k; c++)
                  (a[col, c], a[pivot, c]) = (a[pivot, c], a[col, c]);
               (bu[col], bu[pivot]) = (bu[pivot], bu[col]);
               (bv[col], bv[pivot]) = (bv[pivot], bv[col]);
            }

            var diag = a[col, col];
            for (var r = col + 1; r < k; r++)
            {
               var factor = a[r, col] / diag;
               if (factor == 0)
                  continue;

               for (var c = col; c < k; c++)
                  a[r, c] -= factor * a[col, c];
               bu[r] -= factor * bu[col];
               bv[r] -= factor * bv[col];
            }
         }

         for (var r = k - 1; r >= 0; r--)
         {
            var sumU = bu[r];
            var sumV = bv[r];
            for (var c = r + 1; c < k; c++)
            {
               sumU -= a[r, c] * bu[c];
               sumV -= a[r, c] * bv[c];
            }

            bu[r] = sumU / a[r, r];
            bv[r] = sumV / a[r, r];
            if (!double.IsFinite(bu[r]) || !double.IsFinite(bv[r]))
               return false;
         }

         return true;
      }
   }
}