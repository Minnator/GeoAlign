namespace GeoAlign.Core;

/// <summary>
///    Decomposition of the alignment matrix L = R(theta) * [ScaleX, Shear; 0, ScaleY].
///    ScaleY is signed; a negative value denotes a reflection. Translation is in output units.
///    Does not describe a preceding nonlinear PROJ transformation.
/// </summary>
public readonly record struct TransformationParameters(double TranslationX,
                                                       double TranslationY,
                                                       double RotationDegrees,
                                                       double ScaleX,
                                                       double ScaleY,
                                                       double Shear)
{
   public static TransformationParameters FromMatrix(Transform2D matrix)
   {
      var sx = double.Hypot(matrix.A, matrix.C);
      if (!(sx > 0) || !double.IsFinite(sx))
         throw new ArgumentException("Invalid alignment matrix.", nameof(matrix));

      var cos = matrix.A / sx;
      var sin = matrix.C / sx;
      var shear = cos * matrix.B + sin * matrix.D;
      var sy = -sin * matrix.B + cos * matrix.D;
      return new(matrix.Tx, matrix.Ty, Math.Atan2(sin, cos) * 180 / Math.PI, sx, sy, shear);
   }
}