#region

using System.Text.Json;
using System.Xml.Linq;
using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
public sealed class GeographicExportTests
{
   private static readonly Transform2D Shift = new(1, 0, 1, 0, 1, 2);
   private static readonly Transform2D InvalidShift = new(1, 0, 0, 0, 1, 100);

   [Test]
   public void GeoJson_PreservesAttributesAndRemovesStaleBounds()
   {
      WithFiles("""
                {"type":"FeatureCollection","bbox":[9,49,9,49],"features":[
                    {"type":"Feature","bbox":[9,49,9,49],"properties":{
                        "coordinates":[9,49],"bbox":[1,2],"crs":"attribute",
                        "largeId":9007199254740993,"label":"A \"B\""},
                     "geometry":{"type":"GeometryCollection","geometries":[
                        {"type":"Point","bbox":[9,49,9,49],"coordinates":[9,49,123]}]}}
                ]}
                """,
                (input, output) =>
                {
                   GeoJsonIo.TransformFile(input, output, Shift.ApplyInPlace);
                   using var doc = JsonDocument.Parse(File.ReadAllBytes(output));
                   var root = doc.RootElement;
                   var feature = root.GetProperty("features")[0];
                   var geom = feature.GetProperty("geometry").GetProperty("geometries")[0];
                   var coords = geom.GetProperty("coordinates");
                   var properties = feature.GetProperty("properties");
                   Assert.That(root.TryGetProperty("bbox", out _), Is.False);
                   Assert.That(feature.TryGetProperty("bbox", out _), Is.False);
                   Assert.That(geom.TryGetProperty("bbox", out _), Is.False);
                   Assert.That(coords[0].GetDouble(), Is.EqualTo(10));
                   Assert.That(coords[1].GetDouble(), Is.EqualTo(51));
                   Assert.That(coords[2].GetDouble(), Is.EqualTo(123));
                   Assert.That(properties.GetProperty("coordinates")[0].GetDouble(), Is.EqualTo(9));
                   Assert.That(properties.GetProperty("bbox")[1].GetInt32(), Is.EqualTo(2));
                   Assert.That(properties.GetProperty("crs").GetString(), Is.EqualTo("attribute"));
                   Assert.That(properties.GetProperty("largeId").GetInt64(), Is.EqualTo(9007199254740993L));
                   Assert.That(properties.GetProperty("label").GetString(), Is.EqualTo("A \"B\""));
                });
   }

   [TestCase("geojson")]
   [TestCase("gpx")]
   [TestCase("kml")]
   public void InvalidCoordinates_DoNotReplaceExistingOutput(string format)
   {
      var content = format switch
      {
         "geojson" => """{"type":"Point","coordinates":[9,49]}""",
         "gpx" => """<gpx version="1.1"><wpt lat="49" lon="9" /></gpx>""",
         _ => """<kml><Placemark><Point><coordinates>9,49</coordinates></Point></Placemark></kml>""",
      };
      WithFiles(content,
                (input, output) =>
                {
                   File.WriteAllText(output, "original output");
                   Assert.Throws<InvalidDataException>(() =>
                   {
                      switch (format)
                      {
                         case "geojson":
                            GeoJsonIo.TransformFile(input, output, InvalidShift.ApplyInPlace);
                            break;
                         case "gpx":
                            GpxKmlIo.TransformGpxFile(input, output, InvalidShift.ApplyInPlace);
                            break;
                         default:
                            GpxKmlIo.TransformKmlFile(input, output, InvalidShift.ApplyInPlace);
                            break;
                      }
                   });
                   Assert.That(File.ReadAllText(output), Is.EqualTo("original output"));
                   Assert.That(Directory.GetFiles(Path.GetDirectoryName(output)!), Has.Length.EqualTo(2));
                });
   }

   [Test]
   public void Gpx_RemovesStaleBoundsAndPreservesElevation()
   {
      WithFiles("""
                <gpx xmlns="http://www.topografix.com/GPX/1/1" version="1.1" creator="test">
                  <metadata><bounds minlat="49" minlon="9" maxlat="49" maxlon="9" /></metadata>
                  <wpt lat="49" lon="9"><ele>123</ele><name>Test</name></wpt>
                </gpx>
                """,
                (input, output) =>
                {
                   GpxKmlIo.TransformGpxFile(input, output, Shift.ApplyInPlace);
                   var root = XDocument.Load(output).Root!;
                   var ns = root.Name.Namespace;
                   Assert.That(root.Descendants(ns + "bounds").Any(), Is.False);
                   Assert.That(root.Descendants(ns + "ele").Single().Value, Is.EqualTo("123"));
                   var point = GpxKmlIo.ReadGpxPoints(output).Single();
                   Assert.That(point.Coordinates, Is.EqualTo(new Point2D(10, 51)));
                   Assert.That(point.Id, Is.EqualTo("Test"));
                });
   }

   [Test]
   public void Kml_PreservesAdjacentElementsAndAltitude()
   {
      WithFiles("""
                <kml xmlns="http://www.opengis.net/kml/2.2"><Document>
                  <Placemark><name>First</name><Point><coordinates>9,49,12</coordinates></Point></Placemark>
                  <Placemark><name>Second</name><Point><coordinates>10,50,13</coordinates></Point></Placemark>
                </Document></kml>
                """,
                (input, output) =>
                {
                   GpxKmlIo.TransformKmlFile(input, output, Shift.ApplyInPlace);
                   var doc = XDocument.Load(output);
                   var ns = doc.Root!.Name.Namespace;
                   var tuples = doc.Descendants(ns + "coordinates").Select(e => e.Value).ToArray();
                   Assert.That(tuples, Is.EqualTo(new[] { "10.00000000,51.00000000,12", "11.00000000,52.00000000,13" }));
                   var points = GpxKmlIo.ReadKmlPoints(output);
                   Assert.That(points, Has.Count.EqualTo(2));
                   Assert.That(points[1].Id, Is.EqualTo("Second"));
                });
   }

   [Test]
   public void GeoJson_RejectsLegacyCrs()
   {
      WithFiles("""
                {"type":"FeatureCollection","crs":{"type":"name","properties":{"name":"EPSG:25832"}},"features":[]}
                """,
                (input, output) =>
                {
                   Assert.Throws<InvalidDataException>(() => GeoJsonIo.ReadPointFeatures(input));
                   Assert.Throws<InvalidDataException>(() => GeoJsonIo.TransformFile(input, output, Shift.ApplyInPlace));
                   Assert.That(File.Exists(output), Is.False);
                });
   }

   [Test]
   public void Kml_RejectsUnsupportedSpatialElements()
   {
      WithFiles("""<kml><Document><GroundOverlay><LatLonBox /></GroundOverlay></Document></kml>""",
                (input, output) =>
                {
                   Assert.Throws<NotSupportedException>(() => GpxKmlIo.TransformKmlFile(input, output, Shift.ApplyInPlace));
                   Assert.That(File.Exists(output), Is.False);
                });
   }

   private static void WithFiles(string content, Action<string, string> action)
   {
      var dir = Path.Combine(Path.GetTempPath(), $"GeoAlign-{Guid.NewGuid():N}");
      Directory.CreateDirectory(dir);
      try
      {
         var input = Path.Combine(dir, "input");
         var output = Path.Combine(dir, "output");
         File.WriteAllText(input, content);
         action(input, output);
      }
      finally
      {
         Directory.Delete(dir, true);
      }
   }
}