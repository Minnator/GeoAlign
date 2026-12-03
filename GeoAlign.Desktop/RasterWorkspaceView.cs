#region

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

/// <summary>Embedded visual raster georeferencing &amp; reprojection workspace.</summary>
internal sealed class RasterWorkspaceView : UserControl, IDisposable
{
   private readonly RasterGeoreferencing _backend;

   private readonly RasterCanvas _source,
                                 _reference;

   private readonly Button _openSource = new(),
                           _openReference = new();
   
   private readonly Button _calculate = new(),
                           _export = new(),
                           _remove = new(),
                           _clearAll = new(),
                           _toggle = new(),
                           _undo = new(),
                           _cancel = new(),
                           _reset = new();

   private readonly ToggleButton _autoApply = new(),
                                 _syncViews = new(),
                                 _showGrid = new();

   private readonly ComboBox _mode = new(),
                             _model = new();

   private readonly TextBox _target = new();

   private readonly TextBlock _status = new(),
                              _sourceLabel = new(),
                              _referenceLabel = new();

   private readonly TextBlock _rmse = new(),
                              _instruction = new(),
                              _pointHeader = new();

   private readonly TextBlock _modelLabel = new(),
                              _targetLabel = new(),
                              _sourceTitle = new(),
                              _referenceTitle = new();

   private readonly ListBox _list = new();
   private readonly StackPanel _gcpControls = new();
   private readonly Border _refPanel;
   private readonly Grid _maps;

   private readonly List<Pair> _pairs = [];
   private readonly string _vrtCacheDir = Path.Combine(Path.GetTempPath(), $"GeoAlign-Vrt-{Guid.NewGuid():N}");

   private Point2D? _pending;
   private RasterFit? _fit;
   private Pair[] _fitPairs = [];
   private RasterLocalTransform? _localFit;
   private CancellationTokenSource? _operation;
   private CancellationTokenSource? _autoFitCts;
   private int _fitGeneration;

   private bool _de,
                _busy,
                _autoFitting,
                _disposed,
                _syncing,
                _reprojectionValidated;

   private int _nextId = 1;

   public RasterWorkspaceView() : this(false)
   {
   }

   private sealed class Pair(int id, RasterControlPoint point)
   {
      public int Id { get; } = id;
      public RasterControlPoint Point { get; set; } = point;
      public bool Active { get; set; } = true;
   }

   public bool IsBusy => _busy;
   private string T(string de, string en) => _de ? de : en;
   private bool Align => _mode.SelectedIndex != 1;
   private RasterModel Model => _model.SelectedIndex == 1 ? RasterModel.Polynomial2 : RasterModel.Affine;

