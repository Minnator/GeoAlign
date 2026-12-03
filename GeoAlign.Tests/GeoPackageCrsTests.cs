#region

using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed unsafe partial class GeoPackageCrsTests
{
   private static string ProjDataDir => Path.Combine(AppContext.BaseDirectory, "proj_data");

   [TestCase(true)]
   [TestCase(false)]
   public void Reprojection_UpdatesGeometryAndCrsMetadata(bool headerLittleEndian)
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-gpkg-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, headerLittleEndian);
         using var pipeline = new TransformationPipeline(TransformationMode.ReprojectionOnly,
                                                         "EPSG:4326",
                                                         "EPSG:25832",
                                                         ProjDataDir);
         GeoPackageIo.TransformFile(input,
                                    output,
                                    pipeline.ApplyInPlace,
                                    "EPSG:4326",
                                    "EPSG:25832",
                                    ProjDataDir);

         var points = GeoPackageIo.ReadPointFeatures(output);
         Assert.That(points, Has.Count.EqualTo(1));
         Assert.That(points[0].Coordinates.X, Is.EqualTo(500000).Within(0.01));
         Assert.That(points[0].Coordinates.Y, Is.EqualTo(5427455.781077).Within(0.01));
         Assert.That(Scalar(output, "SELECT srs_id FROM gpkg_geometry_columns;"), Is.EqualTo("25832"));
         Assert.That(Scalar(output, "SELECT srs_id FROM gpkg_contents;"), Is.EqualTo("25832"));
         Assert.That(Scalar(output, "SELECT organization FROM gpkg_spatial_ref_sys WHERE srs_id=25832;"), Is.EqualTo("EPSG"));
         Assert.That(CrsMetadata.AreEquivalent(Scalar(output, "SELECT definition FROM gpkg_spatial_ref_sys WHERE srs_id=25832;"), "EPSG:25832", ProjDataDir),
                     Is.True);
         Assert.That(CrsMetadata.AreEquivalent(Scalar(output, "SELECT definition_12_063 FROM gpkg_spatial_ref_sys WHERE srs_id=25832;"),
                                               "EPSG:25832",
                                               ProjDataDir),
                     Is.True);
         var blob = Convert.FromHexString(Scalar(output, "SELECT hex(geom) FROM points;"));
         Assert.That(headerLittleEndian ? BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(4, 4)) : BinaryPrimitives.ReadInt32BigEndian(blob.AsSpan(4, 4)),
                     Is.EqualTo(25832));
         Assert.That(ReadDouble(blob.AsSpan(8, 8), headerLittleEndian), Is.EqualTo(500000).Within(0.01));
         Assert.That(ReadDouble(blob.AsSpan(16, 8), headerLittleEndian), Is.EqualTo(500000).Within(0.01));
         Assert.That(ReadDouble(blob.AsSpan(24, 8), headerLittleEndian), Is.EqualTo(5427455.781077).Within(0.01));
         Assert.That(ReadDouble(blob.AsSpan(32, 8), headerLittleEndian), Is.EqualTo(5427455.781077).Within(0.01));
         Assert.That(double.Parse(Scalar(output, "SELECT min_x FROM gpkg_contents;"), CultureInfo.InvariantCulture), Is.EqualTo(500000).Within(0.01));
         Assert.That(double.Parse(Scalar(output, "SELECT max_y FROM gpkg_contents;"), CultureInfo.InvariantCulture), Is.EqualTo(5427455.781077).Within(0.01));
         Assert.That(Scalar(input, "SELECT srs_id FROM gpkg_contents;"), Is.EqualTo("4326"));
         Assert.That(GeoPackageIo.ReadPointFeatures(input)[0].Coordinates, Is.EqualTo(new Point2D(9, 49)));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void Alignment_PreservesCrsAndUpdatesBounds()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-gpkg-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, true);
         var shift = new Transform2D(1, 0, 1, 0, 1, 2);
         GeoPackageIo.TransformFile(input, output, shift.ApplyInPlace);
         Assert.That(GeoPackageIo.ReadPointFeatures(output)[0].Coordinates, Is.EqualTo(new Point2D(10, 51)));
         Assert.That(Scalar(output, "SELECT srs_id FROM gpkg_geometry_columns;"), Is.EqualTo("4326"));
         Assert.That(Scalar(output, "SELECT srs_id FROM gpkg_contents;"), Is.EqualTo("4326"));
         Assert.That(double.Parse(Scalar(output, "SELECT min_x FROM gpkg_contents;"), CultureInfo.InvariantCulture), Is.EqualTo(10));
         Assert.That(Scalar(output, "SELECT definition FROM gpkg_spatial_ref_sys WHERE srs_id=4326;"),
                     Is.EqualTo(Scalar(input, "SELECT definition FROM gpkg_spatial_ref_sys WHERE srs_id=4326;")));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void Reprojection_RejectsWrongSourceCrsWithoutPublishing()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-gpkg-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, true);
         Assert.Throws<InvalidDataException>(() => GeoPackageIo.TransformFile(input, output, _ => { }, "EPSG:3857", "EPSG:25832", ProjDataDir));
         Assert.That(File.Exists(output), Is.False);
         Assert.That(Directory.GetFiles(dir.FullName), Has.Length.EqualTo(1));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void Export_RejectsFeatureTriggersWithoutPublishing()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-gpkg-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, true);
         Execute(input, "CREATE TRIGGER blocked_update BEFORE UPDATE ON points BEGIN SELECT RAISE(ABORT,'blocked'); END;");
         Assert.Throws<NotSupportedException>(() => GeoPackageIo.TransformFile(input, output, _ => { }));
         Assert.That(File.Exists(output), Is.False);
         Assert.That(Directory.GetFiles(dir.FullName), Has.Length.EqualTo(1));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void Export_RollsBackWhenTransformationFails()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-gpkg-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, true);
         Assert.Throws<InvalidOperationException>(() => GeoPackageIo.TransformFile(input, output, _ => throw new InvalidOperationException("Test failure")));
         Assert.That(File.Exists(output), Is.False);
         Assert.That(Directory.GetFiles(dir.FullName), Has.Length.EqualTo(1));
         Assert.That(GeoPackageIo.ReadPointFeatures(input)[0].Coordinates, Is.EqualTo(new Point2D(9, 49)));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   private static void CreateFixture(string path, bool headerLittleEndian)
   {
      Span<byte> blob = stackalloc byte[61];
      blob.Clear();
      blob[0] = (byte)'G';
      blob[1] = (byte)'P';
      blob[3] = (byte)(headerLittleEndian ? 3 : 2);
      if (headerLittleEndian)
         BinaryPrimitives.WriteInt32LittleEndian(blob[4..8], 4326);
      else
         BinaryPrimitives.WriteInt32BigEndian(blob[4..8], 4326);
      WriteDouble(blob[8..16], 9, headerLittleEndian);
      WriteDouble(blob[16..24], 9, headerLittleEndian);
      WriteDouble(blob[24..32], 49, headerLittleEndian);
      WriteDouble(blob[32..40], 49, headerLittleEndian);
      blob[40] = 1;
      BinaryPrimitives.WriteUInt32LittleEndian(blob[41..45], 1);
      BinaryPrimitives.WriteDoubleLittleEndian(blob[45..53], 9);
      BinaryPrimitives.WriteDoubleLittleEndian(blob[53..61], 49);
      var wkt = CrsMetadata.GetOgcWkt("EPSG:4326", ProjDataDir).Replace("'", "''");
      var wkt2 = CrsMetadata.GetWkt2("EPSG:4326", ProjDataDir).Replace("'", "''");
      Execute(path,
              $"""
               PRAGMA application_id=1196444487;
               PRAGMA user_version=10300;
               CREATE TABLE gpkg_spatial_ref_sys(srs_name TEXT NOT NULL,srs_id INTEGER PRIMARY KEY,organization TEXT NOT NULL,organization_coordsys_id INTEGER NOT NULL,definition TEXT NOT NULL,description TEXT,definition_12_063 TEXT NOT NULL DEFAULT 'undefined');
               INSERT INTO gpkg_spatial_ref_sys VALUES('Undefined Cartesian',-1,'NONE',-1,'undefined',NULL,'undefined'),('Undefined geographic',0,'NONE',0,'undefined',NULL,'undefined'),('WGS 84',4326,'EPSG',4326,'{wkt}',NULL,'{wkt2}');
               CREATE TABLE gpkg_contents(table_name TEXT PRIMARY KEY,data_type TEXT NOT NULL,identifier TEXT UNIQUE,description TEXT DEFAULT '',last_change TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.000Z',min_x REAL,min_y REAL,max_x REAL,max_y REAL,srs_id INTEGER REFERENCES gpkg_spatial_ref_sys(srs_id));
               INSERT INTO gpkg_contents(table_name,data_type,srs_id,min_x,min_y,max_x,max_y) VALUES('points','features',4326,9,49,9,49);
               CREATE TABLE gpkg_geometry_columns(table_name TEXT NOT NULL REFERENCES gpkg_contents(table_name),column_name TEXT NOT NULL,geometry_type_name TEXT NOT NULL,srs_id INTEGER NOT NULL REFERENCES gpkg_spatial_ref_sys(srs_id),z INTEGER NOT NULL,m INTEGER NOT NULL,PRIMARY KEY(table_name,column_name),UNIQUE(table_name));
               INSERT INTO gpkg_geometry_columns VALUES('points','geom','POINT',4326,0,0);
               CREATE TABLE points(id INTEGER PRIMARY KEY,geom POINT);
               INSERT INTO points(geom) VALUES(X'{Convert.ToHexString(blob)}');
               """);
   }

   private static double ReadDouble(ReadOnlySpan<byte> b, bool le) => le ? BinaryPrimitives.ReadDoubleLittleEndian(b) : BinaryPrimitives.ReadDoubleBigEndian(b);

   private static void WriteDouble(Span<byte> b, double v, bool le)
   {
      if (le)
         BinaryPrimitives.WriteDoubleLittleEndian(b, v);
      else
         BinaryPrimitives.WriteDoubleBigEndian(b, v);
   }

   private static void Execute(string path, string sql)
   {
      var rc = Open(path, out var db);
      try
      {
         Assert.That(rc, Is.Zero);
         var result = Exec(db, sql, null, null, null);
         Assert.That(result, Is.Zero, db == null ? "SQLite open failed" : Marshal.PtrToStringUTF8((nint)Error(db)));
      }
      finally
      {
         if (db != null)
            Close(db);
      }
   }

   private static string Scalar(string path, string sql)
   {
      var rc = Open(path, out var db);
      try
      {
         Assert.That(rc, Is.Zero);
         Assert.That(Prepare(db, sql, -1, out var stmt, null), Is.Zero);
         try
         {
            Assert.That(Step(stmt), Is.EqualTo(100));
            return Marshal.PtrToStringUTF8((nint)ColumnText(stmt, 0)) ?? string.Empty;
         }
         finally
         {
            FinalizeStatement(stmt);
         }
      }
      finally
      {
         if (db != null)
            Close(db);
      }
   }

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_open", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int Open(string path, out void* db);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_close")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int Close(void* db);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_exec", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int Exec(void* db, string sql, void* cb, void* arg, void** error);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_errmsg")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial byte* Error(void* db);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_prepare_v2", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int Prepare(void* db, string sql, int n, out void* stmt, void** tail);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_step")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int Step(void* stmt);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_column_text")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial byte* ColumnText(void* stmt, int index);

   [LibraryImport("sqlite3", EntryPoint = "sqlite3_finalize")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int FinalizeStatement(void* stmt);
}