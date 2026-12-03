#region

using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class AlignmentSolverTests
{
   [Test]
   public void Solve_Rigid_RecoversRotationAndTranslationWithUnitScale()
   {
      var angle = Math.PI / 4.0;
      var cos = Math.Cos(angle);
      var sin = Math.Sin(angle);
      var expected = new Transform2D(cos, -sin, 500_000.0, sin, cos, 6_100_000.0);

      Span<Point2D> src = [new(0, 0), new(100, 0), new(100, 50), new(0, 50)];
      Span<Point2D> tgt = stackalloc Point2D[src.Length];
      for (var i = 0; i < src.Length; i++)
         tgt[i] = expected.Apply(src[i]);

      Span<double> residuals = stackalloc double[src.Length];
      var solved = AlignmentSolver.Solve(src, tgt, TransformModel.Rigid, residuals, out var rmse);

      Assert.That(rmse, Is.LessThan(1e-9));
      Assert.That(double.Hypot(solved.A, solved.C), Is.EqualTo(1.0).Within(1e-12));
      Assert.That(solved.Tx, Is.EqualTo(expected.Tx).Within(1e-9));
      Assert.That(solved.Ty, Is.EqualTo(expected.Ty).Within(1e-9));
   }

   [Test]
   public void Solve_Helmert_RecoversScaleRotationAndTranslation()
   {
      Span<Point2D> src = [new(0, 0), new(100, 0), new(100, 100), new(0, 100)];
      Span<Point2D> tgt = [new(720000.000, 6175000.000), new(720087.036, 6175050.250), new(720036.786, 6175137.286), new(719949.750, 6175087.036)];

      Span<double> residuals = stackalloc double[src.Length];
      var solved = AlignmentSolver.Solve(src, tgt, TransformModel.Helmert, residuals, out var rmse);

      var scale = double.Hypot(solved.A, solved.C);
      var rotationDeg = Math.Atan2(solved.C, solved.A) * (180.0 / Math.PI);

      Assert.That(rmse, Is.LessThan(1e-3));
      Assert.That(scale, Is.EqualTo(1.005).Within(1e-4));
      Assert.That(rotationDeg, Is.EqualTo(30.0).Within(1e-3));
   }

   [Test]
   public void Solve_Helmert_IsolatesOutlierInResiduals()
   {
      Span<Point2D> src = [new(0, 0), new(100, 0), new(100, 100), new(0, 100), new(50, 50)];
      Span<Point2D> tgt =
      [
         new(720000.000, 6175000.000), new(720087.036, 6175050.250), new(720036.786, 6175137.286), new(719949.750, 6175087.036),
         new(720019.893, 6175068.643),
      ];

      Span<double> residuals = stackalloc double[src.Length];
      AlignmentSolver.Solve(src, tgt, TransformModel.Helmert, residuals, out var rmse);

      Assert.That(rmse, Is.GreaterThan(0.5));
      Assert.That(residuals[4], Is.GreaterThan(1.0));
      for (var i = 0; i < 4; i++)
         Assert.That(residuals[4], Is.GreaterThan(residuals[i]));
   }

   [Test]
   public void Solve_Affine_RecoversIndependentScaleAndShear()
   {
      var expected = new Transform2D(1.25, 0.15, 1000.0, -0.05, 0.85, 2000.0);

      Span<Point2D> src = [new(0, 0), new(50, 10), new(10, 80), new(70, 90)];
      Span<Point2D> tgt = stackalloc Point2D[src.Length];
      for (var i = 0; i < src.Length; i++)
         tgt[i] = expected.Apply(src[i]);

      Span<double> residuals = stackalloc double[src.Length];
      var solved = AlignmentSolver.Solve(src, tgt, TransformModel.Affine, residuals, out var rmse);

      Assert.That(rmse, Is.LessThan(1e-9));
      Assert.That(solved.A, Is.EqualTo(expected.A).Within(1e-9));
      Assert.That(solved.B, Is.EqualTo(expected.B).Within(1e-9));
      Assert.That(solved.C, Is.EqualTo(expected.C).Within(1e-9));
      Assert.That(solved.D, Is.EqualTo(expected.D).Within(1e-9));
   }

   [Test]
   public void Solve_Affine_ThrowsOnCollinearPoints()
   {
      Point2D[] src = [new(0, 0), new(10, 10), new(20, 20)];
      Point2D[] tgt = [new(0, 0), new(10, 10), new(20, 20)];
      var residuals = new double[3];

      Assert.Throws<InvalidOperationException>(() =>
                                                  AlignmentSolver.Solve(src, tgt, TransformModel.Affine, residuals, out _));
   }

   [Test]
   public void ApplyInPlace_TransformsAllPoints()
   {
      var transform = new Transform2D(2.0, 0.0, 10.0, 0.0, 2.0, -5.0);
      Span<Point2D> pts = [new(1, 2), new(3, 4)];

      transform.ApplyInPlace(pts);

      Assert.That(pts[0], Is.EqualTo(new Point2D(12.0, -1.0)));
      Assert.That(pts[1], Is.EqualTo(new Point2D(16.0, 3.0)));
   }
}