   public RasterWorkspaceView(bool german = false)
   {
      _de = german;
      _backend = new(Path.Combine(AppContext.BaseDirectory, "proj_data"));
      _source = new(_backend, _de);
      _reference = new(_backend, _de);

      _calculate.Classes.Add("accent");
      _autoApply.Classes.Add("toolToggle");
      _syncViews.Classes.Add("toolToggle");
      _showGrid.Classes.Add("toolToggle");

      _autoApply.IsChecked = true;
      _syncViews.IsChecked = true;
      _showGrid.IsChecked = true;

      _mode.SelectedIndex = 0;
      _model.SelectedIndex = 0;
      _target.Width = 148;
      _target.Watermark = "EPSG:32632";

      _sourceLabel.TextWrapping = _referenceLabel.TextWrapping = TextWrapping.Wrap;
      _sourceLabel.Foreground = Brush.Parse("#A9B7C6");
      _referenceLabel.Foreground = Brush.Parse("#A9B7C6");
      _sourceLabel.FontSize = _referenceLabel.FontSize = 12;

      _status.TextWrapping = TextWrapping.Wrap;
      _instruction.TextWrapping = TextWrapping.Wrap;
      _instruction.FontSize = 12;
      _instruction.Foreground = Brush.Parse("#A9B7C6");
      _rmse.FontWeight = FontWeight.SemiBold;
      _rmse.Foreground = Brush.Parse("#dfdfdf");

      _gcpControls.Orientation = Orientation.Horizontal;
      _gcpControls.Spacing = 6;
      _modelLabel.VerticalAlignment = VerticalAlignment.Center;
      _modelLabel.Foreground = Brush.Parse("#cccccc");
      _gcpControls.Children.Add(_modelLabel);
      _gcpControls.Children.Add(_model);

      _targetLabel.VerticalAlignment = VerticalAlignment.Center;
      _targetLabel.Foreground = Brush.Parse("#cccccc");

      // Primary toolbar card
      var toolbar = new WrapPanel { Orientation = Orientation.Horizontal };

      void Tool(Control c)
      {
         c.Margin = new(0, 0, 8, 6);
         toolbar.Children.Add(c);
      }

      Tool(_mode);
      Tool(_gcpControls);
      Tool(_targetLabel);
      Tool(_target);
      Tool(_autoApply);
      Tool(_syncViews);
      Tool(_showGrid);
      Tool(_calculate);
      Tool(_export);
      Tool(_cancel);

      var secondaryNav = new WrapPanel { Orientation = Orientation.Horizontal };

      void Nav(Control c)
      {
         c.Margin = new(0, 0, 8, 0);
         secondaryNav.Children.Add(c);
      }

      Nav(_reset);
      Nav(_undo);
      Nav(_toggle);
      Nav(_remove);
      Nav(_clearAll);
      
      var topCard = new Border
      {
         Background = Brush.Parse("#222222"),
         BorderBrush = Brush.Parse("#454545"),
         BorderThickness = new(1),
         CornerRadius = new(6),
         Padding = new(12, 10, 12, 8),
         Margin = new(0, 0, 0, 10),
         Child = new StackPanel
         {
            Spacing = 6,
            Children =
            {
               toolbar,
               secondaryNav,
               _instruction,
            },
         },
      };

      _maps = new() { ColumnDefinitions = new("*,10,*") };
      var sourcePanel = MakePanel(_sourceTitle, _openSource, _sourceLabel, _source);
      _refPanel = MakePanel(_referenceTitle, _openReference, _referenceLabel, _reference);
      Grid.SetColumn(sourcePanel, 0);
      Grid.SetColumn(_refPanel, 2);
      _maps.Children.Add(sourcePanel);
      _maps.Children.Add(_refPanel);

      _list.Height = 128;
      _list.Background = Brush.Parse("#1c1c1c");
      _list.BorderBrush = Brush.Parse("#454545");
      _list.BorderThickness = new(1);
      _list.CornerRadius = new(5);
      _list.FontFamily = new("Consolas, Menlo, monospace");
      _list.FontSize = 12;

      _pointHeader.FontSize = 12;
      _pointHeader.Foreground = Brush.Parse("#A9B7C6");

      var footerCard = new Border
      {
         Background = Brush.Parse("#222222"),
         BorderBrush = Brush.Parse("#454545"),
         BorderThickness = new(1),
         CornerRadius = new(6),
         Padding = new(12, 8),
         Margin = new(0, 10, 0, 0),
         Child = new StackPanel
         {
            Spacing = 6,
            Children =
            {
               _pointHeader,
               _list,
               new Grid { ColumnDefinitions = new("*,Auto"), Children = { _status, WithColumn(_rmse, 1) } },
            },
         },
      };

      var layout = new DockPanel { LastChildFill = true };
      DockPanel.SetDock(topCard, Dock.Top);
      DockPanel.SetDock(footerCard, Dock.Bottom);
      layout.Children.Add(topCard);
      layout.Children.Add(footerCard);
      layout.Children.Add(_maps);
      Content = layout;

      WireEvents();
      ApplyLanguage();
      SetStatus(T("Für Rasterfunktionen werden GDAL-Werkzeuge benötigt. Punkte können gezogen werden.",
                  "Raster operations require GDAL tools. Drag placed control points to refine them."));
      Refresh();
   }

   private static Control WithColumn(Control c, int col)
   {
      Grid.SetColumn(c, col);
      return c;
   }

   private static Border MakePanel(TextBlock titleBlock, Button open, TextBlock details, RasterCanvas canvas)
   {
      titleBlock.FontWeight = FontWeight.SemiBold;
      titleBlock.FontSize = 11;
      titleBlock.Foreground = Brush.Parse("#A9B7C6");

      var header = new DockPanel { LastChildFill = true, Margin = new(10, 8) };
      DockPanel.SetDock(open, Dock.Right);
      open.VerticalAlignment = VerticalAlignment.Center;
      open.Margin = new(8, 0, 0, 0);
      header.Children.Add(open);

      var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
      labels.Children.Add(titleBlock);
      labels.Children.Add(details);
      header.Children.Add(labels);

      var headerBorder = new Border
      {
         Background = Brush.Parse("#222222"),
         BorderBrush = Brush.Parse("#454545"),
         BorderThickness = new(0, 0, 0, 1),
         Child = header,
      };

      var dock = new DockPanel { LastChildFill = true };
      DockPanel.SetDock(headerBorder, Dock.Top);
      dock.Children.Add(headerBorder);
      dock.Children.Add(canvas);

      return new()
      {
         Background = Brush.Parse("#1c1c1c"),
         BorderBrush = Brush.Parse("#454545"),
         BorderThickness = new(1),
         CornerRadius = new(6),
         ClipToBounds = true,
         Child = dock,
      };
   }

