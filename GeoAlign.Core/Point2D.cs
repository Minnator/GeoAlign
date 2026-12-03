#region

using System.Runtime.InteropServices;

#endregion

namespace GeoAlign;

[StructLayout(LayoutKind.Sequential)]
public struct Point2D(double x, double y) : IEquatable<Point2D>
{
   public double X = x;
   public double Y = y;

   public readonly bool Equals(Point2D other) => X.Equals(other.X) && Y.Equals(other.Y);
   public readonly override bool Equals(object? obj) => obj is Point2D other && Equals(other);
   public readonly override int GetHashCode() => HashCode.Combine(X, Y);
   public readonly override string ToString() => $"({X:F4}, {Y:F4})";

   public static bool operator ==(Point2D left, Point2D right) => left.Equals(right);
   public static bool operator !=(Point2D left, Point2D right) => !left.Equals(right);
}