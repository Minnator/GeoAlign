#region

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

public sealed record RasterMarker(int Id, Point2D Pixel, string Label, bool Active, bool IsSelected = false);

public readonly record struct ViewportChange(
   double Cx,
   double Cy,
   double Zoom,
   double DeltaScreenX,
   double DeltaScreenY,
   double ZoomRatio);

internal sealed class RasterCanvas : Control, IDisposable
{
   private const int OVERVIEW_MAX_SIZE = 1600;
   private const int DETAIL_MAX_SIZE = 1800;
   private const double MARKER_HIT_RADIUS = 11.0;

   private static readonly IBrush BgBrush = Brush.Parse("#1c1c1c");
   private static readonly IBrush LabelBgBrush = Brush.Parse("#D91c1c1c");
   private static readonly IBrush BadgeBgBrush = Brush.Parse("#E6222222");
   private static readonly IPen BadgeBorderPen = new Pen(Brush.Parse("#454545"), 1);
   private static readonly IBrush DefaultTextBrush = Brush.Parse("#dfdfdf");
   private static readonly IBrush MutedTextBrush = Brush.Parse("#A9B7C6");
   private static readonly IBrush ActiveLabelBrush = Brush.Parse("#FFD700");
   private static readonly IBrush SelectedLabelBrush = Brush.Parse("#ffffff");

   private static readonly IPen ActiveCrossPen = new Pen(Brush.Parse("#FFD700"), 2);
   private static readonly IPen PendingCrossPen = new Pen(Brush.Parse("#3574f0"), 2.2);
   private static readonly IPen InactiveCrossPen = new Pen(Brush.Parse("#676e70"), 1.8);
   private static readonly IPen ShadowPen = new Pen(Brush.Parse("#E0000000"), 4);
   private static readonly IPen HoverRingPen = new Pen(Brush.Parse("#3574f0"), 2.2);
   private static readonly IPen SelectedRingPen = new Pen(Brush.Parse("#FFD700"), 2);
   private static readonly IPen PredictedPen = new Pen(Brush.Parse("#2373b8"), 2, new DashStyle([4, 3], 0));
   private static readonly IPen CrsGridPen = new Pen(Brush.Parse("#55A9B7C6"), 1);
   private static readonly IPen FittedGridPen = new Pen(Brush.Parse("#553574f0"), 1, new DashStyle([5, 4], 0));
   private static readonly IPen PixelGridPen = new Pen(Brush.Parse("#38747474"), 1);