   private void WireEvents()
   {
      _openSource.Click += async (_, _) => await OpenAsync(true);
      _openReference.Click += async (_, _) => await OpenAsync(false);
      _calculate.Click += async (_, _) => await CalculateAsync();
      _export.Click += async (_, _) => await ExportAsync();
      _cancel.Click += (_, _) => _operation?.Cancel();
      _reset.Click += (_, _) =>
      {
         _source.Reset(false);
         _reference.Reset(false);
      };

      _autoApply.IsCheckedChanged += (_, _) =>
      {
         if (_autoApply.IsChecked == true)
            ScheduleAutoFit();
         Refresh();
      };
      _syncViews.IsCheckedChanged += (_, _) => Refresh();
      _showGrid.IsCheckedChanged += (_, _) => UpdateGridOptions();

      _mode.SelectionChanged += (_, _) =>
      {
         _pending = null;
         InvalidateFit();
         if (!Align && _source.Raster?.Epsg is { } epsg)
            _target.Text = epsg;
         else if (Align)
            SetTargetFromReference();
         OnControlPointsChanged(true);
      };
      _model.SelectionChanged += (_, _) => OnControlPointsChanged(true);
      _target.TextChanged += (_, _) => OnControlPointsChanged(true);
      
      _clearAll.Click += (_, _) =>
      {
         ClearPairs();
         UpdateGridOptions();
         Refresh();
         SetStatus(T("Alle Passpunkte entfernt.", "All control points cleared."));
      };

      _source.PixelSelected += p =>
      {
         if (_busy || !Align || _pairs.Count >= 128 || _reference.Raster?.IsGeoreferenced != true)
            return;

         _pending = p;
         Refresh();
      };
      _reference.PixelSelected += p =>
      {
         if (_busy || !Align || _pending is not { } s)
            return;

         _pairs.Add(new(_nextId++, new(s, p)));
         _pending = null;
         OnControlPointsChanged(true);
      };

      _source.MarkerSelected += SelectPairById;
      _reference.MarkerSelected += SelectPairById;

      _source.MarkerMoving += (id, px) => UpdatePairPoint(id, true, px, false);
      _reference.MarkerMoving += (id, px) => UpdatePairPoint(id, false, px, false);

      _source.MarkerMoved += (id, px) => UpdatePairPoint(id, true, px, true);
      _reference.MarkerMoved += (id, px) => UpdatePairPoint(id, false, px, true);

      _source.ViewportChanged += v => SyncFrom(_source, _reference, v, true);
      _reference.ViewportChanged += v => SyncFrom(_reference, _source, v, false);

      _source.PreviewFailed += msg => SetStatus(msg, true);
      _reference.PreviewFailed += msg => SetStatus(msg, true);

      _remove.Click += (_, _) =>
      {
         if (_list.SelectedIndex is var i && i >= 0 && i < _pairs.Count)
         {
            _pairs.RemoveAt(i);
            OnControlPointsChanged(true);
         }
      };
      _toggle.Click += (_, _) =>
      {
         if (_list.SelectedIndex is var i && i >= 0 && i < _pairs.Count)
         {
            _pairs[i].Active = !_pairs[i].Active;
            OnControlPointsChanged(true);
         }
      };
      _undo.Click += (_, _) =>
      {
         if (_pending is not null)
            _pending = null;
         else if (_pairs.Count > 0)
            _pairs.RemoveAt(_pairs.Count - 1);
         OnControlPointsChanged(true);
      };

      _list.SelectionChanged += (_, _) => Refresh();
      _list.DoubleTapped += (_, _) => CenterOnSelectedPair();
   }

   public void SetLanguage(bool german)
   {
      if (_de == german)
         return;

      _de = german;
      _source.SetLanguage(german);
      _reference.SetLanguage(german);
      ApplyLanguage();
      UpdateGridOptions();
      Refresh();
   }

