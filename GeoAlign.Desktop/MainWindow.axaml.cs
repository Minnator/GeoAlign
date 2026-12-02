using System.Buffers;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAlign.Core;

namespace GeoAlign.Desktop;

public sealed partial class MainWindow : Window
{
   private static readonly FilePickerFileType[] GeoFileTypes = [new("Coordinate Files") { Patterns = ["*.csv", "*.txt"] }, FilePickerFileTypes.All];

   private List<NamedPoint> _sourcePoints = [];
   private List<NamedPoint> _referencePoints = [];
   private Transform2D? _lastTransform;

   public MainWindow()
   {
      InitializeComponent();
   }

   private MainViewModel Vm => (MainViewModel)DataContext!;

   private bool ShouldReproject => Vm.SourceCrs != "None" &&
                                   Vm.TargetCrs != "None" &&
                                   !string.Equals(Vm.SourceCrs, Vm.TargetCrs, StringComparison.OrdinalIgnoreCase);

   private static string ProjDataDir => Path.Combine(AppContext.BaseDirectory, "proj_data");

   private async void OnOpenSourceClick(object? sender, RoutedEventArgs e)
   {
      var path = await PickFileAsync("Select Source Dataset");
      if (path is null)
         return;

      _sourcePoints = CsvCoordinateIo.ReadCsv(path);
      _lastTransform = null;
      PairFixPoints();

      Vm.SourceFileName = Path.GetFileName(path);
      Vm.SourceFileDetails = $"{_sourcePoints.Count} points loaded";
      Vm.StatusText = $"Loaded {_sourcePoints.Count} source points. Paired {Vm.FixPoints.Count} fix points.";
   }

   private async void OnOpenReferenceClick(object? sender, RoutedEventArgs e)
   {
      var path = await PickFileAsync("Select Reference Dataset");
      if (path is null)
         return;

      _referencePoints = CsvCoordinateIo.ReadCsv(path);
      _lastTransform = null;
      PairFixPoints();

      Vm.ReferenceFileName = Path.GetFileName(path);
      Vm.ReferenceFileDetails = $"{_referencePoints.Count} control points loaded";
      Vm.StatusText = $"Loaded {_referencePoints.Count} reference points. Paired {Vm.FixPoints.Count} fix points.";
   }

   private void PairFixPoints()
   {
      Vm.FixPoints.Clear();
      if (_sourcePoints.Count == 0 || _referencePoints.Count == 0)
         return;

      var refLookup = new Dictionary<string, Point2D>(_referencePoints.Count, StringComparer.OrdinalIgnoreCase);
      foreach (var pt in _referencePoints)
         refLookup[pt.Id] = pt.Coordinates;

      foreach (var src in _sourcePoints)
      {
         if (refLookup.TryGetValue(src.Id, out var tgt))
         {
            Vm.FixPoints.Add(new FixPointRow
            {
               Id = src.Id,
               SourceX = src.Coordinates.X,
               SourceY = src.Coordinates.Y,
               TargetX = tgt.X,
               TargetY = tgt.Y
            });
         }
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
            srcSpan[i] = new Point2D(enabledRows[i].SourceX, enabledRows[i].SourceY);
            tgtSpan[i] = new Point2D(enabledRows[i].TargetX, enabledRows[i].TargetY);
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
         Vm.StatusText = $"Error: {ex.Message}";
      }
      finally
      {
         ArrayPool<Point2D>.Shared.Return(srcBuf);
         ArrayPool<Point2D>.Shared.Return(tgtBuf);
         ArrayPool<double>.Shared.Return(resBuf);
      }
   }

   private async void OnExportClick(object? sender, RoutedEventArgs e)
   {
      if (_lastTransform is null || _sourcePoints.Count == 0)
      {
         Vm.StatusText = "Run Calculate before exporting.";
         return;
      }

      var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
      {
         Title = "Export Aligned Dataset",
         DefaultExtension = "csv",
         FileTypeChoices = GeoFileTypes
      });

      var path = file?.TryGetLocalPath();
      if (path is null)
         return;

      var count = _sourcePoints.Count;
      var coordsBuf = ArrayPool<Point2D>.Shared.Rent(count);
      var outputBuf = ArrayPool<NamedPoint>.Shared.Rent(count);

      try
      {
         var coords = coordsBuf.AsSpan(0, count);
         for (var i = 0; i < count; i++)
            coords[i] = _sourcePoints[i].Coordinates;

         if (ShouldReproject)
         {
            using var proj = ProjTransform.Create(Vm.SourceCrs, Vm.TargetCrs, ProjDataDir);
            proj.TransformInPlace(coords);
         }

         _lastTransform.Value.ApplyInPlace(coords);

         var output = outputBuf.AsSpan(0, count);
         for (var i = 0; i < count; i++)
            output[i] = new NamedPoint(_sourcePoints[i].Id, coords[i]);

         CsvCoordinateIo.WriteCsv(path, output);
         Vm.StatusText = $"Exported {count} aligned points to {Path.GetFileName(path)}.";
      }
      catch (Exception ex)
      {
         Vm.StatusText = $"Export failed: {ex.Message}";
      }
      finally
      {
         ArrayPool<Point2D>.Shared.Return(coordsBuf);
         ArrayPool<NamedPoint>.Shared.Return(outputBuf);
      }
   }

   private async Task<string?> PickFileAsync(string title)
   {
      var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
      {
         Title = title,
         AllowMultiple = false,
         FileTypeFilter = GeoFileTypes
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
         Background = Avalonia.Media.Brush.Parse("#1E1F22")
      };

      var closeButton = new Button
      {
         Content = Vm.Loc.HelpClose,
         HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
         Margin = new Avalonia.Thickness(0, 12, 0, 0)
      };
      closeButton.Click += (_, _) => dialog.Close();

      var panel = new DockPanel { Margin = new Avalonia.Thickness(18) };
      DockPanel.SetDock(closeButton, Dock.Bottom);
      panel.Children.Add(closeButton);
      panel.Children.Add(new ScrollViewer
      {
         Content = new TextBlock
         {
            Text = Vm.Loc.HelpBody,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            LineHeight = 20,
            Foreground = Avalonia.Media.Brush.Parse("#E2E5EB")
         }
      });

      dialog.Content = panel;
      await dialog.ShowDialog(this);
   }
}