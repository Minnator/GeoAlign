#region

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Xml;
using GeoAlign.Core;

#endregion

namespace GeoAlign;

public static class GpxKmlIo
{
   public static List<NamedPoint> ReadGpxPoints(string path)
   {
      var points = new List<NamedPoint>();
      using var reader = XmlReader.Create(path);
      var index = 1;

      while (reader.Read())
      {
         if (reader.NodeType != XmlNodeType.Element || reader.LocalName is not ("wpt" or "trkpt" or "rtept"))
            continue;

         var latStr = reader.GetAttribute("lat");
         var lonStr = reader.GetAttribute("lon");
         if (!double.TryParse(lonStr, CultureInfo.InvariantCulture, out var x) ||
             !double.TryParse(latStr, CultureInfo.InvariantCulture, out var y))
            continue;

         var name = $"GPX_{index++}";
         if (!reader.IsEmptyElement)
         {
            using var sub = reader.ReadSubtree();
            while (sub.Read())
               if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "name")
               {
                  var val = sub.ReadElementContentAsString().Trim();
                  if (val.Length > 0)
                     name = val;
                  break;
               }
         }

         points.Add(new(name, new(x, y)));
      }

      return points;
   }

   public static void TransformGpxFile(string inputPath, string outputPath, PointTransformAction transform)
   {
      using var reader = XmlReader.Create(inputPath);
      using var writer = XmlWriter.Create(outputPath, new() { Indent = true });

      while (reader.Read())
         switch (reader.NodeType)
         {
            case XmlNodeType.Element:
               writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
               var isEmpty = reader.IsEmptyElement;

               if (reader.LocalName is "wpt" or "trkpt" or "rtept" &&
                   double.TryParse(reader.GetAttribute("lon"), CultureInfo.InvariantCulture, out var x) &&
                   double.TryParse(reader.GetAttribute("lat"), CultureInfo.InvariantCulture, out var y))
               {
                  Span<Point2D> pt = [new(x, y)];
                  transform(pt);

                  for (var i = 0; i < reader.AttributeCount; i++)
                  {
                     reader.MoveToAttribute(i);
                     var val = reader.LocalName switch
                     {
                        "lon" => pt[0].X.ToString("F8", CultureInfo.InvariantCulture),
                        "lat" => pt[0].Y.ToString("F8", CultureInfo.InvariantCulture),
                        _ => reader.Value,
                     };
                     writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, val);
                  }

                  reader.MoveToElement();
               }
               else
                  writer.WriteAttributes(reader, true);

               if (isEmpty)
                  writer.WriteEndElement();
               break;

            case XmlNodeType.Text:
               writer.WriteString(reader.Value);
               break;
            case XmlNodeType.CDATA:
               writer.WriteCData(reader.Value);
               break;
            case XmlNodeType.EndElement:
               writer.WriteFullEndElement();
               break;
         }
   }

   public static List<NamedPoint> ReadKmlPoints(string path)
   {
      var points = new List<NamedPoint>();
      using var reader = XmlReader.Create(path);
      var index = 1;
      string? currentName = null;

      while (reader.Read())
      {
         if (reader.NodeType != XmlNodeType.Element)
            continue;

         if (reader.LocalName == "Placemark")
            currentName = null;
         else if (reader.LocalName == "name")
            currentName = reader.ReadElementContentAsString().Trim();
         else if (reader.LocalName == "coordinates")
         {
            var content = reader.ReadElementContentAsString();
            var span = content.AsSpan().Trim();
            var end = span.IndexOfAny(Whitespace);
            var firstTuple = end < 0 ? span : span[..end];

            if (TryParseKmlTuple(firstTuple, out var x, out var y, out _))
               points.Add(new(string.IsNullOrEmpty(currentName) ? $"KML_{index++}" : currentName, new(x, y)));
         }
      }

      return points;
   }
   
   private static readonly SearchValues<char> Whitespace = SearchValues.Create(" \t\r\n");

   public static void TransformKmlFile(string inputPath, string outputPath, PointTransformAction transform)
   {
      using var reader = XmlReader.Create(inputPath);
      using var writer = XmlWriter.Create(outputPath, new() { Indent = true });
      var sb = new StringBuilder(256);

      while (reader.Read())
         switch (reader.NodeType)
         {
            case XmlNodeType.Element:
               var isEmpty = reader.IsEmptyElement;
               if (reader.LocalName == "coordinates" && !isEmpty)
               {
                  writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                  writer.WriteAttributes(reader, true);
                  var raw = reader.ReadElementContentAsString();
                  writer.WriteString(TransformKmlCoordinates(raw, transform, sb));
                  writer.WriteEndElement();
               }
               else
               {
                  writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                  writer.WriteAttributes(reader, true);
                  if (isEmpty)
                     writer.WriteEndElement();
               }

               break;

            case XmlNodeType.Text:
               writer.WriteString(reader.Value);
               break;
            case XmlNodeType.CDATA:
               writer.WriteCData(reader.Value);
               break;
            case XmlNodeType.EndElement:
               writer.WriteFullEndElement();
               break;
         }
   }

   private static string TransformKmlCoordinates(string raw, PointTransformAction transform, StringBuilder sb)
   {
      sb.Clear();
      var span = raw.AsSpan();
      var pos = 0;

      while (pos < span.Length)
      {
         while (pos < span.Length && char.IsWhiteSpace(span[pos]))
            pos++;
         if (pos >= span.Length)
            break;

         var start = pos;
         while (pos < span.Length && !char.IsWhiteSpace(span[pos]))
            pos++;

         var tuple = span[start..pos];
         if (!TryParseKmlTuple(tuple, out var x, out var y, out var zSuffix))
            continue;

         Span<Point2D> pt = [new(x, y)];
         transform(pt);

         if (sb.Length > 0)
            sb.Append(' ');
         sb.Append(pt[0].X.ToString("F8", CultureInfo.InvariantCulture));
         sb.Append(',');
         sb.Append(pt[0].Y.ToString("F8", CultureInfo.InvariantCulture));
         if (!zSuffix.IsEmpty)
         {
            sb.Append(',');
            sb.Append(zSuffix);
         }
      }

      return sb.ToString();
   }

   private static bool TryParseKmlTuple(ReadOnlySpan<char> tuple, out double x, out double y, out ReadOnlySpan<char> zSuffix)
   {
      x = y = 0;
      zSuffix = default;

      var c1 = tuple.IndexOf(',');
      if (c1 < 0)
         return false;

      var rest = tuple[(c1 + 1)..];
      var c2 = rest.IndexOf(',');

      var xSpan = tuple[..c1];
      var ySpan = c2 < 0 ? rest : rest[..c2];
      if (c2 >= 0)
         zSuffix = rest[(c2 + 1)..];

      return double.TryParse(xSpan, CultureInfo.InvariantCulture, out x) &&
             double.TryParse(ySpan, CultureInfo.InvariantCulture, out y);
   }
}