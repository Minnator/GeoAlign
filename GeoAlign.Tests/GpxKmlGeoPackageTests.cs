#region

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed unsafe partial class GpxKmlGeoPackageTests
{
   [Test]
   public void Gpx_ReadsAndTransformsWaypoints()
   {
      var inputPath = Path.GetTempFileName();
      var outputPath = Path.GetTempFileName();
      try
      {
         File.WriteAllText(inputPath,
                           """
                           <?xml version="1.0" encoding="UTF-8"?>
                           <gpx version="1.1">
                             <wpt lat="55.0" lon="12.0">
                               <ele>10.5</ele>
                               <name>GCP_01</name>
                             </wpt>
                           </gpx>
                           """);

         var pts = GpxKmlIo.ReadGpxPoints(inputPath);
         Assert.That(pts, Has.Count.EqualTo(1));
         Assert.That(pts[0].Id, Is.EqualTo("GCP_01"));
         Assert.That(pts[0].Coordinates, Is.EqualTo(new Point2D(12.0, 55.0)));

         var shift = new Transform2D(1, 0, 1.5, 0, 1, -0.5);
         GpxKmlIo.TransformGpxFile(inputPath, outputPath, shift.ApplyInPlace);

         var transformed = GpxKmlIo.ReadGpxPoints(outputPath);
         Assert.That(transformed[0].Coordinates.X, Is.EqualTo(13.5).Within(1e-6));
         Assert.That(transformed[0].Coordinates.Y, Is.EqualTo(54.5).Within(1e-6));
      }
      finally
      {
         File.Delete(inputPath);
         File.Delete(outputPath);
      }
   }

   [Test]
   public void Kml_ReadsAndTransformsCoordinatesPreservingAltitude()
   {
      var inputPath = Path.GetTempFileName();
      var outputPath = Path.GetTempFileName();
      try
      {
         File.WriteAllText(inputPath,
                           """
                           <?xml version="1.0" encoding="UTF-8"?>
                           <kml xmlns="http://www.opengis.net/kml/2.2">
                             <Document>
                               <Placemark>
                                 <name>SurveyLine</name>
                                 <LineString>
                                   <coordinates>10.0,50.0,42.5 20.0,60.0,45.0</coordinates>
                                 </LineString>
                               </Placemark>
                             </Document>
                           </kml>
                           """);

         var pts = GpxKmlIo.ReadKmlPoints(inputPath);
         Assert.That(pts, Has.Count.EqualTo(1));
         Assert.That(pts[0].Id, Is.EqualTo("SurveyLine"));
         Assert.That(pts[0].Coordinates, Is.EqualTo(new Point2D(10.0, 50.0)));

         var shift = new Transform2D(1, 0, 10.0, 0, 1, 5.0);
         GpxKmlIo.TransformKmlFile(inputPath, outputPath, shift.ApplyInPlace);

         var xml = File.ReadAllText(outputPath);
         Assert.That(xml, Does.Contain("20.00000000,55.00000000,42.5"));
         Assert.That(xml, Does.Contain("30.00000000,65.00000000,45.0"));
      }
      finally
      {
         File.Delete(inputPath);
         File.Delete(outputPath);
      }
   }

   [Test]
   public void GeoPackage_ReadsAndTransformsPointWkb()
   {
      var inputPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.gpkg");
      var outputPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.gpkg");
      try
      {
         CreateTestGeoPackage(inputPath, 100.0, 200.0);

         var pts = GeoPackageIo.ReadPointFeatures(inputPath);
         Assert.That(pts, Has.Count.EqualTo(1));
         Assert.That(pts[0].Coordinates, Is.EqualTo(new Point2D(100.0, 200.0)));

         var shift = new Transform2D(2, 0, 50.0, 0, 2, -10.0);
         GeoPackageIo.TransformFile(inputPath, outputPath, shift.ApplyInPlace);

         var transformed = GeoPackageIo.ReadPointFeatures(outputPath);
         Assert.That(transformed, Has.Count.EqualTo(1));
         Assert.That(transformed[0].Coordinates.X, Is.EqualTo(250.0).Within(1e-9));
         Assert.That(transformed[0].Coordinates.Y, Is.EqualTo(390.0).Within(1e-9));
      }
      finally
      {
         if (File.Exists(inputPath))
            File.Delete(inputPath);
         if (File.Exists(outputPath))
            File.Delete(outputPath);
      }
   }

   [Test]
   public void NativeLibraries_ProjThenSqlite()
   {
      VerifyProjTransformation();
      VerifySqliteGeoPackage();
   }

   [Test]
   public void NativeLibraries_SqliteThenProj()
   {
      VerifySqliteGeoPackage();
      VerifyProjTransformation();
   }

   private static void VerifyProjTransformation()
   {
      var dataDir = Path.Combine(AppContext.BaseDirectory, "proj_data");

      using var transform = ProjTransform.Create("EPSG:4326", "EPSG:25832", dataDir);

      var points = new Point2D[] { new(9.0, 49.0) };

      var count = transform.TransformInPlace(points);

      Assert.That(count, Is.EqualTo((nuint)1));
      Assert.That(points[0].X,
                  Is.EqualTo(500000.0).Within(0.01));
      Assert.That(points[0].Y,
                  Is.EqualTo(5427455.781077).Within(0.01));
   }

   private static void VerifySqliteGeoPackage()
   {
      var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.gpkg");

      try
      {
         CreateTestGeoPackage(path, 100.0, 200.0);

         var points = GeoPackageIo.ReadPointFeatures(path);

         Assert.That(points, Has.Count.EqualTo(1));
         Assert.That(points[0].Coordinates.X,
                     Is.EqualTo(100.0).Within(1e-9));
         Assert.That(points[0].Coordinates.Y,
                     Is.EqualTo(200.0).Within(1e-9));
      }
      finally
      {
         File.Delete(path);
      }
   }

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_open", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteOpen(string filename, out void* db);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_close")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteClose(void* db);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_exec", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteExec(void* db, string sql, void* cb, void* arg, void** errMsg);

   private static void CreateTestGeoPackage(string path, double x, double y)
   {
      // 8-byte GPKG header + 21-byte WKB Point
      Span<byte> blob = stackalloc byte[29];
      blob[0] = (byte)'G';
      blob[1] = (byte)'P';
      blob[2] = 0;
      blob[3] = 1;

      // Undefined Cartesian CRS: these synthetic coordinates are not WGS84.
      BinaryPrimitives.WriteInt32LittleEndian(blob[4..8], -1);

      blob[8] = 1;

      BinaryPrimitives.WriteUInt32LittleEndian(blob[9..13], 1);
      BinaryPrimitives.WriteDoubleLittleEndian(blob[13..21], x);
      BinaryPrimitives.WriteDoubleLittleEndian(blob[21..29], y);

      var hex = Convert.ToHexString(blob);
      var openResult = SqliteOpen(path, out var db);
      var closeResult = 0;

      try
      {
         Assert.That(openResult,
                     Is.EqualTo(0),
                     "Failed to open SQLite test database.");

         ExecuteSqlChecked(db,
                           """
                           CREATE TABLE gpkg_spatial_ref_sys (
                               srs_id INTEGER PRIMARY KEY,
                               definition TEXT NOT NULL
                           );

                           INSERT INTO gpkg_spatial_ref_sys VALUES (-1, 'undefined');

                           CREATE TABLE gpkg_contents (
                               table_name TEXT PRIMARY KEY,
                               data_type TEXT,
                               srs_id INTEGER,
                               min_x REAL,
                               min_y REAL,
                               max_x REAL,
                               max_y REAL,
                               last_change TEXT
                           );

                           INSERT INTO gpkg_contents (table_name, data_type, srs_id)
                           VALUES ('points', 'features', -1);

                           CREATE TABLE gpkg_geometry_columns (
                               table_name TEXT,
                               column_name TEXT,
                               srs_id INTEGER
                           );

                           INSERT INTO gpkg_geometry_columns VALUES ('points', 'geom', -1);
                           """);

         ExecuteSqlChecked(db,
                           "CREATE TABLE points (geom BLOB);");

         ExecuteSqlChecked(db,
                           $"INSERT INTO points VALUES (X'{hex}');");
      }
      finally
      {
         if (db != null)
            closeResult = SqliteClose(db);
      }

      Assert.That(closeResult,
                  Is.EqualTo(0),
                  "Failed to close SQLite test database.");
   }

   private static void ExecuteSqlChecked(void* db, string sql)
   {
      var result = SqliteExec(db, sql, null, null, null);

      Assert.That(result,
                  Is.EqualTo(0),
                  $"SQLite statement failed: {sql}");
   }
}