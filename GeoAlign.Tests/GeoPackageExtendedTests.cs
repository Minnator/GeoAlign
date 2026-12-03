#region

using System.Buffers.Binary;
using System.Globalization;
using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

public sealed unsafe partial class GeoPackageCrsTests
{
   [Test]
   public void MultipleLayers_SameSrsAreDetectedAndExportedWithUniqueIds()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-multilayer-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, true);
         Execute(input,
                 """
                 INSERT INTO gpkg_contents(table_name,data_type,srs_id) VALUES('other','features',4326);
                 INSERT INTO gpkg_geometry_columns VALUES('other','geom','POINT',4326,0,0);
                 CREATE TABLE other(id INTEGER PRIMARY KEY,geom POINT);
                 INSERT INTO other SELECT id,geom FROM points;
                 """);
         Assert.That(GeoPackageIo.DetectCrs(input, ProjDataDir), Is.EqualTo("EPSG:4326"));
         var original = GeoPackageIo.ReadPointFeatures(input);
         Assert.That(original.Select(p => p.Id).Distinct().Count(), Is.EqualTo(2));
         using var pipeline = new TransformationPipeline(TransformationMode.ReprojectionOnly, "EPSG:4326", "EPSG:25832", ProjDataDir);
         GeoPackageIo.TransformFile(input, output, pipeline.ApplyInPlace, "EPSG:4326", "EPSG:25832", ProjDataDir);
         Assert.That(Scalar(output, "SELECT count(*) FROM gpkg_geometry_columns WHERE srs_id=25832;"), Is.EqualTo("2"));
         Assert.That(Scalar(output, "SELECT count(*) FROM gpkg_contents WHERE srs_id=25832;"), Is.EqualTo("2"));
         var points = GeoPackageIo.ReadPointFeatures(output);
         Assert.That(points.Select(p => p.Id), Is.EqualTo(original.Select(p => p.Id)));
         Assert.That(points.All(p => Math.Abs(p.Coordinates.X - 500000) < .01), Is.True);
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void Alignment_AssignsKnownOutputCrsToUndefinedCartesianSource()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-assignment-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, true);
         var blob = Convert.FromHexString(Scalar(input, "SELECT hex(geom) FROM points;"));
         BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(4, 4), -1);
         Execute(input,
                 $"UPDATE gpkg_contents SET srs_id=-1; UPDATE gpkg_geometry_columns SET srs_id=-1; UPDATE points SET geom=X'{Convert.ToHexString(blob)}';");
         var shift = new Transform2D(1, 0, 500000, 0, 1, 5400000);
         GeoPackageIo.TransformFile(input, output, shift.ApplyInPlace, targetCrs: "EPSG:25832", dataDir: ProjDataDir);
         Assert.That(GeoPackageIo.DetectCrs(output, ProjDataDir), Is.EqualTo("EPSG:25832"));
         Assert.That(GeoPackageIo.ReadPointFeatures(output).Single().Coordinates.X, Is.EqualTo(500009));
         Assert.That(Scalar(input, "SELECT srs_id FROM gpkg_geometry_columns;"), Is.EqualTo("-1"));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void MultipleLayers_MixedSrsFailsWithoutOutput()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-mixed-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, true);
         Execute(input,
                 "INSERT INTO gpkg_contents(table_name,data_type,srs_id) VALUES('other','features',-1); INSERT INTO gpkg_geometry_columns VALUES('other','geom','POINT',-1,0,0); CREATE TABLE other(id INTEGER PRIMARY KEY,geom POINT);");
         Assert.Throws<NotSupportedException>(() => GeoPackageIo.TransformFile(input, output, _ => { }));
         Assert.That(File.Exists(output), Is.False);
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [TestCase(false)]
   [TestCase(true)]
   public void IndexedLayer_RebuildsRTreeOrRejectsMissingNativeModule(bool modernTriggers)
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-rtree-");
      try
      {
         var input = Path.Combine(dir.FullName, "source.gpkg");
         var output = Path.Combine(dir.FullName, "target.gpkg");
         CreateFixture(input, true);
         Execute(input,
                 """
                 CREATE TABLE gpkg_extensions(table_name TEXT,column_name TEXT,extension_name TEXT NOT NULL,definition TEXT NOT NULL,scope TEXT NOT NULL);
                 INSERT INTO gpkg_extensions VALUES('points','geom','gpkg_rtree_index','http://www.geopackage.org/spec/#extension_rtree','write-only');
                 """);
         if (Scalar(input, "SELECT sqlite_compileoption_used('ENABLE_RTREE');") != "1")
         {
            // The bundled Windows SQLite may omit RTree. Confirm safe failure.
            var error = Assert.Throws<NotSupportedException>(() => GeoPackageIo.TransformFile(input, output, _ => { }));
            Assert.That(error!.Message, Does.Contain("no RTree support"));
            Assert.That(File.Exists(output), Is.False);
            return;
         }

         Execute(input,
                 """
                 CREATE VIRTUAL TABLE rtree_points_geom USING rtree(id,minx,maxx,miny,maxy);
                 INSERT INTO rtree_points_geom VALUES(1,9,9,49,49);
                 CREATE TRIGGER rtree_points_geom_insert AFTER INSERT ON points WHEN NEW.geom NOT NULL AND NOT ST_IsEmpty(NEW.geom)
                 BEGIN INSERT OR REPLACE INTO rtree_points_geom VALUES(NEW.id,ST_MinX(NEW.geom),ST_MaxX(NEW.geom),ST_MinY(NEW.geom),ST_MaxY(NEW.geom)); END;
                 CREATE TRIGGER rtree_points_geom_delete AFTER DELETE ON points WHEN OLD.geom NOT NULL
                 BEGIN DELETE FROM rtree_points_geom WHERE id=OLD.id; END;
                 CREATE TRIGGER rtree_points_geom_update2 AFTER UPDATE OF geom ON points WHEN OLD.id=NEW.id AND (NEW.geom IS NULL OR ST_IsEmpty(NEW.geom))
                 BEGIN DELETE FROM rtree_points_geom WHERE id=OLD.id; END;
                 CREATE TRIGGER rtree_points_geom_update4 AFTER UPDATE ON points WHEN OLD.id!=NEW.id AND (NEW.geom IS NULL OR ST_IsEmpty(NEW.geom))
                 BEGIN DELETE FROM rtree_points_geom WHERE id IN (OLD.id,NEW.id); END;
                 """);
         if (modernTriggers)
         {
            Execute(input,
                    """
                    CREATE TRIGGER rtree_points_geom_update5 AFTER UPDATE ON points WHEN OLD.id!=NEW.id AND NEW.geom NOT NULL AND NOT ST_IsEmpty(NEW.geom)
                    BEGIN DELETE FROM rtree_points_geom WHERE id=OLD.id; INSERT OR REPLACE INTO rtree_points_geom VALUES(NEW.id,ST_MinX(NEW.geom),ST_MaxX(NEW.geom),ST_MinY(NEW.geom),ST_MaxY(NEW.geom)); END;
                    CREATE TRIGGER rtree_points_geom_update6 AFTER UPDATE OF geom ON points WHEN OLD.id=NEW.id AND OLD.geom NOT NULL AND NOT ST_IsEmpty(OLD.geom) AND NEW.geom NOT NULL AND NOT ST_IsEmpty(NEW.geom)
                    BEGIN UPDATE rtree_points_geom SET minx=ST_MinX(NEW.geom),maxx=ST_MaxX(NEW.geom),miny=ST_MinY(NEW.geom),maxy=ST_MaxY(NEW.geom) WHERE id=NEW.id; END;
                    CREATE TRIGGER rtree_points_geom_update7 AFTER UPDATE OF geom ON points WHEN OLD.id=NEW.id AND (OLD.geom IS NULL OR ST_IsEmpty(OLD.geom)) AND NEW.geom NOT NULL AND NOT ST_IsEmpty(NEW.geom)
                    BEGIN INSERT OR REPLACE INTO rtree_points_geom VALUES(NEW.id,ST_MinX(NEW.geom),ST_MaxX(NEW.geom),ST_MinY(NEW.geom),ST_MaxY(NEW.geom)); END;
                    """);
         }
         else
         {
            Execute(input,
                    """
                    CREATE TRIGGER rtree_points_geom_update1 AFTER UPDATE OF geom ON points WHEN OLD.id=NEW.id AND NEW.geom NOT NULL AND NOT ST_IsEmpty(NEW.geom)
                    BEGIN INSERT OR REPLACE INTO rtree_points_geom VALUES(NEW.id,ST_MinX(NEW.geom),ST_MaxX(NEW.geom),ST_MinY(NEW.geom),ST_MaxY(NEW.geom)); END;
                    CREATE TRIGGER rtree_points_geom_update3 AFTER UPDATE ON points WHEN OLD.id!=NEW.id AND NEW.geom NOT NULL AND NOT ST_IsEmpty(NEW.geom)
                    BEGIN DELETE FROM rtree_points_geom WHERE id=OLD.id; INSERT OR REPLACE INTO rtree_points_geom VALUES(NEW.id,ST_MinX(NEW.geom),ST_MaxX(NEW.geom),ST_MinY(NEW.geom),ST_MaxY(NEW.geom)); END;
                    """);
         }

         var shift = new Transform2D(1, 0, 10, 0, 1, 20);
         GeoPackageIo.TransformFile(input, output, shift.ApplyInPlace);
         Assert.That(Scalar(output, "SELECT count(*) FROM rtree_points_geom;"), Is.EqualTo("1"));
         Assert.That(double.Parse(Scalar(output, "SELECT minx FROM rtree_points_geom;"), CultureInfo.InvariantCulture), Is.EqualTo(19));
         Assert.That(double.Parse(Scalar(output, "SELECT maxy FROM rtree_points_geom;"), CultureInfo.InvariantCulture), Is.EqualTo(69));
         Assert.That(Scalar(output, "SELECT count(*) FROM sqlite_master WHERE type='trigger' AND tbl_name='points';"), Is.EqualTo(modernTriggers ? "7" : "6"));
         Assert.That(double.Parse(Scalar(input, "SELECT minx FROM rtree_points_geom;"), CultureInfo.InvariantCulture), Is.EqualTo(9));
         Assert.That(Scalar(output, "PRAGMA integrity_check;"), Is.EqualTo("ok"));
      }
      finally
      {
         dir.Delete(true);
      }
   }
}