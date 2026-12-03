#region

using System.Text.Json;
using GeoAlign.Core;

#endregion

namespace GeoAlign;

public static class GeoJsonIo
{
   public static List<NamedPoint> ReadPointFeatures(string path)
   {
      var points = new List<NamedPoint>();

      using var doc = ReadDocument(path);
      RejectLegacyCrs(doc.RootElement);
      if (!doc.RootElement.TryGetProperty("features", out var features) ||
          features.ValueKind != JsonValueKind.Array)
         return points;

      var index = 1;
      foreach (var feature in features.EnumerateArray())
      {
         if (!feature.TryGetProperty("geometry", out var geom) ||
             geom.ValueKind != JsonValueKind.Object)
            continue;

         if (!geom.TryGetProperty("type", out var typeProp) ||
             typeProp.GetString() != "Point")
            continue;

         if (!geom.TryGetProperty("coordinates", out var coords) ||
             coords.ValueKind != JsonValueKind.Array ||
             coords.GetArrayLength() < 2)
            continue;

         var id = ExtractFeatureId(feature, index++);
         var x = coords[0].GetDouble();
         var y = coords[1].GetDouble();
         var point = new Point2D(x, y);
         GeographicExport.Validate(point);
         points.Add(new(id, point));
      }

      return points;
   }

   public static void TransformFile(string inputPath, string outputPath, PointTransformAction transform)
   {
      using var doc = ReadDocument(inputPath);
      RejectLegacyCrs(doc.RootElement);
      GeographicExport.WriteAtomically(inputPath,
                                       outputPath,
                                       temp =>
                                       {
                                          using var stream = File.Create(temp);
                                          using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
                                          WriteSpatialObject(doc.RootElement, writer, transform);
                                       });
   }

   // Accept a UTF-8 BOM on input; Utf8JsonWriter emits UTF-8 without a BOM.
   private static JsonDocument ReadDocument(string path)
   {
      var bytes = File.ReadAllBytes(path);
      var offset = bytes.Length >= 3 &&
                   bytes[0] == 0xEF &&
                   bytes[1] == 0xBB &&
                   bytes[2] == 0xBF
                      ? 3
                      : 0;
      return JsonDocument.Parse(bytes.AsMemory(offset));
   }

   // Legacy GeoJSON can declare a different CRS. Do not silently interpret it as WGS84.
   private static void RejectLegacyCrs(JsonElement obj)
   {
      if (obj.ValueKind != JsonValueKind.Object)
         throw new InvalidDataException("Invalid GeoJSON object.");
      if (obj.TryGetProperty("crs", out _))
         throw new InvalidDataException("Legacy GeoJSON CRS declarations are not supported.");
      if (!obj.TryGetProperty("type", out var type))
         throw new InvalidDataException("Missing GeoJSON type.");

      switch (type.GetString())
      {
         case "FeatureCollection":
            foreach (var feature in obj.GetProperty("features").EnumerateArray())
               RejectLegacyCrs(feature);
            break;
         case "Feature":
            var geometry = obj.GetProperty("geometry");
            if (geometry.ValueKind != JsonValueKind.Null)
               RejectLegacyCrs(geometry);
            break;
         case "GeometryCollection":
            foreach (var child in obj.GetProperty("geometries").EnumerateArray())
               RejectLegacyCrs(child);
            break;
      }
   }

   private static void WriteSpatialObject(JsonElement obj,
                                          Utf8JsonWriter writer,
                                          PointTransformAction transform)
   {
      var type = obj.GetProperty("type").GetString();
      var depth = type switch
      {
         "Point" => 0,
         "MultiPoint" or "LineString" => 1,
         "MultiLineString" or "Polygon" => 2,
         "MultiPolygon" => 3,
         "Feature" or "FeatureCollection" or "GeometryCollection" => -1,
         _ => throw new InvalidDataException($"Unsupported GeoJSON type: {type}."),
      };
      var required = type switch
      {
         "Feature" => "geometry",
         "FeatureCollection" => "features",
         "GeometryCollection" => "geometries",
         _ => "coordinates",
      };
      if (!obj.TryGetProperty(required, out _))
         throw new InvalidDataException($"Missing GeoJSON member: {required}.");

      writer.WriteStartObject();
      foreach (var property in obj.EnumerateObject())
      {
         // Bounding boxes are optional and no longer valid after transformation.
         if (property.NameEquals("bbox"))
            continue;

         writer.WritePropertyName(property.Name);
         if (depth >= 0 && property.NameEquals("coordinates"))
            WriteCoordinates(property.Value, depth, writer, transform);
         else if (type == "Feature" &&
                  property.NameEquals("geometry") &&
                  property.Value.ValueKind != JsonValueKind.Null)
            WriteSpatialObject(property.Value, writer, transform);
         else if ((type == "FeatureCollection" && property.NameEquals("features")) ||
                  (type == "GeometryCollection" && property.NameEquals("geometries")))
         {
            writer.WriteStartArray();
            foreach (var child in property.Value.EnumerateArray())
               WriteSpatialObject(child, writer, transform);
            writer.WriteEndArray();
         }
         else
            property.Value.WriteTo(writer);
      }

      writer.WriteEndObject();
   }

   private static void WriteCoordinates(JsonElement array,
                                        int depth,
                                        Utf8JsonWriter writer,
                                        PointTransformAction transform)
   {
      if (array.ValueKind != JsonValueKind.Array)
         throw new InvalidDataException("Invalid GeoJSON coordinate array.");

      writer.WriteStartArray();
      if (depth > 0)
      {
         foreach (var child in array.EnumerateArray())
            WriteCoordinates(child, depth - 1, writer, transform);
      }
      else if (array.GetArrayLength() != 0)
      {
         if (array.GetArrayLength() < 2)
            throw new InvalidDataException("Invalid GeoJSON coordinate pair.");

         var source = new Point2D(array[0].GetDouble(), array[1].GetDouble());
         GeographicExport.Validate(source);
         var point = GeographicExport.Transform(source.X, source.Y, transform);
         writer.WriteNumberValue(point.X);
         writer.WriteNumberValue(point.Y);
         for (var i = 2; i < array.GetArrayLength(); i++)
         {
            if (array[i].ValueKind != JsonValueKind.Number)
               throw new InvalidDataException("Invalid additional coordinate ordinate.");

            array[i].WriteTo(writer);
         }
      }

      writer.WriteEndArray();
   }

   private static string ExtractFeatureId(JsonElement feature, int fallbackIndex)
   {
      if (feature.TryGetProperty("id", out var rootId) && rootId.ValueKind != JsonValueKind.Null)
         return rootId.ToString();

      if (feature.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
      {
         ReadOnlySpan<string> keys = ["id", "ID", "Id", "name", "Name", "NAME", "point_id"];
         foreach (var key in keys)
            if (props.TryGetProperty(key, out var val) && val.ValueKind != JsonValueKind.Null)
               return val.ToString();
      }

      return $"GJ_{fallbackIndex}";
   }
}