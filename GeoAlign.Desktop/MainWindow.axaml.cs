#region

using System.Buffers;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

public sealed partial class MainWindow : Window
{
   private static readonly FilePickerFileType[] GeoFileTypes =
   [
      new("Coordinate Files") { Patterns = ["*.csv", "*.txt", "*.geojson", "*.shp", "*.shx", "*.tsv", "*.xyz"] }, FilePickerFileTypes.All,
   ];

   private List<NamedPoint> _sourcePoints = [];
   private List<NamedPoint> _referencePoints = [];
   private Transform2D? _lastTransform;

   public MainWindow()
   {
      InitializeComponent();
   }

   private string? _sourceFilePath;

   private static List<NamedPoint> ReadDataset(string path) =>
      Path.GetExtension(path).ToLowerInvariant() switch
      {
         ".geojson" => GeoJsonIo.ReadPointFeatures(path),
         ".shp" => ShapefileIo.ReadPointRecords(path),
         ".gpx" => GpxKmlIo.ReadGpxPoints(path),
         ".kml" => GpxKmlIo.ReadKmlPoints(path),
         ".gpkg" => GeoPackageIo.ReadPointFeatures(path),
         _ => CsvCoordinateIo.ReadCsv(path),
      };
   private MainViewModel Vm => (MainViewModel)DataContext!;

   private bool ShouldReproject => Vm.SourceCrs != "None" &&
                                   Vm.TargetCrs != "None" &&
                                   !string.Equals(Vm.SourceCrs, Vm.TargetCrs, StringComparison.OrdinalIgnoreCase);

   private static string ProjDataDir => Path.Combine(AppContext.BaseDirectory, "proj_data");

   private void PairFixPoints()
   {
      Vm.FixPoints.Clear();
      if (_sourcePoints.Count == 0 || _referencePoints.Count == 0)
         return;

      var refLookup = new Dictionary<string, Point2D>(_referencePoints.Count, StringComparer.OrdinalIgnoreCase);
      foreach (var pt in _referencePoints)
         refLookup[pt.Id] = pt.Coordinates;

      foreach (var src in _sourcePoints)
         if (refLookup.TryGetValue(src.Id, out var tgt))
         {
            Vm.FixPoints.Add(new()
            {
               Id = src.Id,
               SourceX = src.Coordinates.X,
               SourceY = src.Coordinates.Y,
               TargetX = tgt.X,
               TargetY = tgt.Y,
            });
         }
   }

   private void OnCalculateClick(object? sender, RoutedEventArgs e)
   {
      var enabledRows = new List<FixPointRow>(Vm.FixPoints.Count);
      foreach (var row in Vm.FixPoints)
      {
         row.Residual = 0;
         if (row.IsEnabled)
            enabledRows.Add(row);
      }

      var count = enabledRows.Count;
      var srcBuf = ArrayPool<Point2D>.Shared.Rent(count);
      var tgtBuf = ArrayPool<Point2D>.Shared.Rent(count);
      var resBuf = ArrayPool<double>.Shared.Rent(count);

      try
      {
         var srcSpan = srcBuf.AsSpan(0, count);
         var tgtSpan = tgtBuf.AsSpan(0, count);
         var resSpan = resBuf.AsSpan(0, count);

         for (var i = 0; i < count; i++)
         {
            srcSpan[i] = new(enabledRows[i].SourceX, enabledRows[i].SourceY);
            tgtSpan[i] = new(enabledRows[i].TargetX, enabledRows[i].TargetY);
         }

         if (ShouldReproject)
         {
            using var proj = ProjTransform.Create(Vm.SourceCrs, Vm.TargetCrs, ProjDataDir);
            proj.TransformInPlace(srcSpan);
         }

         _lastTransform = AlignmentSolver.Solve(srcSpan, tgtSpan, Vm.SelectedModel, resSpan, out var rmse);

         for (var i = 0; i < count; i++)
            enabledRows[i].Residual = resSpan[i];

         Vm.RmseText = $"RMSE: {rmse:F4} m";
         Vm.StatusText = $"Solved {Vm.SelectedModel} using {count} fix points.";
      }
      catch (Exception ex)
      {
         _lastTransform = null;
         Vm.RmseText = "RMSE: --";
         Vm.StatusText = $"Error: {ex.GetBaseException().Message}";
      }
      finally
      {
         ArrayPool<Point2D>.Shared.Return(srcBuf);
         ArrayPool<Point2D>.Shared.Return(tgtBuf);
         ArrayPool<double>.Shared.Return(resBuf);
      }
   }

   private async void OnOpenSourceClick(object? sender, RoutedEventArgs e)
   {
      try
      {
         var path = await PickFileAsync("Select Source Dataset");
         if (path is null)
            return;

         var points = ReadDataset(path);

         _sourceFilePath = path;
         _sourcePoints = points;
         _lastTransform = null;
         PairFixPoints();

         Vm.SourceFileName = Path.GetFileName(path);
         Vm.SourceFileDetails = $"{_sourcePoints.Count} points loaded";
         Vm.StatusText = $"Loaded {_sourcePoints.Count} source points. Paired {Vm.FixPoints.Count} fix points.";
      }
      catch (Exception ex)
      {
         Vm.StatusText = $"Import failed: {ex.GetBaseException().Message}";
      }
   }

   private async void OnOpenReferenceClick(object? sender, RoutedEventArgs e)
   {
      try
      {
         var path = await PickFileAsync("Select Reference Dataset");
         if (path is null)
            return;

         _referencePoints = ReadDataset(path);
         _lastTransform = null;
         PairFixPoints();

         Vm.ReferenceFileName = Path.GetFileName(path);
         Vm.ReferenceFileDetails = $"{_referencePoints.Count} control points loaded";
         Vm.StatusText = $"Loaded {_referencePoints.Count} reference points. Paired {Vm.FixPoints.Count} fix points.";
      }
      catch (Exception ex)
      {
         Vm.StatusText = $"Import failed: {ex.GetBaseException().Message}";
      }
   }

