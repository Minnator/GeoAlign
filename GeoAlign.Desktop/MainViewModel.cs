#region

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

public sealed class PointRow : INotifyPropertyChanged
{
   public required int SourceIndex { get; init; }
   public required string Id { get; init; }
   public Point2D Original { get; init; }
   public Point2D? Reference { get; init; }
   public bool IsControlPoint => Reference.HasValue;
   public string OriginalText => CoordinateText(Original);
   public string ReferenceText => CoordinateText(Reference);
   public string TransformedText => CoordinateText(Result?.Transformed);
   public string ResidualText => Result?.Residual is double residual ? residual.ToString("0.######") : "—";

   public bool IsEnabled
   {
      get => field;
      set
      {
         if (field == value) return;
         field = value;
         OnPropertyChanged();
      }
   } = true;

   public TransformedPoint? Result
   {
      get => field;
      set
      {
         if (ReferenceEquals(field, value)) return;
         field = value;
         OnPropertyChanged();
         OnPropertyChanged(nameof(TransformedText));
         OnPropertyChanged(nameof(ResidualText));
      }
   }

   private static string CoordinateText(Point2D? point) => point is { } p
      ? $"{p.X:0.######}\n{p.Y:0.######}" : "—";

   public event PropertyChangedEventHandler? PropertyChanged;
   private void OnPropertyChanged([CallerMemberName] string? name = null) =>
      PropertyChanged?.Invoke(this, new(name));
}

public sealed class TransformationModeOption : INotifyPropertyChanged
{
   private readonly LocStrings _loc;

   public TransformationMode Mode { get; }

   public string Label => _loc.GetModeLabel(Mode);

   public TransformationModeOption(
       TransformationMode mode,
       LocStrings loc)
   {
      Mode = mode;
      _loc = loc;
   }

   public void RefreshLabel()
   {
      PropertyChanged?.Invoke(
          this, new PropertyChangedEventArgs(nameof(Label)));
   }

   public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class MainViewModel : INotifyPropertyChanged
{
   public ObservableCollection<PointRow> PointRows { get; } = [];

   public int ControlPointCount => PointRows.Count(row => row.IsControlPoint);

   public TransformationResult? Result
   {
      get => field;
      set
      {
         if (ReferenceEquals(field, value)) return;
         field = value;
         OnPropertyChanged();
      }
   }

   public bool IsGerman => Loc.Language == AppLanguage.Deutsch;
   public string PointsTabLabel => IsGerman ? "Punkte" : "Points";
   public string PlotTabLabel => IsGerman ? "Grafik" : "Plot";
   public string OriginalLabel => IsGerman ? "Original X/Y" : "Original X/Y";
   public string TransformedLabel => IsGerman ? "Transformiert X/Y" : "Transformed X/Y";
   public string ReferenceLabel => IsGerman ? "Referenz X/Y" : "Reference X/Y";


   public TransformModel[] Models { get; } =
   [
       TransformModel.Rigid,
        TransformModel.Helmert,
        TransformModel.Affine
   ];

   public ObservableCollection<string> CommonCrs { get; } =
   [
       "None",
        "EPSG:4326",
        "EPSG:25832",
        "EPSG:25833",
        "EPSG:3857",
        "EPSG:32632"
   ];

   public LocStrings Loc { get; } = new();

   public AppLanguage[] Languages { get; } =
   [
       AppLanguage.English,
        AppLanguage.Deutsch
   ];

   private TransformationModeOption _selectedModeOption;

   public TransformationModeOption[] ModeOptions { get; }

   public MainViewModel()
   {
      ModeOptions =
      [
          new(TransformationMode.ReprojectionOnly, Loc),
            new(TransformationMode.AlignmentOnly, Loc),
            new(TransformationMode.Combined, Loc)
      ];

      _selectedModeOption = ModeOptions[1];

      Loc.PropertyChanged += (_, _) =>
      {
         foreach (var option in ModeOptions)
            option.RefreshLabel();

         OnPropertyChanged(nameof(ModelDescription));
         OnPropertyChanged(nameof(IsGerman));
         OnPropertyChanged(nameof(PointsTabLabel));
         OnPropertyChanged(nameof(PlotTabLabel));
         OnPropertyChanged(nameof(OriginalLabel));
         OnPropertyChanged(nameof(TransformedLabel));
         OnPropertyChanged(nameof(ReferenceLabel));
      };
   }

   public TransformationModeOption SelectedModeOption
   {
      get => _selectedModeOption;
      set
      {
         if (value is null || _selectedModeOption == value)
            return;

         _selectedModeOption = value;

         OnPropertyChanged();
         OnPropertyChanged(nameof(SelectedMode));
         OnPropertyChanged(nameof(RequiresReprojection));
         OnPropertyChanged(nameof(RequiresAlignment));
         OnPropertyChanged(nameof(IsReprojectionOnly));
         OnPropertyChanged(nameof(ModelDescription));
      }
   }

   public TransformationMode SelectedMode =>
       SelectedModeOption.Mode;

   public bool RequiresReprojection =>
       SelectedMode is TransformationMode.ReprojectionOnly
           or TransformationMode.Combined;

   public bool IsReprojectionOnly => !RequiresAlignment;

   public bool RequiresAlignment =>
       SelectedMode is TransformationMode.AlignmentOnly
           or TransformationMode.Combined;

   public string ModelDescription =>
       RequiresAlignment
           ? Loc.GetModelDescription(SelectedModel)
           : Loc.ReprojectionDescription;

   public string SourceFileName
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = "No file loaded";

   public string SourceFileDetails
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = "Select the source dataset";

   public string ReferenceFileName
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = "No file loaded";

   public string ReferenceFileDetails
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = "Select the reference dataset";

   public TransformModel SelectedModel
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
         OnPropertyChanged(nameof(ModelDescription));
      }
   } = TransformModel.Helmert;

   public string AddCrsOption(string? crs)
   {
      if (string.IsNullOrWhiteSpace(crs))
         return "None";
      var existing = CommonCrs.FirstOrDefault(value =>
         string.Equals(value, crs, StringComparison.OrdinalIgnoreCase));
      if (existing is not null)
         return existing;
      CommonCrs.Add(crs);
      return crs;
   }

   public string SourceCrs
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = "None";

   public string TargetCrs
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = "None";

   public string StatusText
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = "Load a source dataset to begin.";

   public string RmseText
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = "RMSE: --";

   public event PropertyChangedEventHandler? PropertyChanged;

   private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
