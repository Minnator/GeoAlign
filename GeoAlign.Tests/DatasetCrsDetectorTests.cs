#region

using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class DatasetCrsDetectorTests
{
   private static string DataDir => Path.Combine(AppContext.BaseDirectory, "proj_data");

   [TestCase("EPSG:25832")]
   [TestCase("EPSG:32633")]
   public void Shapefile_IdentifiesEsriWkt(string crs)
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-crs-");
      try
      {
         var path = Path.Combine(dir.FullName, "points.shp");
         File.WriteAllBytes(path, []);
         File.WriteAllText(Path.ChangeExtension(path, ".prj"), CrsMetadata.GetEsriWkt(crs, DataDir));
         Assert.That(DatasetCrsDetector.Detect(path, DataDir), Is.EqualTo(crs));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void Shapefile_MissingOrInvalidDefinitionRemainsUnknown()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-crs-");
      try
      {
         var path = Path.Combine(dir.FullName, "points.shp");
         File.WriteAllBytes(path, []);
         Assert.That(DatasetCrsDetector.Detect(path, DataDir), Is.Null);
         File.WriteAllText(Path.ChangeExtension(path, ".prj"), "not a CRS definition");
         Assert.That(DatasetCrsDetector.Detect(path, DataDir), Is.Null);
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [TestCase(".geojson", "EPSG:4326")]
   [TestCase(".gpx", "EPSG:4326")]
   [TestCase(".kml", "EPSG:4326")]
   [TestCase(".csv", null)]
   public void FormatBasedDetection(string extension, string? expected)
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-crs-");
      try
      {
         // Format-based detection is invoked after successful parsing by the UI.
         var path = Path.Combine(dir.FullName, "points" + extension);
         File.WriteAllText(path, string.Empty);
         Assert.That(DatasetCrsDetector.Detect(path, DataDir), Is.EqualTo(expected));
      }
      finally
      {
         dir.Delete(true);
      }
   }
}

public sealed unsafe partial class GeoPackageCrsTests
{
   [Test]
   public void Detection_ReadsDefinitionNotLocalSrsId()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-crs-");
      try
      {
         var path = Path.Combine(dir.FullName, "points.gpkg");
         CreateFixture(path, true);
         // A GeoPackage SRS ID can be local rather than an EPSG code.
         Execute(path,
                 "UPDATE gpkg_spatial_ref_sys SET srs_id=98765 WHERE srs_id=4326; UPDATE gpkg_geometry_columns SET srs_id=98765; UPDATE gpkg_contents SET srs_id=98765;");
         Assert.That(DatasetCrsDetector.Detect(path, ProjDataDir), Is.EqualTo("EPSG:4326"));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void Detection_RejectsMixedSrsFeatureLayers()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-crs-");
      try
      {
         var path = Path.Combine(dir.FullName, "points.gpkg");
         CreateFixture(path, true);
         Execute(path,
                 "INSERT INTO gpkg_contents(table_name,data_type,srs_id) VALUES('other','features',-1); INSERT INTO gpkg_geometry_columns VALUES('other','geom','POINT',-1,0,0);");
         Assert.Throws<NotSupportedException>(() => DatasetCrsDetector.Detect(path, ProjDataDir));
      }
      finally
      {
         dir.Delete(true);
      }
   }
}