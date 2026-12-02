using System.Globalization;

namespace GeoAlign;

public readonly record struct NamedPoint(string Id, Point2D Coordinates);

public static class CsvCoordinateIo
{
   public static List<NamedPoint> ReadCsv(string path)
   {
      var points = new List<NamedPoint>();
      using var reader = new StreamReader(path);

      string? line;
      while ((line = reader.ReadLine()) is not null)
      {
         var span = line.AsSpan().Trim();
         if (span.IsEmpty || span[0] == '#')
            continue;

         var firstComma = span.IndexOf(',');
         if (firstComma < 0) continue;

         var rest = span[(firstComma + 1)..];
         var secondComma = rest.IndexOf(',');
         if (secondComma < 0) continue;

         var idSpan = span[..firstComma].Trim();
         var xSpan = rest[..secondComma].Trim();
         var ySpan = rest[(secondComma + 1)..].Trim();

         // Skip header row if numeric parsing fails
         if (!double.TryParse(xSpan, CultureInfo.InvariantCulture, out var x) ||
             !double.TryParse(ySpan, CultureInfo.InvariantCulture, out var y))
            continue;

         points.Add(new NamedPoint(idSpan.ToString(), new Point2D(x, y)));
      }

      return points;
   }

   public static void WriteCsv(string path, ReadOnlySpan<NamedPoint> points)
   {
      using var writer = new StreamWriter(path);
      writer.WriteLine("ID,X,Y");

      foreach (var pt in points)
      {
         writer.Write(pt.Id);
         writer.Write(',');
         writer.Write(pt.Coordinates.X.ToString("F6", CultureInfo.InvariantCulture));
         writer.Write(',');
         writer.WriteLine(pt.Coordinates.Y.ToString("F6", CultureInfo.InvariantCulture));
      }
   }
}