   private void ApplyLanguage()
   {
      var modeIndex = Math.Max(0, _mode.SelectedIndex);
      var modelIndex = Math.Max(0, _model.SelectedIndex);

      _sourceTitle.Text = T("QUELLE", "SOURCE");
      _referenceTitle.Text = T("REFERENZ", "REFERENCE");
      _openSource.Content = T("Quelle öffnen…", "Open source…");
      _openReference.Content = T("Referenz öffnen…", "Open reference…");
      _calculate.Content = T("Berechnen", "Calculate");
      _export.Content = T("GeoTIFF exportieren…", "Export GeoTIFF…");
      _remove.Content = T("Punkt löschen", "Remove point");
      _toggle.Content = T("Aktiv / inaktiv", "Enable / disable");
      _undo.Content = T("Letzten Klick zurück", "Undo last click");
      _cancel.Content = T("Abbrechen", "Cancel");
      _reset.Content = T("Ansichten zurücksetzen", "Reset views");
      _autoApply.Content = T("Auto-Anwenden", "Auto-apply");
      _syncViews.Content = T("Ansichten koppeln", "Sync views");
      _showGrid.Content = T("Koordinatengitter", "Coord grid");
      _modelLabel.Text = T("Modell:", "Model:");
      _targetLabel.Text = T("Ziel-CRS:", "Target CRS:");
      _clearAll.Content = T("Alle Punkte löschen", "Clear all points");

      _mode.ItemsSource = new[] { T("Georeferenzieren", "Georeference"), T("Raster umprojizieren", "Reproject raster") };
      _mode.SelectedIndex = modeIndex;
      _model.ItemsSource = new[] { T("Affin (≥5 Punkte)", "Affine (≥5 points)"), T("Polynomial 2 (≥7 Punkte)", "Polynomial 2 (≥7 points)") };
      _model.SelectedIndex = modelIndex;

      if (_source.Raster is null)
         _sourceLabel.Text = T("Keine Quelle geladen", "No source loaded");
      if (_reference.Raster is null)
         _referenceLabel.Text = T("Keine Referenz geladen", "No reference loaded");
      _pointHeader.Text = T("Passpunkte · Quelle (Pixel) → Referenz (Kartenkoordinaten) · Restklaffung (Doppelklick zum Zentrieren)",
                            "Control points · Source (pixel) → Reference (map coords) · Residual (double-click to center)");
   }

   private void SetStatus(string message, bool error = false, bool success = false)
   {
      if (_disposed)
         return;

      _status.Text = message.Length > 550 ? message[..550] + "…" : message;
      _status.Foreground = Brush.Parse(error
                                          ? "#E06666"
                                          : success
                                             ? "#528d57"
                                             : "#cccccc");
   }

   private void InvalidateFit()
   {
      _fitGeneration++;
      _autoFitCts?.Cancel();
      _fit = null;
      _fitPairs = [];
      _reprojectionValidated = false;
   }

   private void ClearPairs()
   {
      _pending = null;
      _pairs.Clear();
      _nextId = 1;
      _localFit = null;
      InvalidateFit();
   }

   private void SetTargetFromReference() => _target.Text = _reference.Raster?.Epsg ?? "";

   private string? EffectiveTarget() => !string.IsNullOrWhiteSpace(_target.Text)
                                           ? _target.Text.Trim()
                                           : Align
                                              ? _reference.Raster?.Wkt
                                              : null;

   private string Unit(RasterInfo? raster = null)
   {
      var r = raster ?? _reference.Raster;
      if (r?.Wkt is null)
         return T("Einheit unbekannt", "unit unknown");

      try
      {
         return CrsMetadata.GetCoordinateUnit(r.Wkt, Path.Combine(AppContext.BaseDirectory, "proj_data"))?.Symbol ?? T("Einheit unbekannt", "unit unknown");
      }
      catch
      {
         return T("Einheit unbekannt", "unit unknown");
      }
   }

