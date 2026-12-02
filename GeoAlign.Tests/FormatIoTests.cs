#region

using System.Buffers.Binary;
using System.Text.Json;
using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class FormatIoTests
{
   [Test]
   public void Csv_ReadsEuropeanSemicolonAndCommaDecimals()
   {
      var path = Path.GetTempFileName();
      try
      {
         File.WriteAllText(path,
                           """
                           ID;X;Y
                           GCP_01;12,5683;55,6761
                           "GCP_02";10,2039;56,1629
                           """);

         var pts = CsvCoordinateIo.ReadCsv(path);

         Assert.That(pts, Has.Count.EqualTo(2));
         Assert.That(pts[0].Id, Is.EqualTo("GCP_01"));
         Assert.That(pts[0].Coordinates.X, Is.EqualTo(12.5683).Within(1e-6));
         Assert.That(pts[1].Id, Is.EqualTo("GCP_02"));
         Assert.That(pts[1].Coordinates.Y, Is.EqualTo(56.1629).Within(1e-6));
      }
      finally
      {
         File.Delete(path);
      }
   }

   [Test]
   public void Csv_ReadsWhitespaceSeparatedXyz()
   {
      var path = Path.GetTempFileName();
      try
      {
         File.WriteAllText(path,
                           """
                           # Survey export
                           PT_01   720000.5   6175000.25   14.2
                           PT_02   720050.0   6175010.75   15.0
                           """);

         var pts = CsvCoordinateIo.ReadCsv(path);

         Assert.That(pts, Has.Count.EqualTo(2));
         Assert.That(pts[0].Id, Is.EqualTo("PT_01"));
         Assert.That(pts[0].Coordinates.X, Is.EqualTo(720000.5).Within(1e-6));
         Assert.That(pts[1].Coordinates.Y, Is.EqualTo(6175010.75).Within(1e-6));
      }
      finally
      {
         File.Delete(path);
      }
   }

   [Test]
   public void GeoJson_TransformsPolygonAndPreservesProperties()
   {
      var inputPath = Path.GetTempFileName();
      var outputPath = Path.GetTempFileName();
      try
      {
         File.WriteAllText(inputPath,
                           """
                           {
                             "type": "FeatureCollection",
                             "features": [
                               {
                                 "type": "Feature",
                                 "properties": { "name": "Parcel_A" },
                                 "geometry": {
                                   "type": "Polygon",
                                   "coordinates": [[[0, 0], [10, 0], [10, 10], [0, 0]]]
                                 }
                               }
                             ]
                           }
                           """);

         var shift = new Transform2D(1, 0, 100, 0, 1, 200);
         GeoJsonIo.TransformFile(inputPath, outputPath, shift.ApplyInPlace);

         using var doc = JsonDocument.Parse(File.ReadAllBytes(outputPath));
         var feature = doc.RootElement.GetProperty("features")[0];
         var ring = feature.GetProperty("geometry").GetProperty("coordinates")[0];

         Assert.That(feature.GetProperty("properties").GetProperty("name").GetString(), Is.EqualTo("Parcel_A"));
         Assert.That(ring[0][0].GetDouble(), Is.EqualTo(100.0).Within(1e-9));
         Assert.That(ring[0][1].GetDouble(), Is.EqualTo(200.0).Within(1e-9));
         Assert.That(ring[2][0].GetDouble(), Is.EqualTo(110.0).Within(1e-9));
         Assert.That(ring[2][1].GetDouble(), Is.EqualTo(210.0).Within(1e-9));
      }
      finally
      {
         File.Delete(inputPath);
         File.Delete(outputPath);
      }
   }

   [Test]
   public void Shapefile_TransformsPointRecordsAndUpdatesBoundingBox()
   {
      var inputPath = Path.ChangeExtension(Path.GetTempFileName(), ".shp");
      var outputPath = Path.ChangeExtension(Path.GetTempFileName(), ".shp");
      try
      {
         var shpBytes = BuildSinglePointShapefile(10.0, 20.0);
         File.WriteAllBytes(inputPath, shpBytes);

         var shift = new Transform2D(2, 0, 500, 0, 2, 1000);
         ShapefileIo.TransformFile(inputPath, outputPath, shift.ApplyInPlace);

         var pts = ShapefileIo.ReadPointRecords(outputPath);
         Assert.That(pts, Has.Count.EqualTo(1));
         Assert.That(pts[0].Coordinates.X, Is.EqualTo(520.0).Within(1e-9));
         Assert.That(pts[0].Coordinates.Y, Is.EqualTo(1040.0).Within(1e-9));

         var outBytes = File.ReadAllBytes(outputPath);
         var minX = BinaryPrimitives.ReadDoubleLittleEndian(outBytes.AsSpan(36, 8));
         var minY = BinaryPrimitives.ReadDoubleLittleEndian(outBytes.AsSpan(44, 8));
         Assert.That(minX, Is.EqualTo(520.0).Within(1e-9));
         Assert.That(minY, Is.EqualTo(1040.0).Within(1e-9));
      }
      finally
      {
         File.Delete(inputPath);
         File.Delete(outputPath);
      }
   }

   private static byte[] BuildSinglePointShapefile(double x, double y)
   {
      // 100-byte header + 8-byte record header + 20-byte Point record
      var data = new byte[128];
      BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(0, 4), 9994);
      BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(24, 4), data.Length / 2);
      BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(28, 4), 1000);
      BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(32, 4), 1);

      BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(36, 8), x);
      BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(44, 8), y);
      BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(52, 8), x);
      BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(60, 8), y);

      BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(100, 4), 1);
      BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(104, 4), 10);
      BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(108, 4), 1);
      BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(112, 8), x);
      BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(120, 8), y);

      return data;
   }
}