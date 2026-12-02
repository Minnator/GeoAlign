namespace GeoAlign.Core;

public readonly record struct Transform2D(double A, double B, double Tx, double C, double D, double Ty)
{
   public Point2D Apply(Point2D p) => new(
                                          (A * p.X) + (B * p.Y) + Tx,
                                          (C * p.X) + (D * p.Y) + Ty);

   public void ApplyInPlace(Span<Point2D> points)
   {
      for (var i = 0; i < points.Length; i++)
      {
         var x = points[i].X;
         var y = points[i].Y;
         points[i] = new Point2D(
                                 (A * x) + (B * y) + Tx,
                                 (C * x) + (D * y) + Ty);
      }
   }
}