   private async void OnExportClick(object? sender, RoutedEventArgs e)
   {
      if (_lastTransform is null || _sourcePoints.Count == 0 || _sourceFilePath is null)
      {
         Vm.StatusText = "Run Calculate before exporting.";
         return;
      }

      var srcExt = Path.GetExtension(_sourceFilePath).TrimStart('.');
      var file = await StorageProvider.SaveFilePickerAsync(new()
      {
         Title = "Export Aligned Dataset",
         DefaultExtension = string.IsNullOrEmpty(srcExt) ? "csv" : srcExt,
         FileTypeChoices = GeoFileTypes,
      });

      var path = file?.TryGetLocalPath();
      if (path is null)
         return;
      var transform = _lastTransform.Value;
      var hasProj = ShouldReproject;
      ProjTransform proj = default;

      try
      {
         if (hasProj)
            proj = ProjTransform.Create(
               Vm.SourceCrs, Vm.TargetCrs, ProjDataDir);

         var outExt = Path.GetExtension(path).ToLowerInvariant();

         if (outExt == ".geojson" && _sourceFilePath.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase))
         {
            GeoJsonIo.TransformFile(_sourceFilePath, path, ApplyPipeline);
            Vm.StatusText = $"Exported aligned GeoJSON to {Path.GetFileName(path)}.";
            return;
         }

         if (outExt == ".shp" && _sourceFilePath.EndsWith(".shp", StringComparison.OrdinalIgnoreCase))
         {
            ShapefileIo.TransformFile(_sourceFilePath, path, ApplyPipeline);
            Vm.StatusText = $"Exported aligned Shapefile to {Path.GetFileName(path)}.";
            return;
         }
         
         if (outExt == ".gpkg" && _sourceFilePath.EndsWith(".gpkg", StringComparison.OrdinalIgnoreCase))
         {
            GeoPackageIo.TransformFile(_sourceFilePath, path, ApplyPipeline);
            Vm.StatusText = $"Exported aligned GeoPackage to {Path.GetFileName(path)}.";
            return;
         }
         
         if (outExt == ".gpx" && _sourceFilePath.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase))
         {
            GpxKmlIo.TransformGpxFile(_sourceFilePath, path, ApplyPipeline);
            Vm.StatusText = $"Exported aligned GPX to {Path.GetFileName(path)}.";
            return;
         }
         
         if (outExt == ".kml" && _sourceFilePath.EndsWith(".kml", StringComparison.OrdinalIgnoreCase))
         {
            GpxKmlIo.TransformKmlFile(_sourceFilePath, path, ApplyPipeline);
            Vm.StatusText = $"Exported aligned KML to {Path.GetFileName(path)}.";
            return;
         }

         var count = _sourcePoints.Count;
         var coordsBuf = ArrayPool<Point2D>.Shared.Rent(count);
         var outputBuf = ArrayPool<NamedPoint>.Shared.Rent(count);

         try
         {
            var coords = coordsBuf.AsSpan(0, count);
            for (var i = 0; i < count; i++)
               coords[i] = _sourcePoints[i].Coordinates;

            ApplyPipeline(coords);

            var output = outputBuf.AsSpan(0, count);
            for (var i = 0; i < count; i++)
               output[i] = new(_sourcePoints[i].Id, coords[i]);

            CsvCoordinateIo.WriteCsv(path, output);
            Vm.StatusText = $"Exported {count} aligned points to {Path.GetFileName(path)}.";
         }
         finally
         {
            ArrayPool<Point2D>.Shared.Return(coordsBuf);
            ArrayPool<NamedPoint>.Shared.Return(outputBuf);
         }
      }
      catch (Exception ex)
      {
         Vm.StatusText = $"Export failed: {ex.GetBaseException().Message}";
      }
      finally
      {
         if (hasProj)
            proj.Dispose();
      }

      return;

      void ApplyPipeline(Span<Point2D> pts)
      {
         if (hasProj)
            proj.TransformInPlace(pts);

         transform.ApplyInPlace(pts);
      }
   }

   private async Task<string?> PickFileAsync(string title)
   {
      var files = await StorageProvider.OpenFilePickerAsync(new()
      {
         Title = title,
         AllowMultiple = false,
         FileTypeFilter = GeoFileTypes,
      });

      return files.Count > 0 ? files[0].TryGetLocalPath() : null;
   }

   private async void OnHelpClick(object? sender, RoutedEventArgs e)
   {
      var dialog = new Window
      {
         Title = Vm.Loc.HelpTitle,
         Width = 540,
         Height = 440,
         CanResize = false,
         WindowStartupLocation = WindowStartupLocation.CenterOwner,
         Background = Brush.Parse("#1E1F22"),
      };

      var closeButton = new Button
      {
         Content = Vm.Loc.HelpClose,
         HorizontalAlignment = HorizontalAlignment.Right,
         Margin = new(0, 12, 0, 0),
      };
      closeButton.Click += (_, _) => dialog.Close();

      var panel = new DockPanel { Margin = new(18) };
      DockPanel.SetDock(closeButton, Dock.Bottom);
      panel.Children.Add(closeButton);
      panel.Children.Add(new ScrollViewer
      {
         Content = new TextBlock
         {
            Text = Vm.Loc.HelpBody,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20,
            Foreground = Brush.Parse("#E2E5EB"),
         },
      });

      dialog.Content = panel;
      await dialog.ShowDialog(this);
   }
}