#region

using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class RasterGeometryTests
{
   private static RasterInfo Source => new("source.tif", 200, 200, null, null, null, 3, false, "Byte", false, false, true);
   private static RasterInfo Reference => new("reference.tif",
                                              400,
                                              400,
                                              "WKT",
                                              "EPSG:32632",
                                              [500000, 2, .25, 5500000, -.5, -2],
                                              1,
                                              false,
                                              "Byte",
                                              false,
                                              false,
                                              false);
   private static RasterControlPoint[] Points => new Point2D[]
                                                 {
                                                    new(10, 10), new(180, 10), new(10, 180), new(180, 180), new(95, 95), new(70, 40), new(140, 90),
                                                    new(40, 140),
                                                 }
                                                .Select(p => new RasterControlPoint(p, new(p.X + 15, p.Y + 20)))
                                                .ToArray();

   [Test]
   public void FullGeoTransformIncludesRotationAndNegativeY()
   {
      var p = Reference.ToMap(new(10.5, 20.5));
      Assert.That(p.X, Is.EqualTo(500026.125).Within(1e-8));
      Assert.That(p.Y, Is.EqualTo(5499953.75).Within(1e-8));
   }

   [Test]
   public void UnreferencedScanDoesNotInventCrs()
   {
      Assert.That(Source.IsGeoreferenced, Is.False);
      Assert.Throws<InvalidOperationException>(() => Source.ToMap(new(0, 0)));
   }

   [Test]
   public void BoundsAreHalfOpenAndFinite()
   {
      Assert.That(Source.Contains(new(0, 0)), Is.True);
      Assert.That(Source.Contains(new(199.99, 199.99)), Is.True);
      Assert.That(Source.Contains(new(200, 20)), Is.False);
      Assert.That(Source.Contains(new(double.NaN, 20)), Is.False);
   }

   [TestCase(RasterModel.Affine, 5)]
   [TestCase(RasterModel.Polynomial2, 7)]
   public void AcceptsWellDistributedPoints(RasterModel model, int count)
      => Assert.DoesNotThrow(() => RasterGeoreferencing.ValidateControlPoints(Source, Reference, Points.Take(count).ToArray(), model));

   [TestCase(RasterModel.Affine, 4)]
   [TestCase(RasterModel.Polynomial2, 6)]
   public void RejectsInsufficientPoints(RasterModel model, int count)
      => Assert.Throws<InvalidDataException>(() => RasterGeoreferencing.ValidateControlPoints(Source, Reference, Points.Take(count).ToArray(), model));

   [Test]
   public void RejectsDuplicateSourceOrDestination()
   {
      var points = Points;
      points[1] = points[1] with { SourcePixel = points[0].SourcePixel };
      Assert.Throws<InvalidDataException>(() => RasterGeoreferencing.ValidateControlPoints(Source, Reference, points, RasterModel.Affine));
      points = Points;
      points[1] = points[1] with { ReferencePixel = points[0].ReferencePixel };
      Assert.Throws<InvalidDataException>(() => RasterGeoreferencing.ValidateControlPoints(Source, Reference, points, RasterModel.Affine));
   }

   [Test]
   public void RejectsCollinearAndOutOfBoundsPoints()
   {
      var points = Enumerable.Range(1, 7).Select(i => new RasterControlPoint(new(i * 10, i * 10), new(i * 20, i * 20))).ToArray();
      Assert.Throws<InvalidDataException>(() => RasterGeoreferencing.ValidateControlPoints(Source, Reference, points, RasterModel.Affine));
      points = Points;
      points[0] = points[0] with { SourcePixel = new(-1, 5) };
      Assert.Throws<InvalidDataException>(() => RasterGeoreferencing.ValidateControlPoints(Source, Reference, points, RasterModel.Affine));
   }

   [Test]
   public void RejectsQuadraticRankDeficiency()
   {
      // Two horizontal lines cannot determine a general second-order polynomial.
      var points = Enumerable.Range(0, 8)
                             .Select(i => new RasterControlPoint(new(10 + i % 4 * 40, 20 + i / 4 * 100), new(20 + i % 4 * 40, 30 + i / 4 * 100)))
                             .ToArray();
      Assert.Throws<InvalidDataException>(() => RasterGeoreferencing.ValidateControlPoints(Source, Reference, points, RasterModel.Polynomial2));
   }

   [Test]
   public void RejectsReferenceWithoutSpatialTransform()
   {
      Assert.Throws<InvalidDataException>(() => RasterGeoreferencing.ValidateControlPoints(Source, Source, Points, RasterModel.Affine));
      Assert.That((Reference with { GeoTransform = [0, 1, 1, 0, 1, 1] }).IsGeoreferenced, Is.False);
   }

   [Test]
   public void ReadsExternalArcGisColorTable()
   {
      var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      try
      {
         var path = Path.Combine(dir, "map.tif");
         File.WriteAllText(path + ".clr", "0 255 255 255\n4 12 23 34\n");
         var palette = RasterGeoreferencing.ReadExternalPalette(path)!;
         Assert.That(palette.Length, Is.EqualTo(256));
         Assert.That(palette[4], Is.EqualTo(((byte)12, (byte)23, (byte)34)));
         File.WriteAllText(path + ".clr", "256 0 0 0");
         Assert.Throws<InvalidDataException>(() => RasterGeoreferencing.ReadExternalPalette(path));
      }
      finally
      {
         Directory.Delete(dir, true);
      }
   }
}