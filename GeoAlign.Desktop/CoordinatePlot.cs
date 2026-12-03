#region

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

/// <summary>Coordinate plot with a small, local toolbar. No external plotting package.</summary>
public sealed class CoordinatePlot : UserControl
{
   public static readonly StyledProperty<TransformationResult?> ResultProperty =
      AvaloniaProperty.Register<CoordinatePlot, TransformationResult?>(nameof(Result));

   public static readonly StyledProperty<bool> IsGermanProperty =
      AvaloniaProperty.Register<CoordinatePlot, bool>(nameof(IsGerman));

   private static readonly IBrush PlotBackground = Brush.Parse("#1c1c1c");
   private static readonly IBrush TextBrush = Brush.Parse("#dfdfdf");
   private static readonly IBrush SourceBrush = Brush.Parse("#3574f0");
   private static readonly IBrush ResultBrush = Brush.Parse("#FFD700");
   private static readonly IBrush ReferenceBrush = Brush.Parse("#528d57");
   private static readonly IPen GridPen = new Pen(Brush.Parse("#333333"));
   private static readonly IPen FramePen = new Pen(Brush.Parse("#454545"));
   private static readonly IPen ReferencePen = new Pen(ReferenceBrush, 1.5);
   private static readonly IPen ErrorPen = new Pen(Brush.Parse("#E06666"), 1.4);
   private static readonly IPen ExcludedPen = new Pen(Brush.Parse("#676e70"), 1.4);
   private static readonly IPen WarningPen = new Pen(Brush.Parse("#e81123"), 2);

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

   private static readonly double[] VectorScales = [1, 10, 100, 1000];
   private readonly CoordinatePlotCanvas _plot = new();
   private readonly Button _reset = new();
   private readonly TextBlock _hint = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
   private readonly TextBlock _scaleLabel = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };

   private readonly ComboBox _scale = new()
   {
      ItemsSource = new[] { "×1", "×10", "×100", "×1000" },
      SelectedIndex = 0,
      MinWidth = 80,
   };

   private readonly StackPanel _vectorControls = new() { Orientation = Orientation.Horizontal, Spacing = 6 };

   public CoordinatePlot()
   {
      HorizontalContentAlignment = HorizontalAlignment.Stretch;
      VerticalContentAlignment = VerticalAlignment.Stretch;
      _reset.Click += (_, _) => _plot.ResetView();
      _scale.SelectionChanged += (_, _) =>
      {
         var index = _scale.SelectedIndex;
         if (index >= 0 && index < VectorScales.Length)
            _plot.SetVectorScale(VectorScales[index]);
      };
      _vectorControls.Children.Add(_scaleLabel);
      _vectorControls.Children.Add(_scale);

      var toolbar = new StackPanel
      {
         Orientation = Orientation.Horizontal,
         Spacing = 12,
         Margin = new(10, 6),
      };
      toolbar.Children.Add(_reset);
      toolbar.Children.Add(_vectorControls);
      toolbar.Children.Add(_hint);
      var layout = new DockPanel { LastChildFill = true };
      DockPanel.SetDock(toolbar, Dock.Top);
      layout.Children.Add(toolbar);
      layout.Children.Add(_plot);
      Content = layout;
      UpdateLanguage();
      UpdateResult();
   }

   protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
   {
      base.OnPropertyChanged(change);
      // Styled properties can change during control initialization.
      if (_plot is null || _reset is null || _vectorControls is null)
         return;

      if (change.Property == ResultProperty)
         UpdateResult();
      else if (change.Property == IsGermanProperty)
         UpdateLanguage();
   }

   private void UpdateResult()
   {
      _plot.SetResult(Result);
      _scale.SelectedIndex = 0;
      _plot.SetVectorScale(1);
      _reset.IsEnabled = Result is { Points.Count: > 0 };
      _vectorControls.IsVisible = Result?.Model.HasValue == true;
   }

   private void UpdateLanguage()
   {
      _reset.Content = IsGerman ? "Ansicht zurücksetzen" : "Reset view";
      _scaleLabel.Text = IsGerman ? "Fehlervektoren" : "Residual vectors";
      _hint.Text = IsGerman ? "Mausrad: Zoom · Ziehen: Verschieben" : "Scroll: zoom · Drag: pan";
      _plot.SetLanguage(IsGerman);
   }
}

