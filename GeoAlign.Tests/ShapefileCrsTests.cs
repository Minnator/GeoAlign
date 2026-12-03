#region

using System.Buffers.Binary;
using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class ShapefileCrsTests
{
   private static string ProjDataDir => Path.Combine(AppContext.BaseDirectory, "proj_data");

   [Test]
   public void Reprojection_WritesTargetPrjAndUpdatesShx()
   {
      var directory = Directory.CreateTempSubdirectory("geoalign-shp-");
      try
      {
         var input = Path.Combine(directory.FullName, "source.shp");
         var output = Path.Combine(directory.FullName, "target.shp");
         var sourceBytes = BuildPointShapefile(9, 49);
         File.WriteAllBytes(input, sourceBytes);
         var sourceWkt = CrsMetadata.GetEsriWkt("EPSG:4326", ProjDataDir);
         File.WriteAllText(Path.ChangeExtension(input, ".prj"), sourceWkt);

         using var pipeline = new TransformationPipeline(TransformationMode.ReprojectionOnly,
                                                         "EPSG:4326",
                                                         "EPSG:25832",
                                                         ProjDataDir);

         ShapefileIo.TransformFile(input,
                                   output,
                                   pipeline.ApplyInPlace,
                                   "EPSG:25832",
                                   ProjDataDir);

         var points = ShapefileIo.ReadPointRecords(output);
         Assert.That(points, Has.Count.EqualTo(1));
         Assert.That(points[0].Coordinates.X, Is.EqualTo(500000).Within(0.01));
         Assert.That(points[0].Coordinates.Y, Is.EqualTo(5427455.781077).Within(0.01));

         var targetWkt = File.ReadAllText(Path.ChangeExtension(output, ".prj"));
         Assert.That(targetWkt, Does.StartWith("PROJCS["));
         Assert.That(targetWkt, Is.Not.EqualTo(sourceWkt));
         Assert.That(targetWkt, Is.EqualTo(CrsMetadata.GetEsriWkt("EPSG:25832", ProjDataDir)));

         var shp = File.ReadAllBytes(output);
         var shx = File.ReadAllBytes(Path.ChangeExtension(output, ".shx"));
         Assert.That(shx.Length, Is.EqualTo(108));
         Assert.That(BinaryPrimitives.ReadInt32BigEndian(shx.AsSpan(24, 4)), Is.EqualTo(54));
         Assert.That(BinaryPrimitives.ReadInt32BigEndian(shx.AsSpan(100, 4)), Is.EqualTo(50));
         Assert.That(BinaryPrimitives.ReadInt32BigEndian(shx.AsSpan(104, 4)), Is.EqualTo(10));
         Assert.That(shx.AsSpan(36, 32).ToArray(), Is.EqualTo(shp.AsSpan(36, 32).ToArray()));
         Assert.That(File.ReadAllBytes(input), Is.EqualTo(sourceBytes));
         Assert.That(File.ReadAllText(Path.ChangeExtension(input, ".prj")), Is.EqualTo(sourceWkt));
      }
      finally
      {
         directory.Delete(true);
      }
   }

   [Test]
   public void Alignment_PreservesSourcePrj()
   {
      var directory = Directory.CreateTempSubdirectory("geoalign-shp-");
      try
      {
         var input = Path.Combine(directory.FullName, "source.shp");
         var output = Path.Combine(directory.FullName, "target.shp");
         File.WriteAllBytes(input, BuildPointShapefile(500000, 5427455));
         var wkt = CrsMetadata.GetEsriWkt("EPSG:25832", ProjDataDir);
         File.WriteAllText(Path.ChangeExtension(input, ".PRJ"), wkt);

         var shift = new Transform2D(1, 0, 10, 0, 1, 20);
         ShapefileIo.TransformFile(input, output, shift.ApplyInPlace);

         Assert.That(File.ReadAllText(Path.ChangeExtension(output, ".prj")), Is.EqualTo(wkt));
         var point = ShapefileIo.ReadPointRecords(output)[0].Coordinates;
         Assert.That(point.X, Is.EqualTo(500010).Within(0.001));
         Assert.That(point.Y, Is.EqualTo(5427475).Within(0.001));
      }
      finally
      {
         directory.Delete(true);
      }
   }

   [Test]
   public void Export_RejectsExistingSidecar()
   {
      var directory = Directory.CreateTempSubdirectory("geoalign-shp-");
      try
      {
         var input = Path.Combine(directory.FullName, "source.shp");
         var output = Path.Combine(directory.FullName, "target.shp");
         File.WriteAllBytes(input, BuildPointShapefile(9, 49));
         var existing = Path.ChangeExtension(output, ".prj");
         File.WriteAllText(existing, "Existing metadata");

         Assert.Throws<IOException>(() => ShapefileIo.TransformFile(input, output, _ => { }));
         Assert.That(File.Exists(output), Is.False);
         Assert.That(File.ReadAllText(existing), Is.EqualTo("Existing metadata"));
      }
      finally
      {
         directory.Delete(true);
      }
   }

   [Test]
   public void Export_RejectsInvalidTargetCrsBeforeWriting()
   {
      var directory = Directory.CreateTempSubdirectory("geoalign-shp-");
      try
      {
         var input = Path.Combine(directory.FullName, "source.shp");
         var output = Path.Combine(directory.FullName, "target.shp");
         File.WriteAllBytes(input, BuildPointShapefile(9, 49));

         Assert.Throws<InvalidOperationException>(() => ShapefileIo.TransformFile(input, output, _ => { }, "EPSG:99999999", ProjDataDir));
         Assert.That(File.Exists(output), Is.False);
         Assert.That(File.Exists(Path.ChangeExtension(output, ".prj")), Is.False);
      }
      finally
      {
         directory.Delete(true);
      }
   }

   [Test]
   public void Read_RejectsMalformedRecordLength()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-shp-");
      try
      {
         var path = Path.Combine(dir.FullName, "bad.shp");
         var bytes = BuildPointShapefile(9, 49);
         BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(104, 4), -2);
         File.WriteAllBytes(path, bytes);
         Assert.Throws<InvalidDataException>(() => ShapefileIo.ReadPointRecords(path));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   [Test]
   public void Export_RejectsWrongSelectedSourceCrs()
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-shp-");
      try
      {
         var path = Path.Combine(dir.FullName, "source.shp");
         var output = Path.Combine(dir.FullName, "output.shp");
         File.WriteAllBytes(path, BuildPointShapefile(9, 49));
         File.WriteAllText(Path.ChangeExtension(path, ".prj"), CrsMetadata.GetEsriWkt("EPSG:4326", ProjDataDir));
         Assert.Throws<InvalidDataException>(() => ShapefileIo.TransformFile(path,
                                                                             output,
                                                                             _ => { },
                                                                             "EPSG:25832",
                                                                             ProjDataDir,
                                                                             "EPSG:3857"));
         Assert.That(File.Exists(output), Is.False);
      }
      finally
      {
         dir.Delete(true);
      }
   }

   private static byte[] BuildPointShapefile(double x, double y)
   {
      var bytes = new byte[128];
      BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(0, 4), 9994);
      BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(24, 4), bytes.Length / 2);
      BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28, 4), 1000);
      BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32, 4), 1);
      BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(36, 8), x);
      BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(44, 8), y);
      BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(52, 8), x);
      BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(60, 8), y);
      BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(100, 4), 1);
      BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(104, 4), 10);
      BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(108, 4), 1);
      BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(112, 8), x);
      BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(120, 8), y);
      return bytes;
   }
}