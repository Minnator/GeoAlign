namespace GeoAlign.Core;

/// <summary>Correspondence for one source row, including excluded control points.</summary>
public readonly record struct ControlPointMatch(Point2D Reference, bool IsEnabled);

public sealed record TransformedPoint(
   string Id,
   Point2D Original,
   Point2D Transformed,
   Point2D? Reference,
   bool UsedForAlignment)
{
   // Vector from the computed position to its reference position, in target units.
   public double? ErrorX => Reference is { } p ? p.X - Transformed.X : null;
   public double? ErrorY => Reference is { } p ? p.Y - Transformed.Y : null;
   public double? Residual => ErrorX is double dx && ErrorY is double dy
                                 ? double.Hypot(dx, dy)
                                 : null;
}

/// <summary>A snapshot shared by the table, plot and point CSV export.</summary>
public sealed class TransformationResult
{
   public TransformationMode Mode { get; }
   public TransformModel? Model { get; }
   public string SourceCrs { get; }
   public string TargetCrs { get; }
   public string? InputCrs { get; }
   public string? OutputCrs { get; }
   public Transform2D? Alignment { get; }
   public CoordinateUnit? InputUnit { get; }
   public CoordinateUnit? OutputUnit { get; }
   public double? Rmse { get; }
   public bool OutputCrsAssumed { get; }
   public IReadOnlyList<TransformedPoint> Points { get; }
   public int UsedControlPoints { get; }
   public bool RequiresReprojection => Mode != TransformationMode.AlignmentOnly;

   private TransformationResult(TransformationMode mode,
                                TransformModel? model,
                                string sourceCrs,
                                string targetCrs,
                                string? inputCrs,
                                string? outputCrs,
                                Transform2D? alignment,
                                double? rmse,
                                TransformedPoint[] points,
                                CoordinateUnit? inputUnit,
                                CoordinateUnit? outputUnit,
                                bool outputCrsAssumed)
   {
      Mode = mode;
      Model = model;
      SourceCrs = sourceCrs;
      TargetCrs = targetCrs;
      InputCrs = inputCrs;
      OutputCrs = outputCrs;
      Alignment = alignment;
      InputUnit = inputUnit;
      OutputUnit = outputUnit;
      OutputCrsAssumed = outputCrsAssumed;
      Rmse = rmse;
      Points = Array.AsReadOnly(points);
      UsedControlPoints = points.Count(p => p.UsedForAlignment);
   }

   public static TransformationResult Create(TransformationPipeline pipeline,
                                             IReadOnlyList<NamedPoint> source,
                                             IReadOnlyDictionary<int, ControlPointMatch> matches,
                                             string sourceCrs,
                                             string targetCrs,
                                             string? detectedSourceCrs,
                                             string? detectedReferenceCrs,
                                             TransformModel? model,
                                             Transform2D? alignment,
                                             double? rmse)
   {
      var coordinates = new Point2D[source.Count];
      for (var i = 0; i < coordinates.Length; i++)
         coordinates[i] = source[i].Coordinates;

      pipeline.ApplyInPlace(coordinates);

      var rows = new TransformedPoint[coordinates.Length];
      for (var i = 0; i < rows.Length; i++)
      {
         var matched = pipeline.RequiresAlignment && matches.TryGetValue(i, out _);
         var match = matched ? matches[i] : default;
         if (matched)
            CoordinateUnit.Validate(match.Reference, pipeline.OutputUnit, "Reference");
         rows[i] = new(source[i].Id,
                       source[i].Coordinates,
                       coordinates[i],
                       matched ? match.Reference : null,
                       matched && match.IsEnabled);
         if (rows[i].Residual is double residual && !double.IsFinite(residual))
            throw new InvalidOperationException("Invalid control point residual.");
      }

      return new(pipeline.Mode,
                 model,
                 sourceCrs,
                 targetCrs,
                 pipeline.RequiresReprojection ? sourceCrs : detectedSourceCrs,
                 pipeline.RequiresReprojection ? targetCrs : detectedReferenceCrs ?? detectedSourceCrs,
                 alignment,
                 rmse,
                 rows,
                 pipeline.InputUnit,
                 pipeline.OutputUnit,
                 !pipeline.RequiresReprojection && detectedSourceCrs is not null && detectedReferenceCrs is null);
   }

   public NamedPoint[] ToNamedPoints() => Points.Select(p => new NamedPoint(p.Id, p.Transformed)).ToArray();
}