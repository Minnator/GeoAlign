#region

using System.Text;
using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class GeoJsonEncodingTests
{
   [TestCase(true)]
   [TestCase(false)]
   public void Utf8GeoJson_ImportsDetectsCrsAndExportsWithoutBom(bool withBom)
   {
      var dir = Directory.CreateTempSubdirectory("geoalign-encoding-");
      try
      {
         var input = Path.Combine(dir.FullName, "input.geojson");
         var output = Path.Combine(dir.FullName, "output.geojson");
         File.WriteAllText(input,
                           """
                           {
                             "type": "FeatureCollection",
                             "features": [
                               {
                                 "type": "Feature",
                                 "id": "GCP_01",
                                 "properties": {},
                                 "geometry": { "type": "Point", "coordinates": [9.0, 49.0] }
                               }
                             ]
                           }
                           """,
                           new UTF8Encoding(withBom));

         Assert.That(HasUtf8Bom(input), Is.EqualTo(withBom));
         var points = GeoJsonIo.ReadPointFeatures(input);
         Assert.That(points, Has.Count.EqualTo(1));
         Assert.That(points[0].Id, Is.EqualTo("GCP_01"));
         Assert.That(points[0].Coordinates, Is.EqualTo(new Point2D(9.0, 49.0)));
         Assert.That(DatasetCrsDetector.Detect(input), Is.EqualTo("EPSG:4326"));

         var shift = new Transform2D(1, 0, 1, 0, 1, 2);
         GeoJsonIo.TransformFile(input, output, shift.ApplyInPlace);
         Assert.That(HasUtf8Bom(output), Is.False);
         var result = GeoJsonIo.ReadPointFeatures(output);
         Assert.That(result, Has.Count.EqualTo(1));
         Assert.That(result[0].Coordinates, Is.EqualTo(new Point2D(10.0, 51.0)));
      }
      finally
      {
         dir.Delete(true);
      }
   }

   private static bool HasUtf8Bom(string path)
   {
      var bytes = File.ReadAllBytes(path);
      return bytes.Length >= 3 &&
             bytes[0] == 0xEF &&
             bytes[1] == 0xBB &&
             bytes[2] == 0xBF;
   }
}