   private static string F(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

   private void SelectPairById(int id)
   {
      var idx = _pairs.FindIndex(p => p.Id == id);
      if (idx >= 0 && _list.SelectedIndex != idx)
         _list.SelectedIndex = idx;
   }

   private void CenterOnSelectedPair()
   {
      if (_list.SelectedIndex is var idx && idx >= 0 && idx < _pairs.Count)
      {
         var p = _pairs[idx];
         _source.CenterOn(p.Point.SourcePixel);
         _reference.CenterOn(p.Point.ReferencePixel);
      }
   }

   private void UpdatePairPoint(int id, bool isSource, Point2D px, bool final)
   {
      var idx = _pairs.FindIndex(p => p.Id == id);
      if (idx < 0)
         return;

      var pair = _pairs[idx];
      pair.Point = isSource
                      ? new(px, pair.Point.ReferencePixel)
                      : new RasterControlPoint(pair.Point.SourcePixel, px);

      if (final)
         OnControlPointsChanged(true);
      else
      {
         _localFit = RasterLocalTransform.TryFit(_pairs.Where(p => p.Active).Select(p => p.Point).ToArray(), Model);
         UpdateGridOptions();
         Refresh(false);
      }
   }

   private void OnControlPointsChanged(bool runAutoFit)
   {
      InvalidateFit();
      var activePoints = _pairs.Where(p => p.Active).Select(p => p.Point).ToArray();
      _localFit = RasterLocalTransform.TryFit(activePoints, Model);
      UpdateGridOptions();
      Refresh();
      if (runAutoFit && _autoApply.IsChecked == true)
         ScheduleAutoFit();
   }

   private void UpdateGridOptions()
   {
      var show = _showGrid.IsChecked == true;
      var srcUnit = _source.Raster?.IsGeoreferenced == true ? Unit(_source.Raster) : null;
      var refUnit = _reference.Raster?.IsGeoreferenced == true ? Unit(_reference.Raster) : null;

      _source.SetGridOptions(show,
                             srcUnit,
                             _reference.Raster,
                             _localFit is not null ? p => _localFit.Forward(p) : null,
                             refUnit);
      _reference.SetGridOptions(show, refUnit);
   }

   private void SyncFrom(RasterCanvas leader,
                         RasterCanvas follower,
                         ViewportChange v,
                         bool sourceIsLeader)
   {
      if (_syncing || _syncViews.IsChecked != true || !Align)
         return;
      if (leader.Raster is null || follower.Raster is null)
         return;

      _syncing = true;
      try
      {
         var (_, _, _, leaderScale, _) = leader.GetViewport();
         var (_, _, _, _, followerBaseScale) = follower.GetViewport();
         if (leaderScale <= 0 || followerBaseScale <= 0)
            return;

         if (_localFit is not null)
         {
            var targetCenter = sourceIsLeader ? _localFit.Forward(new(v.Cx, v.Cy)) : _localFit.Inverse(new(v.Cx, v.Cy));
            var pixelScaleRatio = sourceIsLeader ? _localFit.ForwardScaleAt(new(v.Cx, v.Cy)) : _localFit.InverseScaleAt(new(v.Cx, v.Cy));
            var desiredFollowerScale = leaderScale / pixelScaleRatio;
            var targetZoom = desiredFollowerScale / followerBaseScale;
            if (double.IsFinite(targetCenter.X) && double.IsFinite(targetCenter.Y) && double.IsFinite(targetZoom))
            {
               follower.SetViewport(targetCenter.X, targetCenter.Y, targetZoom);
               return;
            }
         }

         if (leader.Raster.IsGeoreferenced &&
             follower.Raster.IsGeoreferenced &&
             leader.Raster.Epsg is not null &&
             leader.Raster.Epsg == follower.Raster.Epsg)
         {
            var map = leader.Raster.ToMap(new(v.Cx, v.Cy));
            var targetCenter = follower.Raster.FromMap(map);
            var p0 = follower.Raster.FromMap(leader.Raster.ToMap(new(v.Cx, v.Cy)));
            var p1 = follower.Raster.FromMap(leader.Raster.ToMap(new(v.Cx + 1, v.Cy)));
            var p2 = follower.Raster.FromMap(leader.Raster.ToMap(new(v.Cx, v.Cy + 1)));
            var ratio = Math.Sqrt(Math.Abs((p1.X - p0.X) * (p2.Y - p0.Y) - (p1.Y - p0.Y) * (p2.X - p0.X)));
            var targetZoom = ratio > 1e-6 ? leaderScale / ratio / followerBaseScale : v.Zoom;
            follower.SetViewport(targetCenter.X, targetCenter.Y, targetZoom);
            return;
         }

         follower.ApplyRelativeViewportDelta(v.DeltaScreenX, v.DeltaScreenY, v.ZoomRatio);
      }
      finally
      {
         _syncing = false;
      }
   }

   private async void ScheduleAutoFit()
   {
      if (_disposed || _busy || !Align)
         return;
      if (_source.Raster is not { } s || _reference.Raster is not { } r)
         return;

      var active = _pairs.Where(p => p.Active).ToArray();
      var minPoints = Model == RasterModel.Affine ? 5 : 7;
      if (active.Length < minPoints)
         return;

      var target = EffectiveTarget();
      if (string.IsNullOrWhiteSpace(target))
         return;
      if (!string.IsNullOrWhiteSpace(_target.Text) &&
          (!target.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) || !int.TryParse(target.AsSpan(5), out var code) || code <= 0))
         return;

      _autoFitCts?.Cancel();
      var cts = new CancellationTokenSource();
      _autoFitCts = cts;
      var generation = _fitGeneration;
      _autoFitting = true;
      Refresh(false);

      try
      {
         await Task.Delay(150, cts.Token);
         if (CrsMetadata.GetCoordinateUnit(target, Path.Combine(AppContext.BaseDirectory, "proj_data")) is null)
            return;

         var fit = await _backend.FitAsync(s, r, active.Select(p => p.Point).ToArray(), Model, cts.Token);
         if (_disposed || cts.IsCancellationRequested || generation != _fitGeneration)
            return;

         _fitPairs = active;
         _fit = fit;
         SetStatus(T("Automatisch berechnet. Punkte können weiter verschoben oder ergänzt werden.",
                     "Auto-calculated. Continue placing or dragging points to refine."),
                   success: true);
      }
      catch (OperationCanceledException) when (cts.IsCancellationRequested)
      {
      }
      catch (Exception ex)
      {
         if (!_disposed && generation == _fitGeneration)
            SetStatus(ex.GetBaseException().Message, true);
      }
      finally
      {
         if (ReferenceEquals(_autoFitCts, cts))
         {
            _autoFitCts = null;
            _autoFitting = false;
            if (!_disposed)
               Refresh();
         }

         cts.Dispose();
      }
   }

