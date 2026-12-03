namespace GeoAlign.Core;

/// <summary>Unit of an ordinary two-dimensional east/north or lon/lat coordinate system.</summary>
public readonly record struct CoordinateUnit(string Symbol, bool IsAngular, double SiFactor)
{
    /// <summary>
    ///    Checks finite values and, for degree coordinates, the legal lon/lat range.
    ///    This is not a test of a projected CRS's area of use or of its correctness.
    /// </summary>
    public static void Validate(Point2D point, CoordinateUnit? unit, string role = "Coordinate")
   {
      if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
         throw new InvalidDataException($"{role}: coordinates must be finite.");
      if (unit is { IsAngular: true } &&
          (point.X < -180 || point.X > 180 || point.Y < -90 || point.Y > 90))
         throw new InvalidDataException($"{role}: longitude must be within ±180° and latitude within ±90°. Check the CRS.");
   }
}