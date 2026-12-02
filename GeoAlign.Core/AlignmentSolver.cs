#region

#endregion

namespace GeoAlign.Core;

public enum TransformModel
{
   Rigid,
   Helmert,
   Affine,
}

public static class AlignmentSolver
{
   public static Transform2D Solve(
      ReadOnlySpan<Point2D> source,
      ReadOnlySpan<Point2D> target,
      TransformModel model,
      Span<double> residuals,
      out double rmse)
   {
      var n = source.Length;
      if (n != target.Length || residuals.Length < n)
         throw new ArgumentException("Span lengths must match.");

      var minPoints = model == TransformModel.Affine ? 3 : 2;
      if (n < minPoints)
         throw new ArgumentException($"Model {model} requires at least {minPoints} fix points.");

      double sx = 0,
             sy = 0,
             tx = 0,
             ty = 0;
      for (var i = 0; i < n; i++)
      {
         sx += source[i].X;
         sy += source[i].Y;
         tx += target[i].X;
         ty += target[i].Y;
      }

      var meanSx = sx / n;
      var meanSy = sy / n;
      var meanTx = tx / n;
      var meanTy = ty / n;

      var transform = model switch
      {
         TransformModel.Rigid => SolveSimilarity(source, target, meanSx, meanSy, meanTx, meanTy, true),
         TransformModel.Helmert => SolveSimilarity(source, target, meanSx, meanSy, meanTx, meanTy, false),
         TransformModel.Affine => SolveAffine(source, target, meanSx, meanSy, meanTx, meanTy),
         _ => throw new ArgumentOutOfRangeException(nameof(model)),
      };

      double sumSq = 0;
      for (var i = 0; i < n; i++)
      {
         var predicted = transform.Apply(source[i]);
         var dx = predicted.X - target[i].X;
         var dy = predicted.Y - target[i].Y;
         var errSq = dx * dx + dy * dy;
         residuals[i] = Math.Sqrt(errSq);
         sumSq += errSq;
      }

      rmse = Math.Sqrt(sumSq / n);
      return transform;
   }

   private static Transform2D SolveSimilarity(
      ReadOnlySpan<Point2D> source,
      ReadOnlySpan<Point2D> target,
      double meanSx,
      double meanSy,
      double meanTx,
      double meanTy,
      bool unitScale)
   {
      double sxx = 0,
             aSum = 0,
             bSum = 0;

      for (var i = 0; i < source.Length; i++)
      {
         var x = source[i].X - meanSx;
         var y = source[i].Y - meanSy;
         var X = target[i].X - meanTx;
         var Y = target[i].Y - meanTy;

         sxx += x * x + y * y;
         aSum += x * X + y * Y;
         bSum += x * Y - y * X;
      }

      if (sxx < 1e-12)
         throw new InvalidOperationException("Degenerate source point configuration.");

      double a,
             b;
      if (unitScale)
      {
         var norm = double.Hypot(aSum, bSum);
         if (norm < 1e-12)
            throw new InvalidOperationException("Cannot determine rotation from degenerate points.");

         a = aSum / norm;
         b = -bSum / norm;
      }
      else
      {
         a = aSum / sxx;
         b = -bSum / sxx;
      }

      var c = -b;
      var d = a;
      var shiftX = meanTx - (a * meanSx + b * meanSy);
      var shiftY = meanTy - (c * meanSx + d * meanSy);

      return new(a, b, shiftX, c, d, shiftY);
   }

   private static Transform2D SolveAffine(
      ReadOnlySpan<Point2D> source,
      ReadOnlySpan<Point2D> target,
      double meanSx,
      double meanSy,
      double meanTx,
      double meanTy)
   {
      double m00 = 0,
             m01 = 0,
             m11 = 0;
      double rhsX0 = 0,
             rhsX1 = 0;
      double rhsY0 = 0,
             rhsY1 = 0;

      for (var i = 0; i < source.Length; i++)
      {
         var x = source[i].X - meanSx;
         var y = source[i].Y - meanSy;
         var X = target[i].X - meanTx;
         var Y = target[i].Y - meanTy;

         m00 += x * x;
         m01 += x * y;
         m11 += y * y;

         rhsX0 += x * X;
         rhsX1 += y * X;
         rhsY0 += x * Y;
         rhsY1 += y * Y;
      }

      var det = m00 * m11 - m01 * m01;
      if (Math.Abs(det) < 1e-12)
         throw new InvalidOperationException("Source points are collinear; affine transform is singular.");

      var invDet = 1.0 / det;
      var inv00 = m11 * invDet;
      var inv01 = -m01 * invDet;
      var inv11 = m00 * invDet;

      var a = inv00 * rhsX0 + inv01 * rhsX1;
      var b = inv01 * rhsX0 + inv11 * rhsX1;
      var c = inv00 * rhsY0 + inv01 * rhsY1;
      var d = inv01 * rhsY0 + inv11 * rhsY1;

      var shiftX = meanTx - (a * meanSx + b * meanSy);
      var shiftY = meanTy - (c * meanSx + d * meanSy);

      return new(a, b, shiftX, c, d, shiftY);
   }
}