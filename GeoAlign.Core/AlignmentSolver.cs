namespace GeoAlign.Core;

public enum TransformModel
{
   Rigid,
   Helmert,
   Affine,
}

public static class AlignmentSolver
{
   // Dimensionless cutoff: reject geometrically singular or nearly singular fits,
   // independent of whether the source coordinates use degrees, metres or feet.
   private const double RankTolerance = 1e-14;

   public static Transform2D Solve(ReadOnlySpan<Point2D> source,
                                   ReadOnlySpan<Point2D> target,
                                   TransformModel model,
                                   Span<double> residuals,
                                   out double rmse)
   {
      if (!Enum.IsDefined(model))
         throw new ArgumentOutOfRangeException(nameof(model));

      var n = source.Length;
      if (n != target.Length || residuals.Length < n)
         throw new ArgumentException("Span lengths must match.");

      var minPoints = model == TransformModel.Affine ? 3 : 2;
      if (n < minPoints)
         throw new ArgumentException($"Model {model} requires at least {minPoints} fix points.");

      var (sCenter, sScale) = CenterAndScale(source);
      var (tCenter, tScale) = CenterAndScale(target);
      if (sScale == 0 || tScale == 0)
         throw new InvalidOperationException("Degenerate source or target point configuration.");

      double xx = 0,
             xy = 0,
             yy = 0,
             xu = 0,
             yu = 0,
             xv = 0,
             yv = 0;
      for (var i = 0; i < n; i++)
      {
         var x = (source[i].X - sCenter.X) / sScale;
         var y = (source[i].Y - sCenter.Y) / sScale;
         var u = (target[i].X - tCenter.X) / tScale;
         var v = (target[i].Y - tCenter.Y) / tScale;
         xx += x * x;
         xy += x * y;
         yy += y * y;
         xu += x * u;
         yu += y * u;
         xv += x * v;
         yv += y * v;
      }

      double a,
             b,
             c,
             d;
      var ratio = tScale / sScale;
      if (model == TransformModel.Affine)
      {
         var trace = xx + yy;
         var det = xx * yy - xy * xy;
         if (!(det > RankTolerance * trace * trace))
            throw new InvalidOperationException("Source points are collinear or nearly collinear; affine transform is singular.");

         a = (yy * xu - xy * yu) / det;
         b = (xx * yu - xy * xu) / det;
         c = (yy * xv - xy * yv) / det;
         d = (xx * yv - xy * xv) / det;
         var norm = a * a + b * b + c * c + d * d;
         if (!(Math.Abs(a * d - b * c) > RankTolerance * norm))
            throw new InvalidOperationException("The fitted affine transformation is singular or nearly singular.");

         a *= ratio;
         b *= ratio;
         c *= ratio;
         d *= ratio;
      }
      else
      {
         var dot = xu + yv;
         var cross = xv - yu;
         var norm = double.Hypot(dot, cross);
         if (!(norm > RankTolerance * (xx + yy)))
            throw new InvalidOperationException("Cannot determine a stable rotation from the control points.");

         var factor = model == TransformModel.Rigid ? 1 / norm : ratio / (xx + yy);
         a = d = dot * factor;
         c = cross * factor;
         b = -c;
      }

      var tx = tCenter.X - (a * sCenter.X + b * sCenter.Y);
      var ty = tCenter.Y - (c * sCenter.X + d * sCenter.Y);
      var transform = new Transform2D(a, b, tx, c, d, ty);
      if (!double.IsFinite(a) ||
          !double.IsFinite(b) ||
          !double.IsFinite(c) ||
          !double.IsFinite(d) ||
          !double.IsFinite(tx) ||
          !double.IsFinite(ty) ||
          (model != TransformModel.Rigid &&
           (!double.IsFinite(ratio) ||
            ratio <= 0 ||
            double.Hypot(a, c) == 0 ||
            double.Hypot(b, d) == 0)))
         throw new InvalidOperationException("Alignment produced invalid or unrepresentable parameters.");

      double maximum = 0;
      for (var i = 0; i < n; i++)
      {
         var predicted = transform.Apply(source[i]);
         var residual = double.Hypot(predicted.X - target[i].X, predicted.Y - target[i].Y);
         if (!double.IsFinite(residual))
            throw new InvalidOperationException("Alignment produced invalid residuals.");

         residuals[i] = residual;
         maximum = Math.Max(maximum, residual);
      }

      // Scale the sum of squares to avoid needless overflow or underflow.
      double sum = 0;
      if (maximum != 0)
      {
         for (var i = 0; i < n; i++)
         {
            var r = residuals[i] / maximum;
            sum += r * r;
         }
      }

      rmse = maximum * Math.Sqrt(sum / n);
      return transform;
   }

   private static (Point2D Center, double Scale) CenterAndScale(ReadOnlySpan<Point2D> points)
   {
      // Center relative to the first point to retain small variations on large offsets.
      var origin = points[0];
      double dx = 0,
             dy = 0;
      foreach (var p in points)
      {
         if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
            throw new InvalidOperationException("Invalid control point coordinate.");

         dx += (p.X - origin.X) / points.Length;
         dy += (p.Y - origin.Y) / points.Length;
      }

      var center = new Point2D(origin.X + dx, origin.Y + dy);
      double scale = 0;
      foreach (var p in points)
         scale = Math.Max(scale, Math.Max(Math.Abs(p.X - center.X), Math.Abs(p.Y - center.Y)));
      if (!double.IsFinite(scale))
         throw new InvalidOperationException("Control point range is too large.");

      return (center, scale);
   }
}