/// <summary>Point plot with equal X/Y scale per coordinate frame and independent cameras.</summary>
internal sealed class CoordinatePlotCanvas : Control
{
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
   private static readonly IPen WarningPen = new Pen(Brush.Parse("#FF6666"), 2);
   private const int MaxDrawnPoints = 6000;
   private const double MinZoom = 0.25;
   private const double MaxZoom = 10000;

   private sealed class Extent
   {
      public double MinX = double.PositiveInfinity,
                    MinY = double.PositiveInfinity;

      public double MaxX = double.NegativeInfinity,
                    MaxY = double.NegativeInfinity;

      public void Include(Point2D p)
      {
         MinX = Math.Min(MinX, p.X);
         MaxX = Math.Max(MaxX, p.X);
         MinY = Math.Min(MinY, p.Y);
         MaxY = Math.Max(MaxY, p.Y);
      }

      public double Size => Math.Max(MaxX - MinX, MaxY - MinY);
   }

   private sealed class Camera
   {
      public double Zoom = 1;

      public double OffsetX,
                    OffsetY;

      public void Reset()
      {
         Zoom = 1;
         OffsetX = OffsetY = 0;
      }
   }

   private sealed record Frame(Rect Chart, Camera Camera, double BaseUnitsPerPixel);

   private readonly Camera _sourceCamera = new(),
                           _targetCamera = new();

   private readonly List<Frame> _frames = [];

   private Extent _sourceExtent = new(),
                  _targetExtent = new(),
                  _combinedExtent = new();

   private TransformationResult? _result;
   private TransformedPoint[] _drawRows = [];
   private double? _warningThreshold;

   private bool _isGerman,
                _split;

   private int _stride = 1;
   private double _vectorScale = 1;
   private IPointer? _dragPointer;
   private Frame? _dragFrame;
   private Point _lastPosition;

   public void SetResult(TransformationResult? result)
   {
      if (ReferenceEquals(_result, result))
         return;

      _result = result;
      _sourceExtent = new();
      _targetExtent = new();
      _combinedExtent = new();
      _drawRows = [];
      _warningThreshold = null;
      _stride = 1;
      _split = false;
      if (result is not null)
      {
         _stride = Math.Max(1, (int)Math.Ceiling(result.Points.Count / (double)MaxDrawnPoints));
         var sampled = new List<TransformedPoint>();
         for (var i = 0; i < result.Points.Count; i++)
         {
            var row = result.Points[i];
            _sourceExtent.Include(row.Original);
            _targetExtent.Include(row.Transformed);
            _combinedExtent.Include(row.Original);
            _combinedExtent.Include(row.Transformed);
            if (row.Reference is { } reference)
            {
               _targetExtent.Include(reference);
               _combinedExtent.Include(reference);
            }

            if (i % _stride == 0 || row.Reference.HasValue)
               sampled.Add(row);
         }

         _drawRows = sampled.ToArray();
         _split = result.RequiresReprojection ||
                  result.InputCrs != result.OutputCrs ||
                  _combinedExtent.Size > 4 * Math.Max(_sourceExtent.Size, _targetExtent.Size);
         _warningThreshold = ResidualDiagnostics.WarningThreshold(result.Rmse, result.UsedControlPoints);
      }

      _frames.Clear();
      ResetView();
   }

   public void SetLanguage(bool isGerman)
   {
      _isGerman = isGerman;
      InvalidateVisual();
   }

   public void SetVectorScale(double factor)
   {
      _vectorScale = factor;
      InvalidateVisual();
   }

   public void ResetView()
   {
      EndDrag();
      _sourceCamera.Reset();
      _targetCamera.Reset();
      InvalidateVisual();
   }

   private void EndDrag()
   {
      var pointer = _dragPointer;
      _dragPointer = null;
      _dragFrame = null;
      if (pointer?.Captured == this)
         pointer.Capture(null);
   }

   protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
   {
      base.OnPointerWheelChanged(e);
      if (e.Handled || _dragPointer is not null)
         return;

      var position = e.GetPosition(this);
      var frame = _frames.Find(f => f.Chart.Contains(position));
      if (frame is null || e.Delta.Y == 0)
         return;

      var camera = frame.Camera;
      var newZoom = Math.Clamp(camera.Zoom * Math.Pow(1.2, e.Delta.Y), MinZoom, MaxZoom);
      var oldUnits = frame.BaseUnitsPerPixel / camera.Zoom;
      var newUnits = frame.BaseUnitsPerPixel / newZoom;
      // Preserve the coordinate under the pointer during zoom.
      var x = camera.OffsetX + (position.X - frame.Chart.Center.X) * (oldUnits - newUnits);
      var y = camera.OffsetY - (position.Y - frame.Chart.Center.Y) * (oldUnits - newUnits);
      if (double.IsFinite(x) && double.IsFinite(y))
      {
         camera.OffsetX = x;
         camera.OffsetY = y;
         camera.Zoom = newZoom;
         InvalidateVisual();
      }

      e.Handled = true;
   }

   protected override void OnPointerPressed(PointerPressedEventArgs e)
   {
      base.OnPointerPressed(e);
      if (e.Handled || _dragPointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
         return;

      var position = e.GetPosition(this);
      var frame = _frames.Find(f => f.Chart.Contains(position));
      if (frame is null)
         return;

      if (e.ClickCount == 2)
      {
         frame.Camera.Reset();
         InvalidateVisual();
      }
      else
      {
         _dragFrame = frame;
         _dragPointer = e.Pointer;
         _lastPosition = position;
         e.Pointer.Capture(this);
      }

      e.Handled = true;
   }

   protected override void OnPointerMoved(PointerEventArgs e)
   {
      base.OnPointerMoved(e);
      if (_dragPointer != e.Pointer || _dragFrame is not { } frame)
         return;

      var position = e.GetPosition(this);
      var delta = position - _lastPosition;
      var units = frame.BaseUnitsPerPixel / frame.Camera.Zoom;
      var x = frame.Camera.OffsetX - delta.X * units;
      var y = frame.Camera.OffsetY + delta.Y * units;
      if (double.IsFinite(x) && double.IsFinite(y))
      {
         frame.Camera.OffsetX = x;
         frame.Camera.OffsetY = y;
         InvalidateVisual();
      }

      _lastPosition = position;
      e.Handled = true;
   }

   protected override void OnPointerReleased(PointerReleasedEventArgs e)
   {
      base.OnPointerReleased(e);
      if (_dragPointer != e.Pointer)
         return;

      EndDrag();
      e.Handled = true;
   }

   protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
   {
      base.OnPointerCaptureLost(e);
      if (_dragPointer != e.Pointer)
         return;

      _dragPointer = null;
      _dragFrame = null;
   }

   public override void Render(DrawingContext context)
   {
      base.Render(context);
      _frames.Clear();
      var width = Bounds.Width;
      var height = Bounds.Height;
      if (width < 10 || height < 10)
         return;

      context.DrawRectangle(PlotBackground, null, new(0, 0, width, height));
      if (_result is not { } result || result.Points.Count == 0)
      {
         Text(context, _isGerman ? "Berechnen, um Punkte anzuzeigen." : "Calculate to display points.", 16, 16, 14);
         return;
      }

      if (width < 320 || height < 125)
         return;

      var plotHeight = height - 58;
      if (_split)
      {
         var panelWidth = (width - 10) / 2;
         DrawPanel(context,
                   new(0, 0, panelWidth, plotHeight),
                   _sourceExtent,
                   _sourceCamera,
                   true,
                   false,
                   $"{(_isGerman ? "Quelle" : "Source")} · {FrameLabel(result.InputCrs, result.InputUnit)}");
         DrawPanel(context,
                   new(panelWidth + 10, 0, panelWidth, plotHeight),
                   _targetExtent,
                   _targetCamera,
                   false,
                   true,
                   $"{(_isGerman ? "Ziel" : "Target")} · {FrameLabel(result.OutputCrs, result.OutputUnit)}");
      }
      else
      {
         DrawPanel(context,
                   new(0, 0, width, plotHeight),
                   _combinedExtent,
                   _targetCamera,
                   true,
                   true,
                   $"{(_isGerman ? "Einpassung" : "Alignment")} · {FrameLabel(result.OutputCrs, result.OutputUnit)}");
      }

      var y = height - 53;
      context.DrawEllipse(SourceBrush, null, new(15, y + 8), 3, 3);
      Text(context, "Original", 24, y, 11);
      context.DrawEllipse(ResultBrush, null, new(103, y + 8), 3, 3);
      Text(context, _isGerman ? "Transformiert" : "Transformed", 112, y, 11);
      if (result.Model.HasValue)
      {
         context.DrawEllipse(null, ReferencePen, new(227, y + 8), 4, 4);
         Text(context, _isGerman ? "Referenz" : "Reference", 236, y, 11);
         context.DrawLine(ErrorPen, new(322, y + 8), new(334, y + 8));
         Text(context, _isGerman ? $"Fehler ×{_vectorScale:G}" : $"Residual ×{_vectorScale:G}", 340, y, 11);
         context.DrawEllipse(null, ExcludedPen, new(460, y + 8), 4, 4);
         Text(context, _isGerman ? "Ausgeschlossen" : "Excluded", 469, y, 11);
         if (_warningThreshold.HasValue)
         {
            context.DrawEllipse(null, WarningPen, new(580, y + 8), 5, 5);
            Text(context, _isGerman ? "Auffällig" : "Flagged", 590, y, 11);
         }
      }

      var note = _split ? _isGerman ? "Getrennte Achsenskalierung." : "Independent axis scales." : "";
      if (_warningThreshold.HasValue)
         note += _isGerman ? " Hinweis: aktiv, Restklaffung > 1,5 × RMSE (Heuristik)." : " Flag: active residual > 1.5 × RMSE (heuristic).";
      if (note.Length > 0)
         Text(context, note.Trim(), 10, height - 35, 10);
      if (_stride > 1)
      {
         Text(context,
              _isGerman ? $"Stichprobe: jeder {_stride}. Punkt; alle Passpunkte." : $"Sample: every {_stride}th point; all control points.",
              10,
              height - 18,
              10);
      }
   }

   private string FrameLabel(string? crs, CoordinateUnit? unit) => $"{crs ?? "?"} [{unit?.Symbol ?? (_isGerman ? "Einheit unbekannt" : "unit unknown")}]";

   private void DrawPanel(DrawingContext ctx,
                          Rect panel,
                          Extent extent,
                          Camera camera,
                          bool showOriginal,
                          bool showTarget,
                          string title)
   {
      Text(ctx, title, panel.X + 12, panel.Y + 6, 12);
      var chart = new Rect(panel.X + 83, panel.Y + 28, Math.Max(0, panel.Width - 108), Math.Max(0, panel.Height - 54));
      if (chart.Width < 30 || chart.Height < 30)
         return;

      var rangeX = extent.MaxX - extent.MinX;
      var rangeY = extent.MaxY - extent.MinY;
      if (!double.IsFinite(rangeX) || !double.IsFinite(rangeY))
         return;

      if (rangeX == 0 && rangeY == 0)
         rangeX = rangeY = 1;
      var baseUnits = Math.Max(rangeX / chart.Width, rangeY / chart.Height) * 1.12;
      var units = baseUnits / camera.Zoom;
      if (!(units > 0) || !double.IsFinite(units))
         return;

      var centerX = extent.MinX + (extent.MaxX - extent.MinX) / 2 + camera.OffsetX;
      var centerY = extent.MinY + (extent.MaxY - extent.MinY) / 2 + camera.OffsetY;
      if (!double.IsFinite(centerX) || !double.IsFinite(centerY))
         return;

      _frames.Add(new(chart, camera, baseUnits));

      Point Project(Point2D p) => new(chart.Center.X + (p.X - centerX) / units,
                                      chart.Center.Y - (p.Y - centerY) / units);

      for (var i = 0; i <= 4; i++)
      {
         var fraction = i / 4.0;
         var x = chart.X + chart.Width * fraction;
         var y = chart.Y + chart.Height * fraction;
         ctx.DrawLine(GridPen, new(x, chart.Y), new(x, chart.Bottom));
         ctx.DrawLine(GridPen, new(chart.X, y), new(chart.Right, y));
         var xValue = centerX + (fraction - .5) * chart.Width * units;
         var yValue = centerY - (fraction - .5) * chart.Height * units;
         if (i % 2 == 0)
         {
            var label = MakeText(FormatTick(xValue, chart.Width * units / 4), 9);
            ctx.DrawText(label, new(x - label.Width / 2, chart.Bottom + 3));
         }

         Text(ctx, FormatTick(yValue, chart.Height * units / 4), panel.X + 4, y - 6, 9);
      }

      ctx.DrawRectangle(null, FramePen, chart);
      using (ctx.PushClip(chart))
      {
         // Draw the originals first, so transformed and reference symbols stay visible.
         if (showOriginal)
         {
            foreach (var row in _drawRows)
               DrawPoint(ctx, chart, Project(row.Original), SourceBrush);
         }

         if (!showTarget)
            return;

         foreach (var row in _drawRows)
         {
            var output = Project(row.Transformed);
            DrawPoint(ctx, chart, output, ResultBrush);
            if (row.Reference is not { } target)
               continue;

            var reference = Project(target);
            var flagged = ResidualDiagnostics.IsWarning(row, _warningThreshold);
            var pen = row.UsedForAlignment ? flagged ? WarningPen : ErrorPen : ExcludedPen;
            if (IsFinite(output) && IsFinite(reference))
            {
               // Amplification changes only the endpoint of the visual arrow, never data.
               var end = new Point(output.X + (reference.X - output.X) * _vectorScale,
                                   output.Y + (reference.Y - output.Y) * _vectorScale);
               DrawArrow(ctx, chart, pen, output, end);
               if (NearChart(chart, reference))
               {
                  ctx.DrawEllipse(null, row.UsedForAlignment ? ReferencePen : ExcludedPen, reference, 5, 5);
                  if (flagged)
                     ctx.DrawEllipse(null, WarningPen, reference, 8, 8);
               }
            }
         }
      }
   }

   private static bool IsFinite(Point p) => double.IsFinite(p.X) && double.IsFinite(p.Y);

   private static bool NearChart(Rect chart, Point p) => IsFinite(p) &&
                                                         p.X >= chart.X - 10 &&
                                                         p.X <= chart.Right + 10 &&
                                                         p.Y >= chart.Y - 10 &&
                                                         p.Y <= chart.Bottom + 10;

   private static void DrawPoint(DrawingContext ctx, Rect chart, Point p, IBrush brush)
   {
      if (NearChart(chart, p))
         ctx.DrawEllipse(brush, null, p, 3, 3);
   }

   private static void DrawArrow(DrawingContext ctx, Rect chart, IPen pen, Point start, Point end)
   {
      if (!IsFinite(start) || !IsFinite(end))
         return;

      // Clip the line mathematically before passing very large coordinates to the renderer.
      var dx = end.X - start.X;
      var dy = end.Y - start.Y;
      if (!double.IsFinite(dx) || !double.IsFinite(dy))
         return;

      var t0 = 0.0;
      var t1 = 1.0;

      bool Clip(double p, double q)
      {
         if (p == 0)
            return q >= 0;

         var r = q / p;
         if (p < 0)
         {
            if (r > t1)
               return false;

            t0 = Math.Max(t0, r);
         }
         else
         {
            if (r < t0)
               return false;

            t1 = Math.Min(t1, r);
         }

         return true;
      }

      if (!Clip(-dx, start.X - chart.X) ||
          !Clip(dx, chart.Right - start.X) ||
          !Clip(-dy, start.Y - chart.Y) ||
          !Clip(dy, chart.Bottom - start.Y))
         return;

      var a = new Point(start.X + t0 * dx, start.Y + t0 * dy);
      var b = new Point(start.X + t1 * dx, start.Y + t1 * dy);
      if (!IsFinite(a) || !IsFinite(b))
         return;

      ctx.DrawLine(pen, a, b);
      var length = double.Hypot(dx, dy);
      if (t1 < 1 || length < 7 || !double.IsFinite(length))
         return;

      var ux = dx / length;
      var uy = dy / length;
      ctx.DrawLine(pen, b, new(b.X - 6 * ux + 3 * uy, b.Y - 6 * uy - 3 * ux));
      ctx.DrawLine(pen, b, new(b.X - 6 * ux - 3 * uy, b.Y - 6 * uy + 3 * ux));
   }

   private static string FormatTick(double value, double step)
   {
      if (step > 0 && double.IsFinite(step) && Math.Abs(value) < 1e10)
      {
         var digits = Math.Clamp((int)Math.Ceiling(-Math.Log10(step)) + 1, 0, 6);
         return value.ToString($"F{digits}", CultureInfo.InvariantCulture);
      }

      return value.ToString("0.######", CultureInfo.InvariantCulture);
   }

   private static FormattedText MakeText(string text, double size)
      => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, TextBrush);

   private static void Text(DrawingContext ctx, string text, double x, double y, double size) => ctx.DrawText(MakeText(text, size), new(x, y));
}