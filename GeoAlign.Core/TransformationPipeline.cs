namespace GeoAlign.Core;

public sealed class TransformationPipeline : IDisposable
{
   private readonly ProjTransform? _proj;
   private Transform2D? _alignment;
   private bool _disposed;
   public TransformationMode Mode { get; }
   public bool RequiresReprojection => Mode is TransformationMode.ReprojectionOnly or TransformationMode.Combined;
   public bool RequiresAlignment => Mode is TransformationMode.AlignmentOnly or TransformationMode.Combined;
   public CoordinateUnit? InputUnit { get; }
   public CoordinateUnit? OutputUnit { get; }

   public TransformationPipeline(TransformationMode mode,
                                 string? sourceCrs = null,
                                 string? targetCrs = null,
                                 string? dataDir = null,
                                 Transform2D? alignment = null)
   {
      if (!Enum.IsDefined(mode))
         throw new ArgumentOutOfRangeException(nameof(mode));

      Mode = mode;
      _alignment = alignment;
      if (RequiresReprojection &&
          (string.IsNullOrWhiteSpace(sourceCrs) ||
           string.IsNullOrWhiteSpace(targetCrs) ||
           sourceCrs.Equals("None", StringComparison.OrdinalIgnoreCase) ||
           targetCrs.Equals("None", StringComparison.OrdinalIgnoreCase)))
         throw new ArgumentException("Select a valid source and target CRS.");

      InputUnit = CrsMetadata.GetCoordinateUnit(sourceCrs, dataDir);
      OutputUnit = CrsMetadata.GetCoordinateUnit(targetCrs, dataDir);
      if (RequiresReprojection)
      {
         if (CrsMetadata.AreEquivalent(sourceCrs!, targetCrs!, dataDir))
            throw new ArgumentException("Source and target CRS must be different.");

         _proj = ProjTransform.Create(sourceCrs!, targetCrs!, dataDir);
      }
   }

   public Transform2D Fit(ReadOnlySpan<Point2D> source,
                          ReadOnlySpan<Point2D> target,
                          TransformModel model,
                          Span<double> residuals,
                          out double rmse)
   {
      ThrowIfDisposed();
      if (!RequiresAlignment)
         throw new InvalidOperationException("This mode does not require alignment.");

      _alignment = null;
      var projected = source.ToArray();
      ReprojectInPlace(projected);
      ValidatePoints(target, OutputUnit, "Reference");
      var result = AlignmentSolver.Solve(projected, target, model, residuals, out rmse);
      _alignment = result;
      return result;
   }

   public void ApplyInPlace(Span<Point2D> points)
   {
      ThrowIfDisposed();
      if (RequiresAlignment && _alignment is null)
         throw new InvalidOperationException("Calculate alignment before applying it.");

      ReprojectInPlace(points);
      if (RequiresAlignment)
         _alignment!.Value.ApplyInPlace(points);
      ValidatePoints(points, OutputUnit, "Result");
   }

   private void ReprojectInPlace(Span<Point2D> points)
   {
      ValidatePoints(points, InputUnit, "Source");
      if (!RequiresReprojection)
         return;

      var transformed = _proj!.TransformInPlace(points);
      if (transformed != (nuint)points.Length)
         throw new InvalidOperationException("CRS transformation was incomplete.");

      ValidatePoints(points, OutputUnit, "Reprojection result");
   }

   private static void ValidatePoints(ReadOnlySpan<Point2D> points, CoordinateUnit? unit, string role)
   {
      foreach (var point in points)
         CoordinateUnit.Validate(point, unit, role);
   }

   private void ThrowIfDisposed()
   {
      if (_disposed)
         throw new ObjectDisposedException(nameof(TransformationPipeline));
   }

   public void Dispose()
   {
      if (_disposed)
         return;

      _disposed = true;
      _proj?.Dispose();
   }
}