using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GeoAlign.Core;

namespace GeoAlign.Desktop;

/// <summary>Point plot with equal X/Y scale per coordinate frame.</summary>
public sealed class CoordinatePlot : Control
{
    public static readonly StyledProperty<TransformationResult?> ResultProperty =
        AvaloniaProperty.Register<CoordinatePlot, TransformationResult?>(nameof(Result));
    public static readonly StyledProperty<bool> IsGermanProperty =
        AvaloniaProperty.Register<CoordinatePlot, bool>(nameof(IsGerman));

    static CoordinatePlot() => AffectsRender<CoordinatePlot>(ResultProperty, IsGermanProperty);

    public TransformationResult? Result
    {
        get => GetValue(ResultProperty);
        set => SetValue(ResultProperty, value);
    }
    public bool IsGerman
    {
        get => GetValue(IsGermanProperty);
        set => SetValue(IsGermanProperty, value);
    }

    private static readonly IBrush PlotBackground = Brush.Parse("#25272A");
    private static readonly IBrush TextBrush = Brush.Parse("#DCE1E9");
    private static readonly IBrush SourceBrush = Brush.Parse("#68A7FF");
    private static readonly IBrush ResultBrush = Brush.Parse("#FFBF66");
    private static readonly IBrush ReferenceBrush = Brush.Parse("#78DBA5");
    private static readonly IPen GridPen = new Pen(Brush.Parse("#3A3E44"));
    private static readonly IPen FramePen = new Pen(Brush.Parse("#747C87"));
    private static readonly IPen ReferencePen = new Pen(ReferenceBrush, 1.5);
    private static readonly IPen ErrorPen = new Pen(Brush.Parse("#F27777"), 1.4);
    private static readonly IPen ExcludedPen = new Pen(Brush.Parse("#9299A3"), 1.4);
    private const int MaxDrawnPoints = 6000;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 10 || height < 10) return;
        context.DrawRectangle(PlotBackground, null, new Rect(0, 0, width, height));
        var result = Result;
        if (result is null || result.Points.Count == 0)
        {
            Text(context, IsGerman ? "Berechnen, um Punkte anzuzeigen." : "Calculate to display points.", 16, 16, 14);
            return;
        }
        if (width < 320 || height < 125) return;

        var stride = Math.Max(1, (int)Math.Ceiling(result.Points.Count / (double)MaxDrawnPoints));
        var split = result.RequiresReprojection || AreFarApart(result);
        var plotHeight = height - 45;
        if (split)
        {
            var panelWidth = (width - 10) / 2;
            DrawPanel(context, new Rect(0, 0, panelWidth, plotHeight), result, true, false, stride,
                $"{(IsGerman ? "Quelle" : "Source")} · {result.InputCrs ?? "?"}");
            DrawPanel(context, new Rect(panelWidth + 10, 0, panelWidth, plotHeight), result, false, true, stride,
                $"{(IsGerman ? "Ziel" : "Target")} · {result.OutputCrs ?? "?"}");
        }
        else
        {
            DrawPanel(context, new Rect(0, 0, width, plotHeight), result, true, true, stride,
                $"{(IsGerman ? "Einpassung" : "Alignment")} · {result.OutputCrs ?? (IsGerman ? "Einheit unbekannt" : "unit unknown")}");
        }
        var legendY = height - 40;
        context.DrawEllipse(SourceBrush, null, new Point(15, legendY + 8), 3, 3);
        Text(context, IsGerman ? "Original" : "Original", 24, legendY, 11);
        context.DrawEllipse(ResultBrush, null, new Point(103, legendY + 8), 3, 3);
        Text(context, IsGerman ? "Transformiert" : "Transformed", 112, legendY, 11);
        if (result.Model.HasValue)
        {
            context.DrawEllipse(null, ReferencePen, new Point(227, legendY + 8), 4, 4);
            Text(context, IsGerman ? "Referenz" : "Reference", 236, legendY, 11);
            context.DrawLine(ErrorPen, new Point(327, legendY + 8), new Point(339, legendY + 8));
            Text(context, IsGerman ? "Abweichung" : "Residual vector", 345, legendY, 11);
        }
        if (split)
            Text(context, IsGerman ? "Getrennte Achsenskalierung" : "Independent axis scales", 460, legendY, 10);
        if (stride > 1)
            Text(context, IsGerman ? $"Grafik: Stichprobe (jeder {stride}. Punkt); Passpunkte vollständig." :
                $"Plot: every {stride}th point; all control points included.", 10, height - 20, 10);
    }

    // A very large translation would collapse both point clouds to tiny clusters.
    // Use independent frames when separation dominates their own extents.
    private static bool AreFarApart(TransformationResult result)
    {
        double sx0 = double.PositiveInfinity, sy0 = double.PositiveInfinity;
        double sx1 = double.NegativeInfinity, sy1 = double.NegativeInfinity;
        double tx0 = double.PositiveInfinity, ty0 = double.PositiveInfinity;
        double tx1 = double.NegativeInfinity, ty1 = double.NegativeInfinity;
        foreach (var row in result.Points)
        {
            var s = row.Original; var t = row.Transformed;
            sx0 = Math.Min(sx0, s.X); sy0 = Math.Min(sy0, s.Y);
            sx1 = Math.Max(sx1, s.X); sy1 = Math.Max(sy1, s.Y);
            tx0 = Math.Min(tx0, t.X); ty0 = Math.Min(ty0, t.Y);
            tx1 = Math.Max(tx1, t.X); ty1 = Math.Max(ty1, t.Y);
            if (row.Reference is { } r)
            {
                tx0 = Math.Min(tx0, r.X); ty0 = Math.Min(ty0, r.Y);
                tx1 = Math.Max(tx1, r.X); ty1 = Math.Max(ty1, r.Y);
            }
        }
        var ownExtent = Math.Max(Math.Max(sx1 - sx0, sy1 - sy0), Math.Max(tx1 - tx0, ty1 - ty0));
        var combined = Math.Max(Math.Max(sx1, tx1) - Math.Min(sx0, tx0),
            Math.Max(sy1, ty1) - Math.Min(sy0, ty0));
        return combined > 4 * ownExtent;
    }

    private void DrawPanel(DrawingContext ctx, Rect panel, TransformationResult result,
        bool showOriginal, bool showTarget, int stride, string title)
    {
        Text(ctx, title, panel.X + 12, panel.Y + 6, 12);
        var chart = new Rect(panel.X + 80, panel.Y + 28, panel.Width - 100, panel.Height - 54);
        if (chart.Width < 30 || chart.Height < 30) return;
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        void Include(Point2D p)
        {
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
        }
        foreach (var row in result.Points)
        {
            if (showOriginal) Include(row.Original);
            if (showTarget)
            {
                Include(row.Transformed);
                if (row.Reference is { } reference) Include(reference);
            }
        }
        var rangeX = maxX - minX; var rangeY = maxY - minY;
        if (!double.IsFinite(rangeX) || !double.IsFinite(rangeY)) return;
        // Same coordinate units per pixel on both axes. Degenerate point clouds still get a frame.
        if (rangeX == 0 && rangeY == 0) rangeX = rangeY = 1;
        var unitsPerPixel = Math.Max(rangeX / chart.Width, rangeY / chart.Height) * 1.12;
        if (!(unitsPerPixel > 0) || !double.IsFinite(unitsPerPixel)) return;
        var centerX = minX + (maxX - minX) / 2;
        var centerY = minY + (maxY - minY) / 2;
        Point Project(Point2D p) => new(chart.X + chart.Width / 2 + (p.X - centerX) / unitsPerPixel,
            chart.Y + chart.Height / 2 - (p.Y - centerY) / unitsPerPixel);
        for (var i = 0; i <= 4; i++)
        {
            var fraction = i / 4.0;
            var x = chart.X + chart.Width * fraction;
            var y = chart.Y + chart.Height * fraction;
            ctx.DrawLine(GridPen, new Point(x, chart.Y), new Point(x, chart.Bottom));
            ctx.DrawLine(GridPen, new Point(chart.X, y), new Point(chart.Right, y));
            var xValue = centerX + (fraction - .5) * chart.Width * unitsPerPixel;
            var yValue = centerY - (fraction - .5) * chart.Height * unitsPerPixel;
            // Avoid overlapping tick labels in narrow split panels.
            if (i % 2 == 0)
                Text(ctx, FormatTick(xValue), x - 19, chart.Bottom + 3, 9);
            Text(ctx, FormatTick(yValue), panel.X + 4, y - 6, 9);
        }
        ctx.DrawRectangle(null, FramePen, chart);
        using (ctx.PushClip(chart))
        {
            for (var i = 0; i < result.Points.Count; i++)
            {
                var row = result.Points[i];
                if (i % stride != 0 && row.Reference is null) continue;
                if (showOriginal)
                    ctx.DrawEllipse(SourceBrush, null, Project(row.Original), 3, 3);
                if (!showTarget) continue;
                var output = Project(row.Transformed);
                ctx.DrawEllipse(ResultBrush, null, output, 3, 3);
                if (row.Reference is not { } target) continue;
                var reference = Project(target);
                ctx.DrawLine(row.UsedForAlignment ? ErrorPen : ExcludedPen, output, reference);
                ctx.DrawEllipse(null, row.UsedForAlignment ? ReferencePen : ExcludedPen, reference, 5, 5);
            }
        }
    }

    private static string FormatTick(double value) => value.ToString("G9", CultureInfo.InvariantCulture);

    private static void Text(DrawingContext ctx, string text, double x, double y, double size) =>
        ctx.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Typeface.Default, size, TextBrush), new Point(x, y));
}
