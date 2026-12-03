#region

using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class TransformationPipelineTests
{
   private static string ProjDataDir => Path.Combine(AppContext.BaseDirectory, "proj_data");

   [Test]
   public void ReprojectionOnly_TransformsWithoutControlPoints()
   {
      using var pipeline = new TransformationPipeline(TransformationMode.ReprojectionOnly,
                                                      "EPSG:4326",
                                                      "EPSG:25832",
                                                      ProjDataDir);

      Point2D[] points = [new(9, 49)];

      pipeline.ApplyInPlace(points);

      Assert.That(points[0].X,
                  Is.EqualTo(500000.0).Within(0.01));

      Assert.That(points[0].Y,
                  Is.EqualTo(5427455.781077).Within(0.01));
   }

   [Test]
   public void AlignmentOnly_TransformsWithoutCrs()
   {
      Point2D[] source = [new(0, 0), new(100, 0), new(0, 100)];

      Point2D[] target = [new(10, 20), new(110, 20), new(10, 120)];

      var residuals = new double[source.Length];

      using var pipeline = new TransformationPipeline(TransformationMode.AlignmentOnly);

      pipeline.Fit(source,
                   target,
                   TransformModel.Rigid,
                   residuals,
                   out var rmse);

      Point2D[] points = [new(50, 50)];

      pipeline.ApplyInPlace(points);

      Assert.That(rmse, Is.EqualTo(0).Within(0.0001));

      Assert.That(points[0].X,
                  Is.EqualTo(60).Within(0.0001));

      Assert.That(points[0].Y,
                  Is.EqualTo(70).Within(0.0001));
   }

   [Test]
   public void Combined_ReprojectsBeforeAlignment()
   {
      Point2D[] source = [new(9, 49), new(9.01, 49), new(9, 49.01)];

      var target = source.ToArray();

      using (var proj = ProjTransform.Create("EPSG:4326", "EPSG:25832", ProjDataDir))
         proj.TransformInPlace(target);

      for (var i = 0; i < target.Length; i++)
         target[i] = new(target[i].X + 10,
                         target[i].Y + 20);

      var residuals = new double[source.Length];

      using var pipeline = new TransformationPipeline(TransformationMode.Combined,
                                                      "EPSG:4326",
                                                      "EPSG:25832",
                                                      ProjDataDir);

      var alignment = pipeline.Fit(source,
                                   target,
                                   TransformModel.Rigid,
                                   residuals,
                                   out var rmse);

      using var exportPipeline = new TransformationPipeline(TransformationMode.Combined,
                                                            "EPSG:4326",
                                                            "EPSG:25832",
                                                            ProjDataDir,
                                                            alignment);

      Point2D[] points = [new(9, 49)];

      exportPipeline.ApplyInPlace(points);

      Assert.That(rmse, Is.EqualTo(0).Within(0.0001));

      Assert.That(points[0].X,
                  Is.EqualTo(500010.0).Within(0.01));

      Assert.That(points[0].Y,
                  Is.EqualTo(5427475.781077).Within(0.01));

      Assert.That(source[0].X, Is.EqualTo(9));
      Assert.That(source[0].Y, Is.EqualTo(49));
   }

   [Test]
   public void ReprojectionOnly_RejectsMissingCrs()
   {
      Assert.Throws<ArgumentException>(() =>
      {
         using var pipeline = new TransformationPipeline(TransformationMode.ReprojectionOnly);
      });
   }

   [Test]
   public void AlignmentOnly_RejectsApplicationBeforeFit()
   {
      using var pipeline = new TransformationPipeline(TransformationMode.AlignmentOnly);

      Point2D[] points = [new(10, 20)];

      Assert.Throws<InvalidOperationException>(() => pipeline.ApplyInPlace(points));
   }
}