   private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);
   private static readonly Cursor PickCursor = new(StandardCursorType.Cross);
   private static readonly Cursor PanCursor = new(StandardCursorType.Hand);

   private readonly RasterGeoreferencing _backend;
   private bool _german;

   private Bitmap? _overviewBitmap;
   private bool _overviewIsFullRes;
   private CancellationTokenSource? _overviewCts;

   private Bitmap? _detailBitmap;
   private RasterWindow _detailRegion;
   private double _detailScale;
   private CancellationTokenSource? _detailCts;

   private string? _paletteVrtPath;

   private double _zoom = 1,
                  _cx,
                  _cy;

   private IPointer? _pointer;

   private Point _press,
                 _last;

   private bool _dragged,
                _disposed,
                _loadingOverview,
                _loadingDetail;

   private string? _error;

   private IReadOnlyList<RasterMarker> _markers = [];
   private Point2D? _pendingPixel;
   private Point2D? _predictedPixel;
   private int? _hoveredMarkerId;
   private int? _draggingMarkerId;

   private bool _showGrid;
   private string? _gridUnit;
   private Func<Point2D, Point2D>? _fittedToRefPixel;
   private RasterInfo? _fittedReference;
   private string? _fittedUnit;

   public RasterInfo? Raster { get; private set; }
   public bool CanSelect { get; set; } = true;
   public bool CanEditMarkers { get; set; } = true;

   public event Action<Point2D>? PixelSelected;
   public event Action<int>? MarkerSelected;
   public event Action<int, Point2D>? MarkerMoving;
   public event Action<int, Point2D>? MarkerMoved;
   public event Action<string>? PreviewFailed;
   public event Action<ViewportChange>? ViewportChanged;

   public RasterCanvas(RasterGeoreferencing backend, bool german)
   {
      _backend = backend;
      _german = german;
      ClipToBounds = true;
      MinHeight = 180;
      SizeChanged += (_, _) =>
      {
         if (Raster is not null)
         {
            ClampCenter();
            QueueDetailPreview();
         }
      };
   }

   public void SetLanguage(bool german)
   {
      _german = german;
      InvalidateVisual();
   }

   public void SetGridOptions(bool showGrid,
                              string? unitSymbol,
                              RasterInfo? fittedReference = null,
                              Func<Point2D, Point2D>? fittedToRefPixel = null,
                              string? fittedUnit = null)
   {
      _showGrid = showGrid;
      _gridUnit = unitSymbol;
      _fittedReference = fittedReference;
      _fittedToRefPixel = fittedToRefPixel;
      _fittedUnit = fittedUnit;
      InvalidateVisual();
   }

   public void SetRaster(RasterInfo? raster, string? paletteVrtPath = null)
   {
      _overviewCts?.Cancel();
      _detailCts?.Cancel();
      _overviewBitmap?.Dispose();
      _overviewBitmap = null;
      _detailBitmap?.Dispose();
      _detailBitmap = null;
      _overviewIsFullRes = false;
      _detailRegion = default;
      _detailScale = 0;

      Raster = raster;
      _paletteVrtPath = paletteVrtPath;
      _markers = [];
      _pendingPixel = null;
      _predictedPixel = null;
      _hoveredMarkerId = null;
      _draggingMarkerId = null;
      _error = null;
      _loadingOverview = false;
      _loadingDetail = false;

      Reset(false);
      if (raster is not null)
         LoadOverviewAsync(raster);
      UpdateCursor();
   }

   public void SetMarkers(IReadOnlyList<RasterMarker> markers, Point2D? pendingPixel = null, Point2D? predictedPixel = null)
   {
      _markers = markers;
      _pendingPixel = pendingPixel;
      _predictedPixel = predictedPixel;
      InvalidateVisual();
   }

   public void Reset(bool emitSync = true)
   {
      _zoom = 1;
      _cx = (Raster?.Width ?? 0) / 2.0;
      _cy = (Raster?.Height ?? 0) / 2.0;
      InvalidateVisual();
      QueueDetailPreview();
      if (emitSync && Raster is not null)
         ViewportChanged?.Invoke(new(_cx, _cy, _zoom, 0, 0, 1));
   }

   private void EmitViewportChanged(double prevCx, double prevCy, double prevZoom)
   {
      if (Scale <= 0)
         return;

      var dScreenX = -(_cx - prevCx) * Scale;
      var dScreenY = -(_cy - prevCy) * Scale;
      var zoomRatio = prevZoom > 0 ? _zoom / prevZoom : 1.0;
      ViewportChanged?.Invoke(new(_cx, _cy, _zoom, dScreenX, dScreenY, zoomRatio));
   }

   public void CenterOn(Point2D pixel, double? targetZoom = null)
   {
      if (Raster is null)
         return;

      if (targetZoom is { } z && BaseScale > 0)
         _zoom = Math.Clamp(z, 1, MaxZoom);
      _cx = pixel.X;
      _cy = pixel.Y;
      ClampCenter();
      InvalidateVisual();
      QueueDetailPreview();
   }

   public (double Cx, double Cy, double Zoom, double Scale, double BaseScale) GetViewport() => (_cx, _cy, _zoom, Scale, BaseScale);

   public void SetViewport(double cx, double cy, double zoom)
   {
      if (Raster is null || BaseScale <= 0)
         return;

      _zoom = Math.Clamp(zoom, 1, MaxZoom);
      _cx = cx;
      _cy = cy;
      ClampCenter();
      InvalidateVisual();
      QueueDetailPreview();
   }

   public void ApplyRelativeViewportDelta(double dScreenX, double dScreenY, double zoomRatio)
   {
      if (Raster is null || Scale <= 0)
         return;

      var newZoom = Math.Clamp(_zoom * zoomRatio, 1, MaxZoom);
      _zoom = newZoom;
      var scale = Scale;
      if (scale > 0)
      {
         _cx -= dScreenX / scale;
         _cy -= dScreenY / scale;
      }

      ClampCenter();
      InvalidateVisual();
      QueueDetailPreview();
   }

   private double BaseScale => Raster is { } r && Bounds.Width > 1 && Bounds.Height > 1
                                  ? Math.Min(Bounds.Width / r.Width, Bounds.Height / r.Height)
                                  : 0;

   private double Scale => BaseScale * _zoom;
   private double MaxZoom => BaseScale > 0 ? Math.Max(1.0, 12.0 / BaseScale) : 1.0;

   private Point Screen(Point2D p) => new(Bounds.Width / 2 + (p.X - _cx) * Scale, Bounds.Height / 2 + (p.Y - _cy) * Scale);
   private Point2D Pixel(Point p) => new(_cx + (p.X - Bounds.Width / 2) / Scale, _cy + (p.Y - Bounds.Height / 2) / Scale);

   private void ClampCenter()
   {
      if (Raster is not { } r || Scale <= 0)
         return;

      var halfW = Bounds.Width / (2 * Scale);
      var halfH = Bounds.Height / (2 * Scale);
      _cx = halfW >= r.Width / 2.0 ? r.Width / 2.0 : Math.Clamp(_cx, halfW, r.Width - halfW);
      _cy = halfH >= r.Height / 2.0 ? r.Height / 2.0 : Math.Clamp(_cy, halfH, r.Height - halfH);
   }

   private async void LoadOverviewAsync(RasterInfo r)
   {
      _overviewCts?.Cancel();
      var cts = new CancellationTokenSource();
      _overviewCts = cts;
      _loadingOverview = true;
      _error = null;
      InvalidateVisual();
      try
      {
         var region = new RasterWindow(0, 0, r.Width, r.Height);
         var bytes = await _backend.PreviewFastAsync(r, region, OVERVIEW_MAX_SIZE, _paletteVrtPath, cts.Token);
         if (_disposed || cts.IsCancellationRequested || !ReferenceEquals(_overviewCts, cts))
            return;

         using var stream = new MemoryStream(bytes);
         var bitmap = new Bitmap(stream);
         var old = _overviewBitmap;
         _overviewBitmap = bitmap;
         _overviewIsFullRes = Math.Max(r.Width, r.Height) <= OVERVIEW_MAX_SIZE;
         old?.Dispose();
         QueueDetailPreview();
      }
      catch (OperationCanceledException) when (cts.IsCancellationRequested)
      {
      }
      catch (Exception ex)
      {
         if (!_disposed && ReferenceEquals(_overviewCts, cts))
         {
            _error = ex.GetBaseException().Message;
            PreviewFailed?.Invoke(_error);
         }
      }
      finally
      {
         if (ReferenceEquals(_overviewCts, cts))
         {
            _overviewCts = null;
            _loadingOverview = false;
            if (!_disposed)
               InvalidateVisual();
         }

         cts.Dispose();
      }
   }

   private async void QueueDetailPreview()
   {
      _detailCts?.Cancel();
      if (_disposed || Raster is not { } r || Scale <= 0)
         return;
      if (_overviewIsFullRes)
         return;

      // If overview already meets or exceeds screen resolution (within 15%), no detail crop is needed.
      if (_overviewBitmap is not null)
      {
         var overviewRes = _overviewBitmap.PixelSize.Width / (double)r.Width;
         if (overviewRes >= Scale * 0.85)
            return;
      }

      // Compute visible raster bounds
      var tl = Pixel(new(0, 0));
      var br = Pixel(new(Bounds.Width, Bounds.Height));
      var vx0 = Math.Clamp((int)Math.Floor(tl.X), 0, r.Width - 1);
      var vy0 = Math.Clamp((int)Math.Floor(tl.Y), 0, r.Height - 1);
      var vx1 = Math.Clamp((int)Math.Ceiling(br.X), vx0 + 1, r.Width);
      var vy1 = Math.Clamp((int)Math.Ceiling(br.Y), vy0 + 1, r.Height);

      // Skip GDAL call if current detail bitmap already covers the visible window at adequate resolution.
      if (_detailBitmap is not null &&
          vx0 >= _detailRegion.X &&
          vy0 >= _detailRegion.Y &&
          vx1 <= _detailRegion.X + _detailRegion.Width &&
          vy1 <= _detailRegion.Y + _detailRegion.Height &&
          (_detailScale >= 0.99 || _detailScale >= Scale * 0.72))
         return;

      var cts = new CancellationTokenSource();
      _detailCts = cts;
      _loadingDetail = true;
      InvalidateVisual();
      try
      {
         await Task.Delay(90, cts.Token);
         ClampCenter();

         tl = Pixel(new(0, 0));
         br = Pixel(new(Bounds.Width, Bounds.Height));
         var visW = Math.Max(1, br.X - tl.X);
         var visH = Math.Max(1, br.Y - tl.Y);
         var padX = visW * 0.45;
         var padY = visH * 0.45;

         var x = Math.Clamp((int)Math.Floor(tl.X - padX), 0, r.Width - 1);
         var y = Math.Clamp((int)Math.Floor(tl.Y - padY), 0, r.Height - 1);
         var right = Math.Clamp((int)Math.Ceiling(br.X + padX), x + 1, r.Width);
         var bottom = Math.Clamp((int)Math.Ceiling(br.Y + padY), y + 1, r.Height);
         var region = new RasterWindow(x, y, right - x, bottom - y);

         var bytes = await _backend.PreviewFastAsync(r, region, DETAIL_MAX_SIZE, _paletteVrtPath, cts.Token);
         if (_disposed || cts.IsCancellationRequested || !ReferenceEquals(_detailCts, cts))
            return;

         using var stream = new MemoryStream(bytes);
         var bitmap = new Bitmap(stream);
         var old = _detailBitmap;
         _detailBitmap = bitmap;
         _detailRegion = region;
         _detailScale = bitmap.PixelSize.Width / (double)region.Width;
         old?.Dispose();
      }
      catch (OperationCanceledException) when (cts.IsCancellationRequested)
      {
      }
      catch (Exception ex)
      {
         if (!_disposed && ReferenceEquals(_detailCts, cts))
         {
            _error = ex.GetBaseException().Message;
            PreviewFailed?.Invoke(_error);
         }
      }
      finally
      {
         if (ReferenceEquals(_detailCts, cts))
         {
            _detailCts = null;
            _loadingDetail = false;
            if (!_disposed)
               InvalidateVisual();
         }

         cts.Dispose();
      }
   }

   private RasterMarker? HitTestMarker(Point screenPos)
   {
      if (Scale <= 0)
         return null;

      RasterMarker? best = null;
      var bestDist = MARKER_HIT_RADIUS;
      for (var i = _markers.Count - 1; i >= 0; i--)
      {
         var m = _markers[i];
         var sp = Screen(m.Pixel);
         var d = double.Hypot(sp.X - screenPos.X, sp.Y - screenPos.Y);
         if (d <= bestDist)
         {
            bestDist = d;
            best = m;
         }
      }

      return best;
   }

   private void UpdateCursor()
   {
      if (Raster is null || Scale <= 0)
      {
         Cursor = Cursor.Default;
         return;
      }

      if (_draggingMarkerId is not null || (_hoveredMarkerId is not null && CanEditMarkers))
         Cursor = MoveCursor;
      else if (_pointer is not null && _dragged)
         Cursor = PanCursor;
      else if (CanSelect)
         Cursor = PickCursor;
      else
         Cursor = Cursor.Default;
   }

   protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
   {
      base.OnPointerWheelChanged(e);
      if (Raster is null || Scale <= 0 || e.Delta.Y == 0 || _pointer is not null || _draggingMarkerId is not null)
         return;

      var prevCx = _cx;
      var prevCy = _cy;
      var prevZoom = _zoom;
      var mouse = e.GetPosition(this);
      var pixel = Pixel(mouse);
      _zoom = Math.Clamp(_zoom * Math.Pow(1.30, e.Delta.Y), 1, MaxZoom);
      _cx = pixel.X - (mouse.X - Bounds.Width / 2) / Scale;
      _cy = pixel.Y - (mouse.Y - Bounds.Height / 2) / Scale;
      ClampCenter();
      InvalidateVisual();
      QueueDetailPreview();
      EmitViewportChanged(prevCx, prevCy, prevZoom);
      e.Handled = true;
   }

   protected override void OnPointerPressed(PointerPressedEventArgs e)
   {
      base.OnPointerPressed(e);
      if (Raster is null || Scale <= 0 || _pointer is not null || _draggingMarkerId is not null)
         return;
      if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
         return;

      var pos = e.GetPosition(this);
      if (CanEditMarkers && HitTestMarker(pos) is { } hit)
      {
         _draggingMarkerId = hit.Id;
         _pointer = e.Pointer;
         e.Pointer.Capture(this);
         MarkerSelected?.Invoke(hit.Id);
         UpdateCursor();
         InvalidateVisual();
         e.Handled = true;
         return;
      }

      _pointer = e.Pointer;
      _press = _last = pos;
      _dragged = false;
      e.Pointer.Capture(this);
      e.Handled = true;
   }

   protected override void OnPointerMoved(PointerEventArgs e)
   {
      base.OnPointerMoved(e);
      if (Raster is not { } r || Scale <= 0)
         return;

      var p = e.GetPosition(this);

      if (_draggingMarkerId is { } id && e.Pointer == _pointer)
      {
         var px = Pixel(p);
         var clamped = new Point2D(Math.Clamp(px.X, 0, r.Width - 1e-4),
                                   Math.Clamp(px.Y, 0, r.Height - 1e-4));
         MarkerMoving?.Invoke(id, clamped);
         InvalidateVisual();
         e.Handled = true;
         return;
      }

      if (e.Pointer == _pointer)
      {
         if (!_dragged && Math.Abs(p.X - _press.X) + Math.Abs(p.Y - _press.Y) < 4)
            return;

         var prevCx = _cx;
         var prevCy = _cy;
         var prevZoom = _zoom;
         _dragged = true;
         _cx -= (p.X - _last.X) / Scale;
         _cy -= (p.Y - _last.Y) / Scale;
         _last = p;
         ClampCenter();
         UpdateCursor();
         InvalidateVisual();
         EmitViewportChanged(prevCx, prevCy, prevZoom);
         e.Handled = true;
         return;
      }

      var hit = CanEditMarkers ? HitTestMarker(p)?.Id : null;
      if (hit != _hoveredMarkerId)
      {
         _hoveredMarkerId = hit;
         InvalidateVisual();
      }

      UpdateCursor();
   }

   protected override void OnPointerExited(PointerEventArgs e)
   {
      base.OnPointerExited(e);
      if (_hoveredMarkerId is not null && _draggingMarkerId is null)
      {
         _hoveredMarkerId = null;
         InvalidateVisual();
      }
   }

   protected override void OnPointerReleased(PointerReleasedEventArgs e)
   {
      base.OnPointerReleased(e);
      if (e.Pointer != _pointer)
         return;

      var p = e.GetPosition(this);
      _pointer = null;
      e.Pointer.Capture(null);

      if (_draggingMarkerId is { } id)
      {
         _draggingMarkerId = null;
         if (Raster is { } r && Scale > 0)
         {
            var px = Pixel(p);
            var clamped = new Point2D(Math.Clamp(px.X, 0, r.Width - 1e-4),
                                      Math.Clamp(px.Y, 0, r.Height - 1e-4));
            MarkerMoved?.Invoke(id, clamped);
         }

         UpdateCursor();
         InvalidateVisual();
         e.Handled = true;
         return;
      }

      var dragged = _dragged;
      _dragged = false;
      UpdateCursor();
      if (dragged)
         QueueDetailPreview();
      else if (CanSelect && _error is null && _overviewBitmap is not null && Scale > 0 && Raster is { } raster)
      {
         var pixel = Pixel(p);
         if (raster.Contains(pixel))
            PixelSelected?.Invoke(pixel);
      }

      e.Handled = true;
   }

   protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
   {
      base.OnPointerCaptureLost(e);
      if (e.Pointer != _pointer)
         return;

      _pointer = null;
      _draggingMarkerId = null;
      if (_dragged)
         QueueDetailPreview();
      _dragged = false;
      UpdateCursor();
   }

   // ReSharper disable once CyclomaticComplexity
   public override void Render(DrawingContext ctx)
   {
      base.Render(ctx);
      var area = new Rect(0, 0, Bounds.Width, Bounds.Height);
      ctx.DrawRectangle(BgBrush, null, area);

      if (Raster is not { } r || Scale <= 0)
      {
         DrawText(ctx, _german ? "TIFF / GeoTIFF öffnen…" : "Open a TIFF / GeoTIFF…", new(14, 14), MutedTextBrush);
         return;
      }

      using (ctx.PushClip(area))
      {
         if (_overviewBitmap is not null)
         {
            var origin = Screen(new(0, 0));
            ctx.DrawImage(_overviewBitmap,
                          new(_overviewBitmap.Size),
                          new(origin.X, origin.Y, r.Width * Scale, r.Height * Scale));
         }

         if (_detailBitmap is not null && _detailRegion.Width > 0 && _detailRegion.Height > 0)
         {
            var origin = Screen(new(_detailRegion.X, _detailRegion.Y));
            ctx.DrawImage(_detailBitmap,
                          new(_detailBitmap.Size),
                          new(origin.X, origin.Y, _detailRegion.Width * Scale, _detailRegion.Height * Scale));
         }

         if (_showGrid)
            DrawGrid(ctx, area, r);

         if (_predictedPixel is { } pred)
         {
            var sp = Screen(pred);
            if (area.Contains(sp))
            {
               ctx.DrawEllipse(null, ShadowPen, sp, 9, 9);
               ctx.DrawEllipse(null, PredictedPen, sp, 9, 9);
               ctx.DrawLine(PredictedPen, new(sp.X - 13, sp.Y), new(sp.X - 5, sp.Y));
               ctx.DrawLine(PredictedPen, new(sp.X + 5, sp.Y), new(sp.X + 13, sp.Y));
               ctx.DrawLine(PredictedPen, new(sp.X, sp.Y - 13), new(sp.X, sp.Y - 5));
               ctx.DrawLine(PredictedPen, new(sp.X, sp.Y + 5), new(sp.X, sp.Y + 13));
               DrawText(ctx, "~?", new(sp.X + 11, sp.Y - 16), DefaultTextBrush, true);
            }
         }

         foreach (var m in _markers)
         {
            var p = Screen(m.Pixel);
            if (!area.Inflate(24).Contains(p))
               continue;

            var isHovered = _hoveredMarkerId == m.Id || _draggingMarkerId == m.Id;
            var pen = !m.Active ? InactiveCrossPen : ActiveCrossPen;

            if (isHovered || m.IsSelected)
            {
               ctx.DrawEllipse(null, ShadowPen, p, 10, 10);
               ctx.DrawEllipse(null, isHovered ? HoverRingPen : SelectedRingPen, p, 10, 10);
            }

            var a = new Point(p.X - 7, p.Y);
            var b = new Point(p.X + 7, p.Y);
            var c = new Point(p.X, p.Y - 7);
            var d = new Point(p.X, p.Y + 7);
            ctx.DrawLine(ShadowPen, a, b);
            ctx.DrawLine(ShadowPen, c, d);
            ctx.DrawLine(pen, a, b);
            ctx.DrawLine(pen, c, d);

            var labelBrush = !m.Active
                                ? MutedTextBrush
                                : isHovered || m.IsSelected
                                   ? SelectedLabelBrush
                                   : ActiveLabelBrush;
            DrawText(ctx, m.Label, new(p.X + 10, p.Y - 17), labelBrush, true);
         }

         if (_pendingPixel is { } pending)
         {
            var p = Screen(pending);
            if (area.Inflate(24).Contains(p))
            {
               ctx.DrawEllipse(null, ShadowPen, p, 9, 9);
               ctx.DrawEllipse(null, PendingCrossPen, p, 9, 9);
               var a = new Point(p.X - 7, p.Y);
               var b = new Point(p.X + 7, p.Y);
               var c = new Point(p.X, p.Y - 7);
               var d = new Point(p.X, p.Y + 7);
               ctx.DrawLine(ShadowPen, a, b);
               ctx.DrawLine(ShadowPen, c, d);
               ctx.DrawLine(PendingCrossPen, a, b);
               ctx.DrawLine(PendingCrossPen, c, d);
               DrawText(ctx, "?", new(p.X + 10, p.Y - 17), SelectedLabelBrush, true);
            }
         }

         if (_loadingOverview || _loadingDetail || _error is not null)
         {
            var badgeText = _error is not null
                               ? _german ? "Vorschau fehlgeschlagen" : "Preview failed"
                               : _loadingOverview
                                  ? _german ? "Lade Übersicht…" : "Loading overview…"
                                  : _german
                                     ? "Schärfe wird geladen…"
                                     : "Refining detail…";
            DrawBadge(ctx, badgeText, new(8, 8));
         }
      }
   }

   private void DrawGrid(DrawingContext ctx, Rect area, RasterInfo r)
   {
      if (r.IsGeoreferenced)
      {
         DrawGeoGrid(ctx,
                     area,
                     p => r.ToMap(p),
                     m => r.FromMap(m),
                     CrsGridPen,
                     $"{(_german ? "CRS-Gitter" : "CRS Grid")} ({_gridUnit ?? "?"})");
         return;
      }

      if (_fittedReference is { IsGeoreferenced: true } refRaster && _fittedToRefPixel is not null)
      {
         // Project a local affine preview grid using the current fit
         var corners = new[] { Pixel(new(0, 0)), Pixel(new(area.Width, 0)), Pixel(new(0, area.Height)), Pixel(new(area.Width, area.Height)) };
         var mapCorners = corners.Select(c => refRaster.ToMap(_fittedToRefPixel(c))).ToArray();
         var minX = mapCorners.Min(m => m.X);
         var maxX = mapCorners.Max(m => m.X);
         var minY = mapCorners.Min(m => m.Y);
         var maxY = mapCorners.Max(m => m.Y);
         if (double.IsFinite(minX) && double.IsFinite(maxX) && double.IsFinite(minY) && double.IsFinite(maxY))
         {
            // Use pixel->map local Jacobian from center for inverse grid placement
            var step = NiceStep(Math.Max(maxX - minX, maxY - minY) / 5.0, maxX - minX, maxY - minY);
            if (step > 0)
            {
               var p0 = Pixel(new(area.Width / 2, area.Height / 2));
               var m0 = refRaster.ToMap(_fittedToRefPixel(p0));
               var mx = refRaster.ToMap(_fittedToRefPixel(new(p0.X + 1, p0.Y)));
               var my = refRaster.ToMap(_fittedToRefPixel(new(p0.X, p0.Y + 1)));
               var a11 = mx.X - m0.X;
               var a12 = my.X - m0.X;
               var a21 = mx.Y - m0.Y;
               var a22 = my.Y - m0.Y;
               var det = a11 * a22 - a12 * a21;
               if (Math.Abs(det) > 1e-18 && double.IsFinite(det))
               {
                  Point2D ApproxFromMap(Point2D map)
                  {
                     var dx = map.X - m0.X;
                     var dy = map.Y - m0.Y;
                     return new(p0.X + (a22 * dx - a12 * dy) / det, p0.Y + (-a21 * dx + a11 * dy) / det);
                  }

                  DrawGeoGridLines(ctx, area, minX, maxX, minY, maxY, step, ApproxFromMap, FittedGridPen);
                  DrawBadge(ctx, $"{(_german ? "Eingepasstes Gitter" : "Fitted Grid")} (~{_fittedUnit ?? "?"})", new(8, area.Height - 26));
                  return;
               }
            }
         }
      }

      // Fallback: native pixel grid for unreferenced raster
      var tl = Pixel(new(0, 0));
      var br = Pixel(new(area.Width, area.Height));
      var pMinX = Math.Max(0, tl.X);
      var pMaxX = Math.Min(r.Width, br.X);
      var pMinY = Math.Max(0, tl.Y);
      var pMaxY = Math.Min(r.Height, br.Y);
      var pStep = NiceStep(Math.Max(pMaxX - pMinX, pMaxY - pMinY) / 5.0, pMaxX - pMinX, pMaxY - pMinY);
      if (pStep <= 0)
         return;

      for (var x = Math.Ceiling(pMinX / pStep) * pStep; x <= pMaxX; x += pStep)
      {
         var sx = Screen(new(x, 0)).X;
         ctx.DrawLine(PixelGridPen, new(sx, 0), new(sx, area.Height));
         DrawText(ctx, FormatCoord(x, pStep), new(sx + 3, 4), MutedTextBrush, true);
      }

      for (var y = Math.Ceiling(pMinY / pStep) * pStep; y <= pMaxY; y += pStep)
      {
         var sy = Screen(new(0, y)).Y;
         ctx.DrawLine(PixelGridPen, new(0, sy), new(area.Width, sy));
         DrawText(ctx, FormatCoord(y, pStep), new(6, sy + 2), MutedTextBrush, true);
      }

      DrawBadge(ctx, _german ? "Pixel-Gitter (px)" : "Pixel Grid (px)", new(8, area.Height - 26));
   }

   private void DrawGeoGrid(DrawingContext ctx,
                            Rect area,
                            Func<Point2D, Point2D> toMap,
                            Func<Point2D, Point2D> fromMap,
                            IPen pen,
                            string badge)
   {
      var c0 = toMap(Pixel(new(0, 0)));
      var c1 = toMap(Pixel(new(area.Width, 0)));
      var c2 = toMap(Pixel(new(0, area.Height)));
      var c3 = toMap(Pixel(new(area.Width, area.Height)));

      var minX = Math.Min(Math.Min(c0.X, c1.X), Math.Min(c2.X, c3.X));
      var maxX = Math.Max(Math.Max(c0.X, c1.X), Math.Max(c2.X, c3.X));
      var minY = Math.Min(Math.Min(c0.Y, c1.Y), Math.Min(c2.Y, c3.Y));
      var maxY = Math.Max(Math.Max(c0.Y, c1.Y), Math.Max(c2.Y, c3.Y));

      var step = NiceStep(Math.Max(maxX - minX, maxY - minY) / 5.0, maxX - minX, maxY - minY);
      if (step <= 0)
         return;

      DrawGeoGridLines(ctx, area, minX, maxX, minY, maxY, step, fromMap, pen);
      DrawBadge(ctx, badge, new(8, area.Height - 26));
   }

   private void DrawGeoGridLines(DrawingContext ctx,
                                 Rect area,
                                 double minX,
                                 double maxX,
                                 double minY,
                                 double maxY,
                                 double step,
                                 Func<Point2D, Point2D> fromMap,
                                 IPen pen)
   {
      for (var gx = Math.Ceiling(minX / step) * step; gx <= maxX; gx += step)
      {
         var a = Screen(fromMap(new(gx, minY)));
         var b = Screen(fromMap(new(gx, maxY)));
         if (!IsFinite(a) || !IsFinite(b))
            continue;

         ctx.DrawLine(pen, a, b);

         var labelX = IntersectHorizontal(a, b, 4);
         if (labelX is { } lx && lx >= 40 && lx <= area.Width - 50)
            DrawText(ctx, FormatCoord(gx, step), new(lx + 3, 4), MutedTextBrush, true);
      }

      for (var gy = Math.Ceiling(minY / step) * step; gy <= maxY; gy += step)
      {
         var a = Screen(fromMap(new(minX, gy)));
         var b = Screen(fromMap(new(maxX, gy)));
         if (!IsFinite(a) || !IsFinite(b))
            continue;

         ctx.DrawLine(pen, a, b);

         var labelY = IntersectVertical(a, b, 6);
         if (labelY is { } ly && ly >= 22 && ly <= area.Height - 36)
            DrawText(ctx, FormatCoord(gy, step), new(6, ly + 2), MutedTextBrush, true);
      }
   }

   private static double? IntersectHorizontal(Point a, Point b, double y)
   {
      var dy = b.Y - a.Y;
      if (Math.Abs(dy) < 1e-6)
         return null;

      var t = (y - a.Y) / dy;
      return t is >= -0.2 and <= 1.2 ? a.X + t * (b.X - a.X) : null;
   }

   private static double? IntersectVertical(Point a, Point b, double x)
   {
      var dx = b.X - a.X;
      if (Math.Abs(dx) < 1e-6)
         return null;

      var t = (x - a.X) / dx;
      return t is >= -0.2 and <= 1.2 ? a.Y + t * (b.Y - a.Y) : null;
   }

   private static double NiceStep(double raw, double spanX, double spanY)
   {
      if (!(raw > 0) || !double.IsFinite(raw))
         return 0;

      var pow = Math.Pow(10, Math.Floor(Math.Log10(raw)));
      var frac = raw / pow;
      var mult = frac < 1.5
                    ? 1
                    : frac < 3.5
                       ? 2
                       : frac < 7.5
                          ? 5
                          : 10;
      var step = mult * pow;
      while ((spanX / step > 18 || spanY / step > 18) && double.IsFinite(step))
         step *= 2;
      return step;
   }

   private static string FormatCoord(double value, double step)
   {
      var digits = step > 0 ? Math.Clamp((int)Math.Ceiling(-Math.Log10(step)), 0, 6) : 2;
      return value.ToString($"F{digits}", CultureInfo.InvariantCulture);
   }

   private static bool IsFinite(Point p) => double.IsFinite(p.X) && double.IsFinite(p.Y);

   private static void DrawText(DrawingContext ctx, string text, Point at, IBrush brush, bool background = false)
   {
      var f = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11.5, brush);
      if (background)
         ctx.DrawRectangle(LabelBgBrush, null, new(at.X - 3, at.Y - 1, f.Width + 6, f.Height + 2), 3, 3);
      ctx.DrawText(f, at);
   }

   private static void DrawBadge(DrawingContext ctx, string text, Point at)
   {
      var f = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, DefaultTextBrush);
      var box = new Rect(at.X, at.Y, f.Width + 12, f.Height + 6);
      ctx.DrawRectangle(BadgeBgBrush, BadgeBorderPen, box, 4, 4);
      ctx.DrawText(f, new(at.X + 6, at.Y + 3));
   }

   public void Dispose()
   {
      _disposed = true;
      _overviewCts?.Cancel();
      _detailCts?.Cancel();
      _overviewBitmap?.Dispose();
      _overviewBitmap = null;
      _detailBitmap?.Dispose();
      _detailBitmap = null;
   }
}