   private void Refresh(bool updateListItems = true)
   {
      _refPanel.IsVisible = Align;
      Grid.SetColumnSpan(_maps.Children[0], Align ? 1 : 3);
      _gcpControls.IsVisible = Align;
      _list.IsVisible = Align;
      _pointHeader.IsVisible = Align;
      _rmse.IsVisible = Align;

      _source.CanSelect = Align && !_busy;
      _reference.CanSelect = Align && !_busy && _pending is not null;
      _source.CanEditMarkers = Align && !_busy;
      _reference.CanEditMarkers = Align && !_busy;

      _instruction.Text = !Align
                             ? T("Georeferenziertes TIFF öffnen, Ziel-EPSG angeben und berechnen/exportieren.",
                                 "Open a georeferenced TIFF, enter the target EPSG and calculate/export.")
                             : _pending is not null
                                ? T("Rechts in der Referenz die passende Stelle anklicken (blaues ~? zeigt die geschätzte Position). Vorhandene Punkte sind ziehbar.",
                                    "Click the matching location in the reference on the right (blue ~? shows the predicted position). Drag existing points to move.")
                                : T("Links Punkt anklicken → rechts zuordnen. Vorhandene Punkte bei Verschiebe-Cursor ziehen · Mausrad: Zoom · Ziehen: Verschieben.",
                                    "Click left → match right. Drag existing points when move cursor appears · Scroll: zoom · Drag canvas: pan.");

      var selectedIdx = _list.SelectedIndex;
      var selectedId = selectedIdx >= 0 && selectedIdx < _pairs.Count ? _pairs[selectedIdx].Id : -1;

      var srcMarkers = _pairs.Select(p => new RasterMarker(p.Id, p.Point.SourcePixel, p.Id.ToString(), p.Active, p.Id == selectedId)).ToArray();
      var refMarkers = _pairs.Select(p => new RasterMarker(p.Id, p.Point.ReferencePixel, p.Id.ToString(), p.Active, p.Id == selectedId)).ToArray();

      Point2D? predictedRef = _pending is { } pend && _localFit is not null ? _localFit.Forward(pend) : null;
      _source.SetMarkers(srcMarkers, _pending);
      _reference.SetMarkers(refMarkers, predictedPixel: predictedRef);

      var unit = _fit is not null ? Unit() : "";
      if (updateListItems)
      {
         _list.ItemsSource = _pairs.Select(p =>
                                    {
                                       var mp = _reference.Raster is { IsGeoreferenced: true } refR
                                                   ? refR.ToMap(p.Point.ReferencePixel)
                                                   : p.Point.ReferencePixel;
                                       var index = Array.IndexOf(_fitPairs, p);
                                       var residual = _fit is not null && index >= 0 ? F(_fit.Residuals[index]) + " " + unit : "—";
                                       return
                                          $"{(p.Active ? "[✓]" : "[–]")} {p.Id:00}   {p.Point.SourcePixel.X:0.00}, {p.Point.SourcePixel.Y:0.00}  →  {mp.X:0.00}, {mp.Y:0.00}   |   {residual}";
                                    })
                                   .ToArray();
         if (selectedIdx >= 0 && selectedIdx < _pairs.Count)
            _list.SelectedIndex = selectedIdx;
      }

      var minPts = Model == RasterModel.Affine ? 5 : 7;
      var activeCount = _pairs.Count(p => p.Active);
      _rmse.Text = _autoFitting
                      ? T("RMSE: wird berechnet…", "RMSE: calculating…")
                      : _fit is not null
                         ? $"RMSE: {F(_fit.Rmse)} {unit} · {_fitPairs.Length} {T("aktive Passpunkte", "active points")}"
                         : $"{activeCount} / {minPts} {T("aktive Passpunkte", "active points")} · RMSE: —";

      UpdateButtons();
   }

