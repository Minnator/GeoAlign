using System.Globalization;

namespace GeoAlign;

public readonly record struct NamedPoint(string Id, Point2D Coordinates);

public static class CsvCoordinateIo
{
   public static List<NamedPoint> ReadCsv(string path)
   {
      var points = new List<NamedPoint>();
      using var reader = new StreamReader(path);

      char? delimiter = null;
      string? line;

      while ((line = reader.ReadLine()) is not null)
      {
         var span = line.AsSpan().Trim();
         if (span.IsEmpty || span[0] == '#')
            continue;

         delimiter ??= DetectDelimiter(span);
         var sep = delimiter.Value;

         if (!TrySplitFirstThree(span, sep, out var idSpan, out var xSpan, out var ySpan))
            continue;

         var allowCommaDecimal = sep != ',';
         if (!TryParseDouble(xSpan, allowCommaDecimal, out var x) ||
             !TryParseDouble(ySpan, allowCommaDecimal, out var y))
            continue;

         points.Add(new NamedPoint(idSpan.ToString(), new Point2D(x, y)));
      }

      return points;
   }

   public static void WriteCsv(string path, ReadOnlySpan<NamedPoint> points, char delimiter = ',')
   {
      using var writer = new StreamWriter(path);
      writer.WriteLine($"ID{delimiter}X{delimiter}Y");

      foreach (var pt in points)
      {
         writer.Write(pt.Id);
         writer.Write(delimiter);
         writer.Write(pt.Coordinates.X.ToString("F6", CultureInfo.InvariantCulture));
         writer.Write(delimiter);
         writer.WriteLine(pt.Coordinates.Y.ToString("F6", CultureInfo.InvariantCulture));
      }
   }

   private static char DetectDelimiter(ReadOnlySpan<char> line)
   {
      if (line.Contains(';'))
         return ';';
      if (line.Contains('\t'))
         return '\t';
      if (line.Contains(','))
         return ',';

      return ' ';
   }

   private static bool TrySplitFirstThree(
      ReadOnlySpan<char> line,
      char sep,
      out ReadOnlySpan<char> c0,
      out ReadOnlySpan<char> c1,
      out ReadOnlySpan<char> c2)
   {
      c0 = c1 = c2 = default;

      if (sep == ' ')
      {
         var pos = 0;
         if (!NextWhitespaceToken(line, ref pos, out c0))
            return false;
         if (!NextWhitespaceToken(line, ref pos, out c1))
            return false;

         return NextWhitespaceToken(line, ref pos, out c2);
      }

      var i0 = line.IndexOf(sep);
      if (i0 < 0)
         return false;

      c0 = line[..i0].Trim().Trim('"');

      var rest = line[(i0 + 1)..];
      var i1 = rest.IndexOf(sep);
      if (i1 < 0)
         return false;

      c1 = rest[..i1].Trim().Trim('"');

      rest = rest[(i1 + 1)..];
      var i2 = rest.IndexOf(sep);
      c2 = (i2 < 0 ? rest : rest[..i2]).Trim().Trim('"');
      return true;
   }

   private static bool NextWhitespaceToken(ReadOnlySpan<char> line, scoped ref int pos, out ReadOnlySpan<char> token)
   {
      while (pos < line.Length && char.IsWhiteSpace(line[pos]))
         pos++;

      if (pos >= line.Length)
      {
         token = default;
         return false;
      }

      var start = pos;
      while (pos < line.Length && !char.IsWhiteSpace(line[pos]))
         pos++;

      token = line[start..pos].Trim('"');
      return true;
   }

   private static bool TryParseDouble(ReadOnlySpan<char> span, bool allowCommaDecimal, out double value)
   {
      if (!allowCommaDecimal || !span.Contains(','))
         return double.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

      if (span.Length > 64)
      {
         value = 0;
         return false;
      }

      Span<char> normalized = stackalloc char[span.Length];
      for (var i = 0; i < span.Length; i++)
         normalized[i] = span[i] == ',' ? '.' : span[i];

      return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
   }
}