#region

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using GeoAlign.Core;

#endregion

namespace GeoAlign;

public static class GpxKmlIo
{
   public static List<NamedPoint> ReadGpxPoints(string path)
   {
      var root = LoadRoot(path, "gpx");
      var points = new List<NamedPoint>();
      var index = 1;
      foreach (var element in GpxPoints(root))
      {
         var point = ReadGpxPoint(element);
         var fallback = $"GPX_{index++}";
         var name = element.Element(root.Name.Namespace + "name")?.Value.Trim();
         points.Add(new(string.IsNullOrEmpty(name) ? fallback : name, point));
      }

      return points;
   }

   public static void TransformGpxFile(string inputPath, string outputPath, PointTransformAction transform)
   {
      var root = LoadRoot(inputPath, "gpx");
      var ns = root.Name.Namespace;
      foreach (var element in GpxPoints(root))
      {
         var source = ReadGpxPoint(element);
         var point = GeographicExport.Transform(source.X, source.Y, transform, true);
         var lon = point.X.ToString("F8", CultureInfo.InvariantCulture);
         // GPX 1.1 uses [-180, 180). Rounding must not write +180.
         if (lon == "180.00000000")
            lon = "-180.00000000";
         element.SetAttributeValue("lon", lon);
         element.SetAttributeValue("lat", point.Y.ToString("F8", CultureInfo.InvariantCulture));
      }

      // Both GPX 1.0 and 1.1 use optional bounds. Remove old values.
      root.Elements(ns + "bounds").Remove();
      root.Elements(ns + "metadata").Elements(ns + "bounds").Remove();
      GeographicExport.WriteAtomically(inputPath, outputPath, temp => root.Document!.Save(temp));
   }

   public static List<NamedPoint> ReadKmlPoints(string path)
   {
      var root = LoadRoot(path, "kml");
      var ns = root.Name.Namespace;
      var points = new List<NamedPoint>();
      var index = 1;
      foreach (var element in KmlCoordinates(root))
      {
         var tuples = SplitTuples(element.Value);
         if (tuples.Length == 0)
            continue;

         var point = ReadKmlTuple(tuples[0], out _);
         var name = element.Ancestors(ns + "Placemark")
                           .FirstOrDefault()
                          ?.Element(ns + "name")
                          ?.Value.Trim();
         points.Add(new(string.IsNullOrEmpty(name) ? $"KML_{index++}" : name, point));
      }

      return points;
   }

   public static void TransformKmlFile(string inputPath, string outputPath, PointTransformAction transform)
   {
      var root = LoadRoot(inputPath, "kml");
      var ns = root.Name.Namespace;
      // Do not silently leave unsupported spatial content at its original position.
      if (root.Descendants()
              .Any(e =>
                      (e.Name.Namespace == ns &&
                       e.Name.LocalName is
                          "Model" or "GroundOverlay" or "PhotoOverlay" or "NetworkLink" or "Region" or "Update") ||
                      (e.Name.NamespaceName == "http://www.google.com/kml/ext/2.2" &&
                       e.Name.LocalName is "Track" or "MultiTrack" or "LatLonQuad")))
         throw new NotSupportedException("KML contains unsupported spatial elements. Export supported data as CSV instead.");

      foreach (var element in KmlCoordinates(root))
      {
         var output = new List<string>();
         foreach (var tuple in SplitTuples(element.Value))
         {
            var source = ReadKmlTuple(tuple, out var altitude);
            var point = GeographicExport.Transform(source.X, source.Y, transform);
            output.Add(point.X.ToString("F8", CultureInfo.InvariantCulture) +
                       "," +
                       point.Y.ToString("F8", CultureInfo.InvariantCulture) +
                       altitude);
         }

         element.Value = string.Join(" ", output);
      }

      // Camera/LookAt values are viewing settings, not feature geometry. Leave them unchanged.
      GeographicExport.WriteAtomically(inputPath, outputPath, temp => root.Document!.Save(temp));
   }

   private static XElement LoadRoot(string path, string expected)
   {
      using var reader = XmlReader.Create(path, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
      var doc = XDocument.Load(reader);
      if (doc.Root is not { } root || root.Name.LocalName != expected)
         throw new InvalidDataException($"Invalid {expected.ToUpperInvariant()} document.");

      return root;
   }

   private static IEnumerable<XElement> GpxPoints(XElement root)
   {
      var ns = root.Name.Namespace;
      return root.Descendants()
                 .Where(e =>
                           e.Name.Namespace == ns &&
                           e.Name.LocalName is "wpt" or "trkpt" or "rtept" &&
                           !e.Ancestors(ns + "extensions").Any());
   }

   private static Point2D ReadGpxPoint(XElement element)
   {
      if (!double.TryParse((string?)element.Attribute("lon"),
                           NumberStyles.Float,
                           CultureInfo.InvariantCulture,
                           out var x) ||
          !double.TryParse((string?)element.Attribute("lat"),
                           NumberStyles.Float,
                           CultureInfo.InvariantCulture,
                           out var y))
         throw new InvalidDataException("Invalid GPX coordinate pair.");

      var point = new Point2D(x, y);
      GeographicExport.Validate(point, true);
      return point;
   }

   private static IEnumerable<XElement> KmlCoordinates(XElement root)
   {
      var ns = root.Name.Namespace;
      return root.Descendants(ns + "coordinates")
                 .Where(e =>
                           e.Parent is { } parent &&
                           parent.Name.Namespace == ns &&
                           parent.Name.LocalName is "Point" or "LineString" or "LinearRing");
   }

   private static string[] SplitTuples(string value) => value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

   private static Point2D ReadKmlTuple(string tuple, out string altitude)
   {
      var parts = tuple.Split(',');
      if (parts.Length is < 2 or > 3 ||
          !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
          !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
         throw new InvalidDataException("Invalid KML coordinate tuple.");

      altitude = parts.Length == 3 ? "," + parts[2] : string.Empty;
      var point = new Point2D(x, y);
      GeographicExport.Validate(point);
      return point;
   }
}