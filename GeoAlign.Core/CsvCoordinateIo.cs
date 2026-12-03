#region

using System.Globalization;
using System.Text;
using GeoAlign.Core;

#endregion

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
         var pos = 0;
         if (!TryReadField(span, sep, ref pos, out var id) ||
             string.IsNullOrEmpty(id) ||
             !TryReadField(span, sep, ref pos, out var xText) ||
             !TryReadField(span, sep, ref pos, out var yText))
            continue;
         if (!TryParseDouble(xText.AsSpan(), sep != ',', out var x) ||
             !TryParseDouble(yText.AsSpan(), sep != ',', out var y))
            continue;

         points.Add(new(id, new(x, y)));
      }

      return points;
   }

   public static void WriteCsv(string path, ReadOnlySpan<NamedPoint> points, char delimiter = ',')
   {
      if (delimiter is not (',' or ';' or '\t' or ' '))
         throw new ArgumentException("Unsupported CSV delimiter.", nameof(delimiter));

      var output = Path.GetFullPath(path);
      var temp = Path.Combine(Path.GetDirectoryName(output)!, $".geoalign-{Guid.NewGuid():N}.csv");
      try
      {
         using (var writer = new StreamWriter(temp))
         {
            writer.WriteLine($"ID{delimiter}X{delimiter}Y");
            foreach (var pt in points)
            {
               CoordinateUnit.Validate(pt.Coordinates, null, "CSV result");
               WriteId(writer, pt.Id, delimiter);
               writer.Write(delimiter);
               // Preserve the established export contract: six fractional digits, invariant culture.
               writer.Write(pt.Coordinates.X.ToString("F6", CultureInfo.InvariantCulture));
               writer.Write(delimiter);
               writer.WriteLine(pt.Coordinates.Y.ToString("F6", CultureInfo.InvariantCulture));
            }
         }

         File.Move(temp, output, true);
      }
      finally
      {
         if (File.Exists(temp))
            File.Delete(temp);
      }
   }

   private static void WriteId(TextWriter writer, string id, char delimiter)
   {
      if (string.IsNullOrEmpty(id) || id.Contains('\r') || id.Contains('\n'))
         throw new InvalidDataException("Point IDs must be non-empty and cannot contain line breaks.");

      if (id.Contains(delimiter) ||
          id.Contains('"') ||
          id[0] == '#' ||
          char.IsWhiteSpace(id[0]) ||
          char.IsWhiteSpace(id[^1]) ||
          (delimiter == ' ' && id.Any(char.IsWhiteSpace)))
      {
         writer.Write('"');
         writer.Write(id.Replace("\"", "\"\""));
         writer.Write('"');
      }
      else
         writer.Write(id);
   }

   private static char DetectDelimiter(ReadOnlySpan<char> line)
   {
      bool quoted = false,
           semicolon = false,
           tab = false,
           comma = false;
      for (var i = 0; i < line.Length; i++)
      {
         var ch = line[i];
         if (ch == '"')
         {
            if (quoted && i + 1 < line.Length && line[i + 1] == '"')
            {
               i++;
               continue;
            }

            quoted = !quoted;
         }
         else if (!quoted)
         {
            semicolon |= ch == ';';
            tab |= ch == '\t';
            comma |= ch == ',';
         }
      }

      return semicolon
                ? ';'
                : tab
                   ? '\t'
                   : comma
                      ? ','
                      : ' ';
   }

   private static bool IsSeparator(char ch, char delimiter) => delimiter == ' ' ? char.IsWhiteSpace(ch) : ch == delimiter;

   private static bool TryReadField(ReadOnlySpan<char> line, char delimiter, ref int pos, out string value)
   {
      value = "";
      while (pos < line.Length &&
             char.IsWhiteSpace(line[pos]) &&
             (delimiter == ' ' || line[pos] != delimiter))
         pos++;
      if (pos >= line.Length)
         return false;

      if (line[pos] == '"')
      {
         pos++;
         var buffer = new StringBuilder();
         var closed = false;
         while (pos < line.Length)
         {
            var ch = line[pos++];
            if (ch != '"')
            {
               buffer.Append(ch);
               continue;
            }

            if (pos < line.Length && line[pos] == '"')
            {
               buffer.Append('"');
               pos++;
               continue;
            }

            closed = true;
            break;
         }

         if (!closed)
            return false;

         if (delimiter != ' ')
         {
            while (pos < line.Length && char.IsWhiteSpace(line[pos]) && line[pos] != delimiter)
               pos++;
         }

         if (pos < line.Length && !IsSeparator(line[pos], delimiter))
            return false;

         value = buffer.ToString();
      }
      else
      {
         var start = pos;
         while (pos < line.Length && !IsSeparator(line[pos], delimiter))
            pos++;
         value = line[start..pos].Trim().ToString();
      }

      if (pos < line.Length)
         pos++;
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