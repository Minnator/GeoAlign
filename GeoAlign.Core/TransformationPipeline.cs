
namespace GeoAlign.Core;

public sealed class TransformationPipeline : IDisposable
{
    private ProjTransform _proj;
    private Transform2D? _alignment;
    private bool _disposed;

    public TransformationMode Mode { get; }

    public bool RequiresReprojection =>
        Mode is TransformationMode.ReprojectionOnly
            or TransformationMode.Combined;

    public bool RequiresAlignment =>
        Mode is TransformationMode.AlignmentOnly
            or TransformationMode.Combined;

    public TransformationPipeline(
        TransformationMode mode,
        string? sourceCrs = null,
        string? targetCrs = null,
        string? dataDir = null,
        Transform2D? alignment = null)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));

        Mode = mode;
        _alignment = alignment;

        if (RequiresReprojection)
        {
            if (string.IsNullOrWhiteSpace(sourceCrs) ||
                string.IsNullOrWhiteSpace(targetCrs) ||
                sourceCrs == "None" ||
                targetCrs == "None")
            {
                throw new ArgumentException(
                    "Select a valid source and target CRS.");
            }

            if (string.Equals(
                sourceCrs,
                targetCrs,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    "Source and target CRS must be different.");
            }

            _proj = ProjTransform.Create(
                sourceCrs, targetCrs, dataDir);
        }
    }

    public Transform2D Fit(
        ReadOnlySpan<Point2D> source,
        ReadOnlySpan<Point2D> target,
        TransformModel model,
        Span<double> residuals,
        out double rmse)
    {
        ThrowIfDisposed();

        if (!RequiresAlignment)
            throw new InvalidOperationException(
                "This mode does not require alignment.");

        _alignment = null;

        var projected = source.ToArray();
        var reference = target.ToArray();

        ReprojectInPlace(projected);
        ValidatePoints(reference);

        var result = AlignmentSolver.Solve(
            projected,
            reference,
            model,
            residuals,
            out rmse);

        _alignment = result;

        return result;
    }

    public void ApplyInPlace(Span<Point2D> points)
    {
        ThrowIfDisposed();

        if (RequiresAlignment && _alignment is null)
            throw new InvalidOperationException(
                "Calculate alignment before applying it.");

        ReprojectInPlace(points);

        if (RequiresAlignment)
            _alignment!.Value.ApplyInPlace(points);

        ValidatePoints(points);
    }

    private void ReprojectInPlace(Span<Point2D> points)
    {
        ValidatePoints(points);

        if (!RequiresReprojection)
            return;

        var transformed = _proj.TransformInPlace(points);

        if (transformed != (nuint)points.Length)
            throw new InvalidOperationException(
                "CRS transformation was incomplete.");

        ValidatePoints(points);
    }

    private static void ValidatePoints(
        ReadOnlySpan<Point2D> points)
    {
        foreach (var point in points)
        {
            if (!double.IsFinite(point.X) ||
                !double.IsFinite(point.Y))
            {
                throw new InvalidOperationException(
                    "Invalid coordinate encountered.");
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(
                nameof(TransformationPipeline));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (RequiresReprojection)
            _proj.Dispose();
    }
}
