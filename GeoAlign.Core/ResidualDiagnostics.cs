namespace GeoAlign.Core;

/// <summary>Visual hint only, not a statistical outlier test or an exclusion rule.</summary>
public static class ResidualDiagnostics
{
   public const double WarningMultiplier = 1.5;

   public static double? WarningThreshold(double? rmse, int usedControlPoints)
   {
      if (usedControlPoints < 3 ||
          rmse is not double value ||
          !double.IsFinite(value) ||
          value <= 0)
         return null;

      var threshold = value * WarningMultiplier;
      return double.IsFinite(threshold) ? threshold : null;
   }

   public static bool IsWarning(TransformedPoint point, double? threshold) => point.UsedForAlignment &&
                                                                              threshold is double limit &&
                                                                              point.Residual is double residual &&
                                                                              double.IsFinite(residual) &&
                                                                              residual > limit;
}