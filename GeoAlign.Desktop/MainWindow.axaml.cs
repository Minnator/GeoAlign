#region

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
      new("Coordinate Files") { Patterns = ["*.csv", "*.txt", "*.geojson", "*.shp", "*.tsv", "*.xyz", "*.gpx", "*.kml", "*.gpkg"] }, FilePickerFileTypes.All,
   ];

   private static readonly FilePickerFileType CsvFileType =
      new("CSV") { Patterns = ["*.csv"] };

   private List<NamedPoint> _sourcePoints = [];
   private List<NamedPoint> _referencePoints = [];

   private string? _sourceFilePath;
   private string? _referenceFilePath;
   private string? _detectedSourceCrs;
   private string? _detectedReferenceCrs;
   private MainViewModel? _observedVm;

   public MainWindow()
   {
      InitializeComponent();

      DataContextChanged += (_, _) => ObserveViewModel();
      ObserveViewModel();

      Closing += (_, e) =>
      {
         if (RasterWorkspace.IsBusy)
         {
            e.Cancel = true;
            RasterWorkspace.CancelOperations();
         }
      };
      Closed += (_, _) => RasterWorkspace.Dispose();
   }

   private MainViewModel Vm => (MainViewModel)DataContext!;

   private static string ProjDataDir => Path.Combine(AppContext.BaseDirectory, "proj_data");

   private static List<NamedPoint> ReadDataset(string path) => Path.GetExtension(path).ToLowerInvariant() switch
   {
      ".geojson" => GeoJsonIo.ReadPointFeatures(path),
      ".shp" => ShapefileIo.ReadPointRecords(path),
      ".gpx" => GpxKmlIo.ReadGpxPoints(path),
      ".kml" => GpxKmlIo.ReadKmlPoints(path),
      ".gpkg" => GeoPackageIo.ReadPointFeatures(path),
      ".csv" or ".txt" or ".tsv" or ".xyz" => CsvCoordinateIo.ReadCsv(path),
      _ => throw new NotSupportedException("Unsupported dataset file extension."),
   };

   private void ObserveViewModel()
   {
      var current = DataContext as MainViewModel;

      if (ReferenceEquals(_observedVm, current))
         return;

      if (_observedVm is not null)
      {
         _observedVm.PropertyChanged -= OnSettingsChanged;

         foreach (var row in _observedVm.PointRows)
            row.PropertyChanged -= OnFixPointChanged;

         _observedVm.Loc.PropertyChanged -= OnLanguageChanged;
      }

      _observedVm = current;

      if (_observedVm is not null)
      {
         _observedVm.PropertyChanged += OnSettingsChanged;

         foreach (var row in _observedVm.PointRows)
            row.PropertyChanged += OnFixPointChanged;

         _observedVm.Loc.PropertyChanged += OnLanguageChanged;
         RasterWorkspace.SetLanguage(_observedVm.IsGerman);
      }

      InvalidateCalculation();
   }

   private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
   {
      if (DataContext is MainViewModel vm)
         RasterWorkspace.SetLanguage(vm.IsGerman);
   }

   private void OnSettingsChanged(
      object? sender,
      PropertyChangedEventArgs e)
   {
      if (e.PropertyName is
          nameof(MainViewModel.SelectedMode) or nameof(MainViewModel.SelectedModel) or nameof(MainViewModel.SourceCrs) or nameof(MainViewModel.TargetCrs))
         InvalidateCalculation();
   }

   private void OnFixPointChanged(
      object? sender,
      PropertyChangedEventArgs e)
   {
      if (e.PropertyName == nameof(PointRow.IsEnabled))
         InvalidateCalculation();
   }

   private void InvalidateCalculation()
   {
      if (DataContext is not MainViewModel vm)
         return;

      var hadCalculation = vm.Result is not null;
      vm.Result = null;
      foreach (var row in vm.PointRows)
      {
         row.Result = null;
         row.IsFlagged = false;
      }

      if (hadCalculation)
         vm.SetStatus("Settings changed. Run Calculate again.", "Einstellungen geändert. Erneut berechnen.", StatusSeverity.Warning);
   }

   private static bool SamePath(string? previous, string current) => previous is not null &&
                                                                     string.Equals(Path.GetFullPath(previous),
                                                                                   Path.GetFullPath(current),
                                                                                   OperatingSystem.IsWindows()
                                                                                      ? StringComparison.OrdinalIgnoreCase
                                                                                      : StringComparison.Ordinal);

   private void PairPointRows(bool preserveSelection)
   {
      var previous = preserveSelection
                        ? Vm.PointRows.ToDictionary(row => row.SourceIndex)
                        : new();
      foreach (var row in Vm.PointRows)
         row.PropertyChanged -= OnFixPointChanged;
      Vm.PointRows.Clear();

      var refLookup = new Dictionary<string, Point2D>(StringComparer.OrdinalIgnoreCase);
      foreach (var group in _referencePoints.GroupBy(pt => pt.Id, StringComparer.OrdinalIgnoreCase))
         if (group.Count() == 1)
            refLookup[group.Key] = group.First().Coordinates;

      for (var i = 0; i < _sourcePoints.Count; i++)
      {
         var src = _sourcePoints[i];
         Point2D? reference = refLookup.TryGetValue(src.Id, out var tgt) ? tgt : null;
         var enabled = true;
         if (reference.HasValue &&
             previous.TryGetValue(i, out var old) &&
             old.Id == src.Id &&
             old.Original == src.Coordinates &&
             old.Reference == reference)
            enabled = old.IsEnabled;

         var row = new PointRow
         {
            SourceIndex = i,
            Id = src.Id,
            Original = src.Coordinates,
            Reference = reference,
            IsEnabled = enabled,
         };
         row.PropertyChanged += OnFixPointChanged;
         Vm.PointRows.Add(row);
      }
   }

   private void ValidateSelectedCrs()
   {
      if (Vm.RequiresReprojection &&
          _detectedSourceCrs is not null &&
          !CrsMetadata.AreEquivalent(_detectedSourceCrs, Vm.SourceCrs, ProjDataDir))
         throw new InvalidOperationException($"Source CRS must match the detected CRS ({_detectedSourceCrs}).");

      if (Vm.RequiresReprojection && _sourceFilePath is not null)
         DatasetCrsDetector.ValidateSelection(_sourceFilePath, Vm.SourceCrs, ProjDataDir);
      if (!Vm.RequiresAlignment)
         return;

      if (Vm.RequiresReprojection &&
          _detectedReferenceCrs is not null &&
          !CrsMetadata.AreEquivalent(_detectedReferenceCrs, Vm.TargetCrs, ProjDataDir))
         throw new InvalidOperationException($"Target CRS must match the detected reference CRS ({_detectedReferenceCrs}).");

      if (Vm.RequiresReprojection && _referenceFilePath is not null)
         DatasetCrsDetector.ValidateSelection(_referenceFilePath, Vm.TargetCrs, ProjDataDir);

      if (!Vm.RequiresReprojection &&
          _detectedSourceCrs is not null &&
          _detectedReferenceCrs is not null &&
          !CrsMetadata.AreEquivalent(_detectedSourceCrs, _detectedReferenceCrs, ProjDataDir))
         throw new InvalidOperationException("Source and reference use different CRS. Choose Combined transformation.");
   }

   private void OnCalculateClick(
      object? sender,
      RoutedEventArgs e)
   {
      InvalidateCalculation();

      try
      {
         if (_sourcePoints.Count == 0)
            throw new InvalidOperationException("Load a source dataset first.");

         ValidateSelectedCrs();

         using var pipeline = new TransformationPipeline(Vm.SelectedMode,
                                                         Vm.RequiresReprojection ? Vm.SourceCrs : _detectedSourceCrs,
                                                         Vm.RequiresReprojection ? Vm.TargetCrs : _detectedReferenceCrs ?? _detectedSourceCrs,
                                                         ProjDataDir);

         Transform2D? alignment = null;
         double? resultRmse = null;

         if (pipeline.RequiresAlignment)
         {
            if (_referencePoints.Count == 0)
               throw new InvalidOperationException("Load a reference dataset first.");

            var ambiguous = ControlPointMatching.FindAmbiguousId(_sourcePoints, _referencePoints);
            if (ambiguous is not null)
               throw new InvalidDataException($"Control point ID '{ambiguous}' is not unique. Rename duplicate matching IDs.");

            var enabledRows = Vm.PointRows
                                .Where(row => row.IsControlPoint && row.IsEnabled)
                                .ToArray();

            var count = enabledRows.Length;

            var minimum = Vm.SelectedModel ==
                          TransformModel.Affine
                             ? 3
                             : 2;

            if (count < minimum)
               throw new InvalidOperationException($"At least {minimum} enabled control points are required.");

            var source = new Point2D[count];
            var target = new Point2D[count];
            var residuals = new double[count];

            for (var i = 0; i < count; i++)
            {
               source[i] = enabledRows[i].Original;
               target[i] = enabledRows[i].Reference!.Value;
            }

            var fitted = pipeline.Fit(source,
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
               throw new InvalidOperationException("Alignment produced invalid results.");

            alignment = fitted;
            resultRmse = rmse;
         }

         var matches = Vm.PointRows.Where(row => row.IsControlPoint)
                         .ToDictionary(row => row.SourceIndex,
                                       row => new ControlPointMatch(row.Reference!.Value, row.IsEnabled));
         var result = TransformationResult.Create(pipeline,
                                                  _sourcePoints,
                                                  matches,
                                                  Vm.SourceCrs,
                                                  Vm.TargetCrs,
                                                  _detectedSourceCrs,
                                                  _detectedReferenceCrs,
                                                  pipeline.RequiresAlignment ? Vm.SelectedModel : null,
                                                  alignment,
                                                  resultRmse);

         var threshold = ResidualDiagnostics.WarningThreshold(result.Rmse, result.UsedControlPoints);
         var flagged = 0;
         for (var i = 0; i < result.Points.Count; i++)
         {
            var row = Vm.PointRows[i];
            row.Result = result.Points[i];
            row.IsFlagged = ResidualDiagnostics.IsWarning(result.Points[i], threshold);
            if (row.IsFlagged)
               flagged++;
         }

         Vm.Result = result;
         if (!pipeline.RequiresAlignment)
         {
            Vm.SetStatus($"Reprojection successful: {result.Points.Count} points.",
                         $"Umprojektion erfolgreich: {result.Points.Count} Punkte.",
                         StatusSeverity.Success);
         }
         else if (flagged > 0)
         {
            Vm.SetStatus($"Calculated. {flagged} control point(s) flagged; review residuals.",
                         $"Berechnet. {flagged} auffällige Passpunkte; Restklaffungen prüfen.",
                         StatusSeverity.Warning);
         }
         else if (!pipeline.RequiresReprojection && _detectedSourceCrs is not null && _detectedReferenceCrs is null)
         {
            Vm.SetStatus("Calculated. Reference CRS unknown; source CRS assumed for the output.",
                         "Berechnet. Referenz-KBS unbekannt; Quell-KBS für Ausgabe angenommen.",
                         StatusSeverity.Warning);
         }
         else
         {
            Vm.SetStatus($"Calculated with {result.UsedControlPoints} control points.",
                         $"Mit {result.UsedControlPoints} Passpunkten berechnet.",
                         StatusSeverity.Success);
         }
      }
      catch (Exception ex)
      {
         InvalidateCalculation();

         Vm.SetStatus($"Error: {ex.GetBaseException().Message}", $"Fehler: {ex.GetBaseException().Message}", StatusSeverity.Error);
      }
   }

   private async void OnOpenSourceClick(
      object? sender,
      RoutedEventArgs e)
   {
      try
      {
         var path = await PickFileAsync("Select Source Dataset");

         if (path is null)
            return;

         var points = ReadDataset(path);
         if (points.Count == 0)
            throw new InvalidDataException("No supported point records found in this dataset.");

         var crs = DatasetCrsDetector.Detect(path, ProjDataDir);

         var sameDataset = SamePath(_sourceFilePath, path);
         _sourceFilePath = path;
         _detectedSourceCrs = crs;
         _sourcePoints = points;
         Vm.SourceCrs = Vm.AddCrsOption(crs);

         InvalidateCalculation();
         PairPointRows(sameDataset);

         Vm.SetDatasetInfo(true, Path.GetFileName(path), points.Count, crs);
         Vm.SetStatus($"Loaded {points.Count} source points. Paired {Vm.ControlPointCount} control points.",
                      $"{points.Count} Quellpunkte geladen. {Vm.ControlPointCount} Passpunkte zugeordnet.");
      }
      catch (Exception ex)
      {
         Vm.SetStatus($"Import failed: {ex.GetBaseException().Message}", $"Import fehlgeschlagen: {ex.GetBaseException().Message}", StatusSeverity.Error);
      }
   }

   private async void OnOpenReferenceClick(
      object? sender,
      RoutedEventArgs e)
   {
      try
      {
         var path = await PickFileAsync("Select Reference Dataset");

         if (path is null)
            return;

         var points = ReadDataset(path);
         if (points.Count == 0)
            throw new InvalidDataException("No supported point records found in this dataset.");

         var crs = DatasetCrsDetector.Detect(path, ProjDataDir);
         var sameDataset = SamePath(_referenceFilePath, path);
         _referenceFilePath = path;
         _referencePoints = points;
         _detectedReferenceCrs = crs;
         Vm.TargetCrs = Vm.AddCrsOption(crs);

         InvalidateCalculation();
         PairPointRows(sameDataset);

         Vm.SetDatasetInfo(false, Path.GetFileName(path), points.Count, crs);
         Vm.SetStatus($"Loaded {points.Count} reference points. Paired {Vm.ControlPointCount} control points.",
                      $"{points.Count} Referenzpunkte geladen. {Vm.ControlPointCount} Passpunkte zugeordnet.");
      }
      catch (Exception ex)
      {
         Vm.SetStatus($"Import failed: {ex.GetBaseException().Message}", $"Import fehlgeschlagen: {ex.GetBaseException().Message}", StatusSeverity.Error);
      }
   }

   private static bool CanExportOriginalFormat(
      string extension,
      TransformationResult calculation)
   {
      var requiresReprojection =
         calculation.Mode != TransformationMode.AlignmentOnly;

      return extension switch
      {
         ".shp" or ".gpkg" => true,

         ".geojson" or ".gpx" or ".kml" =>
            !requiresReprojection ||
            string.Equals(calculation.TargetCrs,
                          "EPSG:4326",
                          StringComparison.OrdinalIgnoreCase),

         _ => false,
      };
   }

   private async void OnExportClick(
      object? sender,
      RoutedEventArgs e)
   {
      try
      {
         var calculation = Vm.Result;
         var sourcePath = _sourceFilePath;
         var sourcePoints = _sourcePoints;

         if (calculation is null ||
             sourcePath is null ||
             sourcePoints.Count == 0)
         {
            Vm.SetStatus("Run Calculate before exporting.", "Vor dem Export berechnen.", StatusSeverity.Warning);

            return;
         }

         var sourceExtension =
            Path.GetExtension(sourcePath).ToLowerInvariant();

         var canPreserveFormat =
            CanExportOriginalFormat(sourceExtension, calculation);

         FilePickerFileType[] exportTypes =
            canPreserveFormat
               ? [new("Original format") { Patterns = [$"*{sourceExtension}"] }, CsvFileType]
               : [CsvFileType];

         var file = await StorageProvider.SaveFilePickerAsync(new()
         {
            Title = "Export Transformed Dataset",
            DefaultExtension = canPreserveFormat
                                  ? sourceExtension.TrimStart('.')
                                  : "csv",
            FileTypeChoices = exportTypes,
         });

         var path = file?.TryGetLocalPath();

         if (path is null)
            return;

         if (!ReferenceEquals(calculation, Vm.Result))
         {
            Vm.SetStatus("Settings changed. Run Calculate again.", "Einstellungen geändert. Erneut berechnen.", StatusSeverity.Warning);

            return;
         }

         if (string.Equals(Path.GetFullPath(sourcePath),
                           Path.GetFullPath(path),
                           StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a different file to avoid overwriting the source.");

         var outExt =
            Path.GetExtension(path).ToLowerInvariant();

         if (outExt != ".csv" &&
             (!canPreserveFormat ||
              outExt != sourceExtension))
            throw new InvalidOperationException("This export format is not supported for the selected transformation. Use CSV.");

         if (outExt == ".csv")
         {
            CsvCoordinateIo.WriteCsv(path, calculation.ToNamedPoints());
            Vm.SetStatus($"Exported to {Path.GetFileName(path)}.", $"Exportiert nach {Path.GetFileName(path)}.", StatusSeverity.Success);
            return;
         }

         using var pipeline = new TransformationPipeline(calculation.Mode,
                                                         calculation.RequiresReprojection ? calculation.SourceCrs : calculation.InputCrs,
                                                         calculation.RequiresReprojection ? calculation.TargetCrs : calculation.OutputCrs,
                                                         ProjDataDir,
                                                         calculation.Alignment);

         switch (outExt)
         {
            case ".geojson":
               GeoJsonIo.TransformFile(sourcePath,
                                       path,
                                       pipeline.ApplyInPlace);
               break;

            case ".shp":
               ShapefileIo.TransformFile(sourcePath,
                                         path,
                                         pipeline.ApplyInPlace,
                                         pipeline.RequiresReprojection || calculation.InputCrs is null
                                            ? calculation.OutputCrs
                                            : null,
                                         ProjDataDir,
                                         pipeline.RequiresReprojection ? calculation.SourceCrs : null);
               break;

            case ".gpkg":
               GeoPackageIo.TransformFile(sourcePath,
                                          path,
                                          pipeline.ApplyInPlace,
                                          pipeline.RequiresReprojection ? calculation.SourceCrs : null,
                                          pipeline.RequiresReprojection || calculation.InputCrs is null ? calculation.OutputCrs : null,
                                          ProjDataDir);
               break;

            case ".gpx":
               GpxKmlIo.TransformGpxFile(sourcePath,
                                         path,
                                         pipeline.ApplyInPlace);
               break;

            case ".kml":
               GpxKmlIo.TransformKmlFile(sourcePath,
                                         path,
                                         pipeline.ApplyInPlace);
               break;
         }

         Vm.SetStatus($"Exported to {Path.GetFileName(path)}.", $"Exportiert nach {Path.GetFileName(path)}.", StatusSeverity.Success);
      }
      catch (Exception ex)
      {
         Vm.SetStatus($"Export failed: {ex.GetBaseException().Message}", $"Export fehlgeschlagen: {ex.GetBaseException().Message}", StatusSeverity.Error);
      }
   }

   private async Task<string?> PickFileAsync(
      string title)
   {
      var files =
         await StorageProvider.OpenFilePickerAsync(new()
         {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = GeoFileTypes,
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
         WindowStartupLocation = WindowStartupLocation.CenterOwner,
         Background = Brush.Parse("#1c1c1c"),
         Foreground = Brush.Parse("#dfdfdf"),
      };

      var closeButton = new Button
      {
         Content = Vm.Loc.HelpClose,
         HorizontalAlignment =
            HorizontalAlignment.Right,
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
            Foreground = Brush.Parse("#dfdfdf"),
         },
      });

      dialog.Content = panel;
      await dialog.ShowDialog(this);
   }
   
   private void OnClearReferenceClick(object? sender, RoutedEventArgs e)
   {
      _referenceFilePath = null;
      _referencePoints = [];
      _detectedReferenceCrs = null;
      Vm.TargetCrs = "None";
      InvalidateCalculation();
      PairPointRows(preserveSelection: false);
      Vm.SetDatasetInfo(false, null!, 0, null);
      Vm.SetStatus("Reference dataset cleared.", "Referenzdatensatz entfernt.");
   }
}