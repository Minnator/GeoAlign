#region

using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class FinalizationTests
{
   private static string DataDir => Path.Combine(AppContext.BaseDirectory, "proj_data");

   [TestCase("EPSG:4326", "°", true, 0.017453292519943295)]
   [TestCase("EPSG:25832", "m", false, 1d)]
   [TestCase("EPSG:3857", "m", false, 1d)]
   [TestCase("EPSG:2263", "US survey ft", false, 0.30480060960121924)]
   public void CrsUnits_ReadActualAxisUnits(string crs, string symbol, bool angular, double factor)
   {
      var unit = CrsMetadata.GetCoordinateUnit(crs, DataDir);
      Assert.That(unit.HasValue, Is.True);
      Assert.That(unit!.Value.Symbol, Is.EqualTo(symbol));
      Assert.That(unit.Value.IsAngular, Is.EqualTo(angular));
      Assert.That(unit.Value.SiFactor, Is.EqualTo(factor).Within(1e-14));
   }

   [Test]
   public void CrsUnits_UnknownIsNotAssumedToBeMetres()
   {
      Assert.That(CrsMetadata.GetCoordinateUnit(null), Is.Null);
      Assert.That(CrsMetadata.GetCoordinateUnit("None"), Is.Null);
   }

   [TestCase("EPSG:4979")]
   [TestCase("EPSG:4807")]
   public void CrsUnits_RejectUnsupportedDimensionOrAngularUnits(string crs)
   {
      Assert.Throws<NotSupportedException>(() => CrsMetadata.GetCoordinateUnit(crs, DataDir));
   }

   [TestCase(181, 49)]
   [TestCase(9, 91)]
   [TestCase(720000, 6175000)]
   public void Pipeline_RejectsImplausibleGeographicInput(double x, double y)
   {
      using var pipeline = new TransformationPipeline(TransformationMode.ReprojectionOnly, "EPSG:4326", "EPSG:25832", DataDir);
      var points = new Point2D[] { new(x, y) };
      Assert.Throws<InvalidDataException>(() => pipeline.ApplyInPlace(points));
   }

   [Test]
   public void Combined_RejectsProjectedReferenceNumbersInGeographicTarget()
   {
      using var pipeline = new TransformationPipeline(TransformationMode.Combined, "EPSG:25832", "EPSG:4326", DataDir);
      Point2D[] source = [new(500000, 5427455), new(500100, 5427455)];
      Point2D[] target = [new(720000, 6175000), new(720100, 6175000)];
      Assert.Throws<InvalidDataException>(() => pipeline.Fit(source, target, TransformModel.Helmert, new double[2], out _));
   }

   [Test]
   public void Alignment_ValidatesFinalCoordinatesInKnownGeographicFrame()
   {
      using var pipeline = new TransformationPipeline(TransformationMode.AlignmentOnly,
                                                      "EPSG:4326",
                                                      "EPSG:4326",
                                                      DataDir,
                                                      new Transform2D(1, 0, 0, 0, 1, 10));
      Point2D[] points = [new(9, 85)];
      Assert.Throws<InvalidDataException>(() => pipeline.ApplyInPlace(points));
   }

   [Test]
   public void Result_CarriesRealOutputUnit()
   {
      using var pipeline = new TransformationPipeline(TransformationMode.AlignmentOnly,
                                                      "EPSG:25832",
                                                      "EPSG:25832",
                                                      DataDir,
                                                      new Transform2D(1, 0, 0, 0, 1, 0));
      var result = TransformationResult.Create(pipeline,
                                               [new("A", new(500000, 5400000))],
                                               new Dictionary<int, ControlPointMatch>(),
                                               "None",
                                               "None",
                                               "EPSG:25832",
                                               "EPSG:25832",
                                               TransformModel.Rigid,
                                               new Transform2D(1, 0, 0, 0, 1, 0),
                                               0);
      Assert.That(result.OutputUnit?.Symbol, Is.EqualTo("m"));
      Assert.That(result.InputUnit?.Symbol, Is.EqualTo("m"));
   }

   [TestCase(TransformModel.Rigid)]
   [TestCase(TransformModel.Helmert)]
   [TestCase(TransformModel.Affine)]
   public void Solver_AcceptsSmallButWellConditionedCoordinates(TransformModel model)
   {
      Point2D[] source = [new(0, 0), new(1e-8, 0), new(0, 1e-8), new(1e-8, 1e-8)];
      var expected = new Transform2D(0, -1, 3e-8, 1, 0, -2e-8);
      var target = source.Select(expected.Apply).ToArray();
      var solved = AlignmentSolver.Solve(source, target, model, new double[source.Length], out var rmse);
      Assert.That(rmse, Is.LessThan(1e-20));
      Assert.That(solved.C, Is.EqualTo(1).Within(1e-10));
   }

   [TestCase(TransformModel.Rigid)]
   [TestCase(TransformModel.Helmert)]
   [TestCase(TransformModel.Affine)]
   public void Solver_RejectsCoincidentTargetPoints(TransformModel model)
   {
      Point2D[] source = [new(0, 0), new(10, 0), new(0, 10)];
      Point2D[] target = [new(1, 1), new(1, 1), new(1, 1)];
      Assert.Throws<InvalidOperationException>(() => AlignmentSolver.Solve(source, target, model, new double[3], out _));
   }

   [Test]
   public void Solver_RejectsAlmostCollinearSourceForAffine()
   {
      Point2D[] points = [new(0, 0), new(1, 1e-10), new(2, 2e-10 + 1e-12)];
      Assert.Throws<InvalidOperationException>(() => AlignmentSolver.Solve(points, points, TransformModel.Affine, new double[3], out _));
   }

   [Test]
   public void Solver_RejectsSingularAffineOutput()
   {
      Point2D[] source = [new(0, 0), new(10, 0), new(0, 10)];
      Point2D[] target = [new(1, 1), new(11, 1), new(1, 1)];
      Assert.Throws<InvalidOperationException>(() => AlignmentSolver.Solve(source, target, TransformModel.Affine, new double[3], out _));
   }

   [Test]
   public void Solver_RejectsNonFiniteInput()
   {
      Point2D[] source = [new(0, 0), new(double.NaN, 10)];
      Assert.Throws<InvalidOperationException>(() => AlignmentSolver.Solve(source, source, TransformModel.Rigid, new double[2], out _));
   }

   [Test]
   public void Solver_HandlesLargeOffsetsWithSmallLocalVariations()
   {
      Point2D[] source = [new(500000, 6000000), new(500000.01, 6000000), new(500000, 6000000.01)];
      var target = source.Select(p => new Point2D(p.X + 10, p.Y - 20)).ToArray();
      AlignmentSolver.Solve(source, target, TransformModel.Helmert, new double[3], out var rmse);
      Assert.That(rmse, Is.LessThan(1e-8));
   }

   [Test]
   public void MatrixDecomposition_RecoversRotationScaleShearAndReflection()
   {
      var angle = Math.PI / 6;
      var c = Math.Cos(angle);
      var s = Math.Sin(angle);
      var matrix = new Transform2D(c * 2, c * .4 + s * 3, 10, s * 2, s * .4 - c * 3, -20);
      var p = TransformationParameters.FromMatrix(matrix);
      Assert.That(p.RotationDegrees, Is.EqualTo(30).Within(1e-10));
      Assert.That(p.ScaleX, Is.EqualTo(2).Within(1e-10));
      Assert.That(p.ScaleY, Is.EqualTo(-3).Within(1e-10));
      Assert.That(p.Shear, Is.EqualTo(.4).Within(1e-10));
      Assert.That(p.TranslationX, Is.EqualTo(10));
      Assert.That(p.TranslationY, Is.EqualTo(-20));
   }

   [Test]
   public void Matching_RejectsAmbiguousCaseInsensitiveIdButNotUnmatchedDuplicates()
   {
      NamedPoint[] source = [new("A", new(0, 0)), new("a", new(1, 1)), new("B", new(2, 2))];
      Assert.That(ControlPointMatching.FindAmbiguousId(source, [new("A", new(0, 0))]), Is.EqualTo("A"));
      Assert.That(ControlPointMatching.FindAmbiguousId(source, [new("B", new(0, 0))]), Is.Null);
      Assert.That(ControlPointMatching.FindAmbiguousId([new("A", new(0, 0))], source), Is.EqualTo("A"));
   }

   [Test]
   public void ProjTransform_DisposalIsIdempotentAndUseAfterDisposeFails()
   {
      using var transform = ProjTransform.Create("EPSG:4326", "EPSG:25832", DataDir);
      transform.Dispose();
      transform.Dispose();
      Point2D[] points = [new(9, 49)];
      Assert.Throws<ObjectDisposedException>(() => transform.TransformInPlace(points));
   }

   [TestCase(',')]
   [TestCase(';')]
   public void Csv_RoundTripsQuotedIdsAndPreservesExportPrecision(char delimiter)
   {
      var path = Path.GetTempFileName();
      try
      {
         NamedPoint[] points = [new("Layer, \"quoted\"; name", new(1.123456, 2.123456)), new("#ID", new(3, 4))];
         CsvCoordinateIo.WriteCsv(path, points, delimiter);
         var result = CsvCoordinateIo.ReadCsv(path);
         Assert.That(result, Is.EqualTo(points));
      }
      finally
      {
         File.Delete(path);
      }
   }

   [Test]
   public void Csv_FailedExportPreservesExistingFile()
   {
      var path = Path.GetTempFileName();
      try
      {
         File.WriteAllText(path, "original");
         NamedPoint[] points = [new("invalid\nID", new(1, 2))];
         Assert.Throws<InvalidDataException>(() => CsvCoordinateIo.WriteCsv(path, points));
         Assert.That(File.ReadAllText(path), Is.EqualTo("original"));
      }
      finally
      {
         File.Delete(path);
      }
   }
}