   private void UpdateButtons()
   {
      _openSource.IsEnabled = !_busy;
      _openReference.IsEnabled = !_busy && Align;
      _mode.IsEnabled = !_busy;
      _model.IsEnabled = !_busy;
      _target.IsEnabled = !_busy;
      _autoApply.IsVisible = _syncViews.IsVisible = Align;
      _calculate.IsEnabled = !_busy && _pending is null && _source.Raster is not null && (!Align || _reference.Raster is not null);
      _export.IsEnabled = !_busy && _pending is null && (Align ? _fit is not null : _reprojectionValidated) && EffectiveTarget() is not null;
      _remove.IsEnabled = _toggle.IsEnabled = !_busy && Align && _list.SelectedIndex >= 0;
      _undo.IsEnabled = !_busy && Align && (_pending is not null || _pairs.Count > 0);
      _cancel.IsEnabled = _busy;
      _undo.IsVisible = _toggle.IsVisible = _remove.IsVisible = Align;
      _clearAll.IsEnabled = !_busy && Align && (_pending is not null || _pairs.Count > 0);
      _undo.IsVisible = _toggle.IsVisible = _remove.IsVisible = _clearAll.IsVisible = Align;
   }

   private async Task RunAsync(Func<CancellationToken, Task> action)
   {
      if (_busy || _disposed)
         return;

      _autoFitCts?.Cancel();
      _busy = true;
      _operation = new();
      Refresh();
      try
      {
         await action(_operation.Token);
      }
      catch (OperationCanceledException)
      {
         SetStatus(T("Abgebrochen.", "Cancelled."));
      }
      catch (Exception ex)
      {
         var message = ex.InnerException is System.ComponentModel.Win32Exception
                          ? ex.Message
                          : ex.GetBaseException().Message;
         SetStatus(message, error: true);
      }
      finally
      {
         _operation.Dispose();
         _operation = null;
         _busy = false;
         if (!_disposed)
            Refresh();
      }
   }

   private static readonly FilePickerFileType Tiff = new("TIFF / GeoTIFF") { Patterns = ["*.tif", "*.tiff", "*.TIF", "*.TIFF"] };

   private async Task OpenAsync(bool source)
   {
      if (_busy)
         return;

      var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
      if (storage is null)
         return;

      IReadOnlyList<IStorageFile> files;
      try
      {
         files = await storage.OpenFilePickerAsync(new()
         {
            Title = source
                       ? T("Quellraster öffnen", "Open source raster")
                       : T("Referenzraster öffnen", "Open reference raster"),
            AllowMultiple = false,
            FileTypeFilter = [Tiff],
         });
      }
      catch (Exception ex)
      {
         SetStatus(ex.GetBaseException().Message, true);
         return;
      }

      var path = files.FirstOrDefault()?.TryGetLocalPath();
      if (path is null)
         return;

      await RunAsync(async token =>
      {
         SetStatus(T("Rastermetadaten werden gelesen…", "Reading raster metadata…"));
         var r = await _backend.ReadAsync(path, token);
         if (!source && !r.IsGeoreferenced)
         {
            throw new InvalidDataException(T("Referenzraster benötigt ein CRS und eine gültige Georeferenzierung.",
                                             "Reference raster needs a CRS and valid georeferencing."));
         }

         if (!source)
            _ = CrsMetadata.GetCoordinateUnit(r.Wkt, Path.Combine(AppContext.BaseDirectory, "proj_data"));

         var vrt = await _backend.PrepareColorTableVrtAsync(r, _vrtCacheDir, token);
         ClearPairs();
         _reprojectionValidated = false;
         var desc =
            $"{Path.GetFileName(r.Path)} · {r.Width} × {r.Height} · {r.Epsg ?? (r.Wkt is not null ? T("CRS definiert", "CRS defined") : T("Nicht georeferenziert", "Unreferenced"))}";
         if (source)
         {
            _source.SetRaster(r, vrt);
            _sourceLabel.Text = desc;
            if (!Align)
               _target.Text = r.Epsg ?? "";
         }
         else
         {
            _reference.SetRaster(r, vrt);
            _referenceLabel.Text = desc;
            SetTargetFromReference();
         }

         UpdateGridOptions();
         SetStatus(T("Raster geladen. Passpunkte links anklicken und rechts zuordnen.",
                     "Raster loaded. Click control points on the left and match them on the right."),
                   success: true);
      });
   }

