#region

using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class TransformationResultTests
{
   [Test]
   public void AlignmentSnapshot_IncludesUnmatchedAndExcludedPoints()
   {
      using var pipeline = new TransformationPipeline(TransformationMode.AlignmentOnly);
      var source = new NamedPoint[] { new("A", new(0, 0)), new("B", new(10, 0)), new("C", new(0, 10)), new("D", new(4, 5)) };
      var refs = new Dictionary<int, ControlPointMatch>
      {
         [0] = new(new(2, 3), true),
         [1] = new(new(12, 3), true),
         [2] = new(new(3, 15), false),
      };
      var residuals = new double[2];
      var fitted = pipeline.Fit(new Point2D[] { new(0, 0), new(10, 0) },
                                new Point2D[] { new(2, 3), new(12, 3) },
                                TransformModel.Rigid,
                                residuals,
                                out var rmse);
      var result = TransformationResult.Create(pipeline,
                                               source,
                                               refs,
                                               "None",
                                               "None",
                                               null,
                                               "EPSG:25832",
                                               TransformModel.Rigid,
                                               fitted,
                                               rmse);
      Assert.That(result.Points, Has.Count.EqualTo(4));
      Assert.That(result.UsedControlPoints, Is.EqualTo(2));
      Assert.That(result.Rmse, Is.EqualTo(0).Within(1e-10));
      Assert.That(result.OutputCrs, Is.EqualTo("EPSG:25832"));
      Assert.That(result.Points[2].UsedForAlignment, Is.False);
      Assert.That(result.Points[2].ErrorX, Is.EqualTo(1).Within(1e-10));
      Assert.That(result.Points[2].ErrorY, Is.EqualTo(2).Within(1e-10));
      Assert.That(result.Points[2].Residual, Is.EqualTo(Math.Sqrt(5)).Within(1e-10));
      Assert.That(result.Points[3].Reference, Is.Null);
      Assert.That(result.ToNamedPoints()[3].Coordinates, Is.EqualTo(new Point2D(6, 8)));
      Assert.That(source[3].Coordinates, Is.EqualTo(new Point2D(4, 5)));
   }

   [Test]
   public void ReprojectionSnapshot_IgnoresReferenceMatches()
   {
      var dataDir = Path.Combine(AppContext.BaseDirectory, "proj_data");
      using var pipeline = new TransformationPipeline(TransformationMode.ReprojectionOnly,
                                                      "EPSG:4326",
                                                      "EPSG:25832",
                                                      dataDir);
      var source = new NamedPoint[] { new("A", new(9, 49)) };
      var result = TransformationResult.Create(pipeline,
                                               source,
                                               new Dictionary<int, ControlPointMatch> { [0] = new(new(0, 0), true) },
                                               "EPSG:4326",
                                               "EPSG:25832",
                                               "EPSG:4326",
                                               null,
                                               null,
                                               null,
                                               null);
      Assert.That(result.Rmse, Is.Null);
      Assert.That(result.UsedControlPoints, Is.Zero);
      Assert.That(result.Points[0].Reference, Is.Null);
      Assert.That(result.Points[0].Original, Is.EqualTo(new Point2D(9, 49)));
      Assert.That(result.Points[0].Transformed.X, Is.EqualTo(500000).Within(0.01));
      Assert.That(result.Points[0].Transformed.Y, Is.EqualTo(5427455.781077).Within(0.01));
      Assert.That(result.InputCrs, Is.EqualTo("EPSG:4326"));
      Assert.That(result.OutputCrs, Is.EqualTo("EPSG:25832"));
   }

   [Test]
   public void CombinedSnapshot_StoresFinalCoordinatesAndTargetResiduals()
   {
      var dataDir = Path.Combine(AppContext.BaseDirectory, "proj_data");
      var source = new NamedPoint[] { new("A", new(9, 49)), new("B", new(9.01, 49)), new("C", new(9.005, 49.005)) };
      var original = source.Select(p => p.Coordinates).ToArray();
      var projected = original.ToArray();
      using var projection = ProjTransform.Create("EPSG:4326", "EPSG:25832", dataDir);
      projection.TransformInPlace(projected);
      var target = projected.Select(p => new Point2D(p.X + 20, p.Y - 30)).ToArray();
      using var pipeline = new TransformationPipeline(TransformationMode.Combined,
                                                      "EPSG:4326",
                                                      "EPSG:25832",
                                                      dataDir);
      var residuals = new double[2];
      var alignment = pipeline.Fit(original.AsSpan(0, 2),
                                   target.AsSpan(0, 2),
                                   TransformModel.Rigid,
                                   residuals,
                                   out var rmse);
      var result = TransformationResult.Create(pipeline,
                                               source,
                                               new Dictionary<int, ControlPointMatch> { [0] = new(target[0], true), [1] = new(target[1], true) },
                                               "EPSG:4326",
                                               "EPSG:25832",
                                               null,
                                               null,
                                               TransformModel.Rigid,
                                               alignment,
                                               rmse);
      Assert.That(result.Rmse, Is.EqualTo(0).Within(1e-6));
      Assert.That(result.Points[0].Residual, Is.EqualTo(0).Within(1e-6));
      Assert.That(result.Points[2].Transformed.X, Is.EqualTo(target[2].X).Within(1e-6));
      Assert.That(result.Points[2].Transformed.Y, Is.EqualTo(target[2].Y).Within(1e-6));
      Assert.That(result.ToNamedPoints()[2].Coordinates, Is.EqualTo(result.Points[2].Transformed));
   }
}