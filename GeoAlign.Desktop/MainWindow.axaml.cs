#region

using System.Buffers;
using System.ComponentModel;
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
       new("Coordinate Files")
        {
            Patterns =
            [
                "*.csv", "*.txt", "*.geojson",
                "*.shp", "*.shx", "*.tsv",
                "*.xyz", "*.gpx", "*.kml", "*.gpkg"
            ]
        },
        FilePickerFileTypes.All
   ];

   private static readonly FilePickerFileType CsvFileType =
       new("CSV")
       {
          Patterns = ["*.csv"]
       };

   private List<NamedPoint> _sourcePoints = [];
   private List<NamedPoint> _referencePoints = [];

   private string? _sourceFilePath;
   private string? _detectedSourceCrs;
   private string? _detectedReferenceCrs;
   private MainViewModel? _observedVm;
   private CalculationResult? _lastCalculation;

   private sealed record CalculationResult(
       TransformationMode Mode,
       string SourceCrs,
       string TargetCrs,
       Transform2D? Alignment);

   public MainWindow()
   {
      InitializeComponent();

      DataContextChanged += (_, _) => ObserveViewModel();
      ObserveViewModel();
   }

   private MainViewModel Vm =>
       (MainViewModel)DataContext!;

   private static string ProjDataDir =>
       Path.Combine(AppContext.BaseDirectory, "proj_data");

   private static List<NamedPoint> ReadDataset(string path) =>
       Path.GetExtension(path).ToLowerInvariant() switch
       {
          ".geojson" => GeoJsonIo.ReadPointFeatures(path),
          ".shp" => ShapefileIo.ReadPointRecords(path),
          ".gpx" => GpxKmlIo.ReadGpxPoints(path),
          ".kml" => GpxKmlIo.ReadKmlPoints(path),
          ".gpkg" => GeoPackageIo.ReadPointFeatures(path),
          _ => CsvCoordinateIo.ReadCsv(path)
       };

   private void ObserveViewModel()
   {
      var current = DataContext as MainViewModel;

      if (ReferenceEquals(_observedVm, current))
         return;

      if (_observedVm is not null)
      {
         _observedVm.PropertyChanged -= OnSettingsChanged;

         foreach (var row in _observedVm.FixPoints)
            row.PropertyChanged -= OnFixPointChanged;
      }

      _observedVm = current;

      if (_observedVm is not null)
      {
         _observedVm.PropertyChanged += OnSettingsChanged;

         foreach (var row in _observedVm.FixPoints)
            row.PropertyChanged += OnFixPointChanged;
      }

      InvalidateCalculation();
   }

   private void OnSettingsChanged(
       object? sender,
       PropertyChangedEventArgs e)
   {
      if (e.PropertyName is
          nameof(MainViewModel.SelectedMode) or
          nameof(MainViewModel.SelectedModel) or
          nameof(MainViewModel.SourceCrs) or
          nameof(MainViewModel.TargetCrs))
      {
         InvalidateCalculation();
      }
   }

   private void OnFixPointChanged(
       object? sender,
       PropertyChangedEventArgs e)
   {
      if (e.PropertyName == nameof(FixPointRow.IsEnabled))
         InvalidateCalculation();
   }

   private void InvalidateCalculation()
   {
      var hadCalculation = _lastCalculation is not null;

      _lastCalculation = null;

      if (DataContext is not MainViewModel vm)
         return;

      vm.RmseText = "RMSE: --";

      foreach (var row in vm.FixPoints)
         row.Residual = 0;

      if (hadCalculation)
      {
         vm.StatusText =
             "Settings changed. Run Calculate again.";
      }
   }

   private void PairFixPoints()
   {
      foreach (var row in Vm.FixPoints)
         row.PropertyChanged -= OnFixPointChanged;

      Vm.FixPoints.Clear();

      if (_sourcePoints.Count == 0 ||
          _referencePoints.Count == 0)
      {
         return;
      }

      var refLookup = new Dictionary<string, Point2D>(
          _referencePoints.Count,
          StringComparer.OrdinalIgnoreCase);

      foreach (var pt in _referencePoints)
         refLookup[pt.Id] = pt.Coordinates;

      foreach (var src in _sourcePoints)
      {
         if (!refLookup.TryGetValue(
             src.Id, out var tgt))
         {
            continue;
         }

         var row = new FixPointRow
         {
            Id = src.Id,
            SourceX = src.Coordinates.X,
            SourceY = src.Coordinates.Y,
            TargetX = tgt.X,
            TargetY = tgt.Y
         };

         row.PropertyChanged += OnFixPointChanged;

         Vm.FixPoints.Add(row);
      }
   }

   private void ValidateSelectedCrs()
   {
      if (Vm.RequiresReprojection && _detectedSourceCrs is not null &&
         !CrsMetadata.AreEquivalent(_detectedSourceCrs, Vm.SourceCrs, ProjDataDir))
         throw new InvalidOperationException(
           $"Source CRS must match the detected CRS ({_detectedSourceCrs}).");

      if (!Vm.RequiresAlignment)
         return;

      if (Vm.RequiresReprojection && _detectedReferenceCrs is not null &&
         !CrsMetadata.AreEquivalent(_detectedReferenceCrs, Vm.TargetCrs, ProjDataDir))
         throw new InvalidOperationException(
           $"Target CRS must match the detected reference CRS ({_detectedReferenceCrs}).");

      if (!Vm.RequiresReprojection && _detectedSourceCrs is not null &&
         _detectedReferenceCrs is not null &&
         !CrsMetadata.AreEquivalent(_detectedSourceCrs, _detectedReferenceCrs, ProjDataDir))
         throw new InvalidOperationException(
           "Source and reference use different CRS. Choose Combined transformation.");
   }

   private void OnCalculateClick(
       object? sender,
       RoutedEventArgs e)
   {
      InvalidateCalculation();

      try
      {
         if (_sourcePoints.Count == 0)
         {
            throw new InvalidOperationException(
                "Load a source dataset first.");
         }

         ValidateSelectedCrs();

         using var pipeline = new TransformationPipeline(
             Vm.SelectedMode,
             Vm.SourceCrs,
             Vm.TargetCrs,
             ProjDataDir);

         Transform2D? alignment = null;

         if (pipeline.RequiresAlignment)
         {
            if (_referencePoints.Count == 0)
            {
               throw new InvalidOperationException(
                   "Load a reference dataset first.");
            }

            var enabledRows = Vm.FixPoints
                .Where(row => row.IsEnabled)
                .ToArray();

            var count = enabledRows.Length;

            var minimum = Vm.SelectedModel ==
                TransformModel.Affine ? 3 : 2;

            if (count < minimum)
            {
               throw new InvalidOperationException(
                   $"At least {minimum} enabled control points are required.");
            }

            var source = new Point2D[count];
            var target = new Point2D[count];
            var residuals = new double[count];

            for (var i = 0; i < count; i++)
            {
               source[i] = new Point2D(
                   enabledRows[i].SourceX,
                   enabledRows[i].SourceY);

               target[i] = new Point2D(
                   enabledRows[i].TargetX,
                   enabledRows[i].TargetY);
            }

            var fitted = pipeline.Fit(
                source,
                target,
                Vm.SelectedModel,
                residuals,
                out var rmse);

            if (!double.IsFinite(rmse) ||
                residuals.Any(r => !double.IsFinite(r)) ||
                !double.IsFinite(fitted.A) ||
                !double.IsFinite(fitted.B) ||
                !double.IsFinite(fitted.C) ||
                !double.IsFinite(fitted.D) ||
                !double.IsFinite(fitted.Tx) ||
                !double.IsFinite(fitted.Ty))
            {
               throw new InvalidOperationException(
                   "Alignment produced invalid results.");
            }

            alignment = fitted;

            for (var i = 0; i < count; i++)
               enabledRows[i].Residual = residuals[i];

            Vm.RmseText = $"RMSE: {rmse:F4}";

            Vm.StatusText =
                $"Solved {Vm.SelectedModel} using {count} control points.";
         }
         else
         {
            var coordinates = _sourcePoints
                .Select(point => point.Coordinates)
                .ToArray();

            pipeline.ApplyInPlace(coordinates);

            Vm.RmseText = "RMSE: --";

            Vm.StatusText =
                $"Reprojection validated for {coordinates.Length} points.";
         }

         _lastCalculation = new CalculationResult(
             Vm.SelectedMode,
             Vm.SourceCrs,
             Vm.TargetCrs,
             alignment);
      }
      catch (Exception ex)
      {
         InvalidateCalculation();

         Vm.StatusText =
             $"Error: {ex.GetBaseException().Message}";
      }
   }

   private async void OnOpenSourceClick(
       object? sender,
       RoutedEventArgs e)
   {
      try
      {
         var path = await PickFileAsync(
             "Select Source Dataset");

         if (path is null)
            return;

         var points = ReadDataset(path);
         var crs = DatasetCrsDetector.Detect(path, ProjDataDir);

         _sourceFilePath = path;
         _detectedSourceCrs = crs;
         _sourcePoints = points;
         Vm.SourceCrs = Vm.AddCrsOption(crs);

         InvalidateCalculation();
         PairFixPoints();

         Vm.SourceFileName = Path.GetFileName(path);

         Vm.SourceFileDetails =
             $"{_sourcePoints.Count} points loaded | CRS: {crs ?? "unknown"}";

         Vm.StatusText = Vm.RequiresAlignment
             ? $"Loaded {_sourcePoints.Count} source points. Paired {Vm.FixPoints.Count} control points."
             : $"Loaded {_sourcePoints.Count} source points.";
      }
      catch (Exception ex)
      {
         Vm.StatusText =
             $"Import failed: {ex.GetBaseException().Message}";
      }
   }

   private async void OnOpenReferenceClick(
       object? sender,
       RoutedEventArgs e)
   {
      try
      {
         var path = await PickFileAsync(
             "Select Reference Dataset");

         if (path is null)
            return;

         var points = ReadDataset(path);
         var crs = DatasetCrsDetector.Detect(path, ProjDataDir);
         _referencePoints = points;
         _detectedReferenceCrs = crs;
         Vm.TargetCrs = Vm.AddCrsOption(crs);

         InvalidateCalculation();
         PairFixPoints();

         Vm.ReferenceFileName = Path.GetFileName(path);

         Vm.ReferenceFileDetails =
             $"{_referencePoints.Count} control points loaded | CRS: {crs ?? "unknown"}";

         Vm.StatusText =
             $"Loaded {_referencePoints.Count} reference points. Paired {Vm.FixPoints.Count} control points.";
      }
      catch (Exception ex)
      {
         Vm.StatusText =
             $"Import failed: {ex.GetBaseException().Message}";
      }
   }

   private static bool CanExportOriginalFormat(
       string extension,
       CalculationResult calculation)
   {
      var requiresReprojection =
          calculation.Mode != TransformationMode.AlignmentOnly;

      return extension switch
      {
         ".shp" or ".gpkg" => true,

         ".geojson" or ".gpx" or ".kml" =>
             !requiresReprojection ||
             string.Equals(
                 calculation.TargetCrs,
                 "EPSG:4326",
                 StringComparison.OrdinalIgnoreCase),

         _ => false
      };
   }

   private async void OnExportClick(
       object? sender,
       RoutedEventArgs e)
   {
      try
      {
         var calculation = _lastCalculation;
         var sourcePath = _sourceFilePath;
         var sourcePoints = _sourcePoints;

         if (calculation is null ||
             sourcePath is null ||
             sourcePoints.Count == 0)
         {
            Vm.StatusText =
                "Run Calculate before exporting.";

            return;
         }

         var sourceExtension =
             Path.GetExtension(sourcePath).ToLowerInvariant();

         var canPreserveFormat =
             CanExportOriginalFormat(
                 sourceExtension, calculation);

         FilePickerFileType[] exportTypes =
             canPreserveFormat
             ?
             [
                 new FilePickerFileType("Original format")
                    {
                        Patterns = [$"*{sourceExtension}"]
                    },
                    CsvFileType
             ]
             : [CsvFileType];

         var file = await StorageProvider.SaveFilePickerAsync(
             new()
             {
                Title = "Export Transformed Dataset",
                DefaultExtension = canPreserveFormat
                     ? sourceExtension.TrimStart('.')
                     : "csv",
                FileTypeChoices = exportTypes
             });

         var path = file?.TryGetLocalPath();

         if (path is null)
            return;

         if (!ReferenceEquals(
             calculation, _lastCalculation))
         {
            Vm.StatusText =
                "Settings changed. Run Calculate again.";

            return;
         }

         if (string.Equals(
             Path.GetFullPath(sourcePath),
             Path.GetFullPath(path),
             StringComparison.OrdinalIgnoreCase))
         {
            throw new InvalidOperationException(
                "Choose a different file to avoid overwriting the source.");
         }

         var outExt =
             Path.GetExtension(path).ToLowerInvariant();

         if (outExt != ".csv" &&
             (!canPreserveFormat ||
              outExt != sourceExtension))
         {
            throw new InvalidOperationException(
                "This export format is not supported for the selected transformation. Use CSV.");
         }

         using var pipeline = new TransformationPipeline(
             calculation.Mode,
             calculation.SourceCrs,
             calculation.TargetCrs,
             ProjDataDir,
             calculation.Alignment);

         switch (outExt)
         {
            case ".geojson":
               GeoJsonIo.TransformFile(
                   sourcePath, path,
                   pipeline.ApplyInPlace);
               break;

            case ".shp":
               ShapefileIo.TransformFile(
                  sourcePath,
                  path,
                  pipeline.ApplyInPlace,
                  pipeline.RequiresReprojection
                        ? calculation.TargetCrs
                        : null,
                  ProjDataDir);
               break;

            case ".gpkg":
               GeoPackageIo.TransformFile(
                   sourcePath, path,
                   pipeline.ApplyInPlace,
                   pipeline.RequiresReprojection ? calculation.SourceCrs : null,
                   pipeline.RequiresReprojection ? calculation.TargetCrs : null,
                   ProjDataDir);
               break;

            case ".gpx":
               GpxKmlIo.TransformGpxFile(
                   sourcePath, path,
                   pipeline.ApplyInPlace);
               break;

            case ".kml":
               GpxKmlIo.TransformKmlFile(
                   sourcePath, path,
                   pipeline.ApplyInPlace);
               break;

            case ".csv":
               ExportCsv(
                   sourcePoints, path, pipeline);
               break;
         }

         Vm.StatusText =
             $"Exported transformed dataset to {Path.GetFileName(path)}.";
      }
      catch (Exception ex)
      {
         Vm.StatusText =
             $"Export failed: {ex.GetBaseException().Message}";
      }
   }

   private static void ExportCsv(
       List<NamedPoint> sourcePoints,
       string path,
       TransformationPipeline pipeline)
   {
      var count = sourcePoints.Count;

      var coordsBuf =
          ArrayPool<Point2D>.Shared.Rent(count);

      var outputBuf =
          ArrayPool<NamedPoint>.Shared.Rent(count);

      try
      {
         var coordinates =
             coordsBuf.AsSpan(0, count);

         for (var i = 0; i < count; i++)
            coordinates[i] =
                sourcePoints[i].Coordinates;

         pipeline.ApplyInPlace(coordinates);

         var output =
             outputBuf.AsSpan(0, count);

         for (var i = 0; i < count; i++)
         {
            output[i] = new NamedPoint(
                sourcePoints[i].Id,
                coordinates[i]);
         }

         CsvCoordinateIo.WriteCsv(path, output);
      }
      finally
      {
         ArrayPool<Point2D>.Shared.Return(coordsBuf);

         ArrayPool<NamedPoint>.Shared.Return(
             outputBuf, clearArray: true);
      }
   }

   private async Task<string?> PickFileAsync(
       string title)
   {
      var files =
          await StorageProvider.OpenFilePickerAsync(
              new()
              {
                 Title = title,
                 AllowMultiple = false,
                 FileTypeFilter = GeoFileTypes
              });

      return files.Count > 0
          ? files[0].TryGetLocalPath()
          : null;
   }

   private async void OnHelpClick(
       object? sender,
       RoutedEventArgs e)
   {
      var dialog = new Window
      {
         Title = Vm.Loc.HelpTitle,
         Width = 540,
         Height = 440,
         CanResize = false,
         WindowStartupLocation =
              WindowStartupLocation.CenterOwner,
         Background = Brush.Parse("#1E1F22")
      };

      var closeButton = new Button
      {
         Content = Vm.Loc.HelpClose,
         HorizontalAlignment =
              HorizontalAlignment.Right,
         Margin = new(0, 12, 0, 0)
      };
      closeButton.Click += (_, _) => dialog.Close();

      var panel = new DockPanel
      {
         Margin = new(18)
      };

      DockPanel.SetDock(closeButton, Dock.Bottom);
      panel.Children.Add(closeButton);
      panel.Children.Add(new ScrollViewer
      {
         Content = new TextBlock
         {
            Text = Vm.Loc.HelpBody,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20,
            Foreground = Brush.Parse("#E2E5EB")
         }
      });

      dialog.Content = panel;
      await dialog.ShowDialog(this);
   }
}