   private async Task CalculateAsync()
   {
      InvalidateFit();
      await RunAsync(async token =>
      {
         var s = _source.Raster ?? throw new InvalidOperationException("Load a source raster.");
         var target = EffectiveTarget() ?? throw new InvalidOperationException(T("Ziel-CRS fehlt.", "Target CRS is missing."));
         if (!string.IsNullOrWhiteSpace(_target.Text) &&
             (!target.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) || !int.TryParse(target.AsSpan(5), out var code) || code <= 0))
            throw new InvalidDataException(T("Ziel-CRS als EPSG:Nummer eingeben.", "Enter target CRS as EPSG:number."));

         if (!Align)
         {
            if (!s.IsGeoreferenced)
               throw new InvalidOperationException(T("Das Quellraster ist nicht georeferenziert.", "Source raster is not georeferenced."));
            if (CrsMetadata.GetCoordinateUnit(target, Path.Combine(AppContext.BaseDirectory, "proj_data")) is null)
               throw new InvalidDataException("Unsupported target CRS.");

            _reprojectionValidated = true;
            SetStatus(T("CRS geprüft. Bereit zum Umprojizieren und Exportieren.", "CRS validated. Ready to reproject and export."), success: true);
            return;
         }

         var r = _reference.Raster ?? throw new InvalidOperationException("Load a reference raster.");
         if (CrsMetadata.GetCoordinateUnit(target, Path.Combine(AppContext.BaseDirectory, "proj_data")) is null)
            throw new InvalidDataException("Unsupported target CRS.");

         var active = _pairs.Where(p => p.Active).ToArray();
         SetStatus(T("Transformation wird berechnet…", "Calculating transformation…"));
         var fit = await _backend.FitAsync(s, r, active.Select(p => p.Point).ToArray(), Model, token);
         _fitPairs = active;
         _fit = fit;
         SetStatus(T("Berechnet. RMSE bezieht sich auf das Referenz-CRS.", "Calculated. RMSE uses reference CRS units."), success: true);
      });
   }

   private async Task ExportAsync()
   {
      if (_busy)
         return;

      var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
      if (storage is null)
         return;

      IStorageFile? file;
      try
      {
         file = await storage.SaveFilePickerAsync(new()
         {
            Title = T("GeoTIFF speichern", "Save GeoTIFF"),
            SuggestedFileName = "Georeferenced.tif",
            DefaultExtension = "tif",
            FileTypeChoices = [Tiff],
         });
      }
      catch (Exception ex)
      {
         SetStatus(ex.GetBaseException().Message, true);
         return;
      }

      var path = file?.TryGetLocalPath();
      if (path is null)
         return;

      await RunAsync(async token =>
      {
         var s = _source.Raster ?? throw new InvalidOperationException("Load a source raster.");
         var target = EffectiveTarget() ?? throw new InvalidOperationException("Target CRS is missing.");
         if ((Align && _fit is null) || (!Align && !_reprojectionValidated))
            throw new InvalidOperationException("Calculate first.");

         SetStatus(T("GeoTIFF wird erstellt…", "Creating GeoTIFF…"));
         await _backend.ExportAsync(s,
                                    path,
                                    target,
                                    Align ? _reference.Raster : null,
                                    Align ? _fitPairs.Select(p => p.Point).ToArray() : null,
                                    Model,
                                    token);
         SetStatus(T($"Gespeichert: {path}", $"Saved: {path}"), success: true);
      });
   }

   public void CancelOperations()
   {
      if (_busy)
      {
         SetStatus(T("Vorgang wird abgebrochen. Danach Fenster schließen.",
                     "Cancelling operation. Close the window afterwards."));
      }

      _operation?.Cancel();
   }

   public void Dispose()
   {
      if (_disposed)
         return;

      _disposed = true;
      _autoFitCts?.Cancel();
      _autoFitCts?.Dispose();
      _operation?.Cancel();
      _source.Dispose();
      _reference.Dispose();
      try
      {
         if (Directory.Exists(_vrtCacheDir))
            Directory.Delete(_vrtCacheDir, true);
      }
      catch (IOException)
      {
      }
      catch (UnauthorizedAccessException)
      {
      }
   }
}