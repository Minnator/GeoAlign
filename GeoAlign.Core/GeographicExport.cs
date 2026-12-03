namespace GeoAlign.Core;

internal static class GeographicExport
{
   public static void Validate(Point2D point, bool gpx = false)
   {
      if (!double.IsFinite(point.X) ||
          !double.IsFinite(point.Y) ||
          point.X < -180 ||
          point.X > 180 ||
          point.Y < -90 ||
          point.Y > 90 ||
          (gpx && point.X == 180))
      {
         throw new InvalidDataException("Invalid WGS84 longitude or latitude. Export as CSV or choose a compatible CRS.");
      }
   }

   public static Point2D Transform(double x,
                                   double y,
                                   PointTransformAction transform,
                                   bool gpx = false)
   {
      Span<Point2D> point = [new(x, y)];
      transform(point);
      if (gpx && point[0].X == 180)
         point[0] = new(-180, point[0].Y);
      Validate(point[0], gpx);
      return point[0];
   }

   public static void WriteAtomically(string inputPath, string outputPath, Action<string> write)
   {
      var input = Path.GetFullPath(inputPath);
      var output = Path.GetFullPath(outputPath);
      if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
         throw new IOException("Input and output files must be different.");

      var temp = Path.Combine(Path.GetDirectoryName(output)!, $".geoalign-{Guid.NewGuid():N}.tmp");
      try
      {
         write(temp);
         File.Move(temp, output, true);
      }
      finally
      {
         if (File.Exists(temp))
            File.Delete(temp);
      }
   }
}