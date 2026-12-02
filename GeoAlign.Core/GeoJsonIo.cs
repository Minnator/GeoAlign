using System.Text.Json;
using GeoAlign.Core;

namespace GeoAlign;

public static class GeoJsonIo
{
   public static List<NamedPoint> ReadPointFeatures(string path)
   {
      var bytes = File.ReadAllBytes(path);
      var points = new List<NamedPoint>();

      using var doc = JsonDocument.Parse(bytes);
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
         points.Add(new NamedPoint(id, new Point2D(x, y)));
      }

      return points;
   }

   public static void TransformFile(string inputPath, string outputPath, PointTransformAction transform)
   {
      var inputBytes = File.ReadAllBytes(inputPath);
      var reader = new Utf8JsonReader(inputBytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });

      using var outStream = File.Create(outputPath);
      using var writer = new Utf8JsonWriter(outStream, new JsonWriterOptions { Indented = true });

      while (reader.Read())
      {
         switch (reader.TokenType)
         {
            case JsonTokenType.StartObject:
               writer.WriteStartObject();
               break;
            case JsonTokenType.EndObject:
               writer.WriteEndObject();
               break;
            case JsonTokenType.StartArray:
               writer.WriteStartArray();
               break;
            case JsonTokenType.EndArray:
               writer.WriteEndArray();
               break;
            case JsonTokenType.PropertyName:
               var isCoords = reader.ValueTextEquals("coordinates"u8);
               writer.WritePropertyName(reader.ValueSpan);
               if (isCoords && reader.Read() && reader.TokenType == JsonTokenType.StartArray)
                  TransformCoordinateArray(ref reader, writer, transform);
               break;
            case JsonTokenType.String:
               writer.WriteStringValue(reader.ValueSpan);
               break;
            case JsonTokenType.Number:
               writer.WriteNumberValue(reader.GetDouble());
               break;
            case JsonTokenType.True:
               writer.WriteBooleanValue(true);
               break;
            case JsonTokenType.False:
               writer.WriteBooleanValue(false);
               break;
            case JsonTokenType.Null:
               writer.WriteNullValue();
               break;
         }
      }
   }

   private static void TransformCoordinateArray(ref Utf8JsonReader reader, Utf8JsonWriter writer, PointTransformAction transform)
   {
      writer.WriteStartArray();

      while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
      {
         if (reader.TokenType == JsonTokenType.StartArray)
         {
            TransformCoordinateArray(ref reader, writer, transform);
            continue;
         }

         if (reader.TokenType == JsonTokenType.Number)
         {
            var x = reader.GetDouble();
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number)
               throw new InvalidDataException("Invalid GeoJSON coordinate pair.");

            var y = reader.GetDouble();
            Span<Point2D> pt = [new(x, y)];
            transform(pt);

            writer.WriteNumberValue(pt[0].X);
            writer.WriteNumberValue(pt[0].Y);

            // Preserve optional Z/M ordinates verbatim
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
               if (reader.TokenType == JsonTokenType.Number)
                  writer.WriteNumberValue(reader.GetDouble());
            }

            break;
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
         {
            if (props.TryGetProperty(key, out var val) && val.ValueKind != JsonValueKind.Null)
               return val.ToString();
         }
      }

      return $"GJ_{fallbackIndex}";
   }
}