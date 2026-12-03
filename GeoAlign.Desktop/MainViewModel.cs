#region

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

public enum StatusSeverity
{
   Info,
   Success,
   Warning,
   Error,
}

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
   public string ResidualText => Result?.Residual is { } residual ? residual.ToString("0.######", CultureInfo.InvariantCulture) : "—";

   public bool IsFlagged
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
         OnPropertyChanged(nameof(ResidualBrush));
      }
   }

   public IBrush ResidualBrush => IsFlagged
                                     ? Brush.Parse("#E06666")
                                     : IsControlPoint && !IsEnabled
                                        ? Brush.Parse("#676e70")
                                        : Brush.Parse("#dfdfdf");

   public bool IsEnabled
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
         OnPropertyChanged(nameof(ResidualBrush));
      }
   } = true;

   public TransformedPoint? Result
   {
      get => field;
      set
      {
         if (ReferenceEquals(field, value))
            return;

         field = value;
         OnPropertyChanged();
         OnPropertyChanged(nameof(TransformedText));
         OnPropertyChanged(nameof(ResidualText));
      }
   }

   private static string CoordinateText(Point2D? point) => point is { } p
                                                              ? $"{p.X:0.######}\n{p.Y:0.######}"
                                                              : "—";

   public event PropertyChangedEventHandler? PropertyChanged;
   private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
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
      PropertyChanged?.Invoke(this, new(nameof(Label)));
   }

   public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class MainViewModel : INotifyPropertyChanged
{
   public ObservableCollection<PointRow> PointRows { get; } = [];

   public int ControlPointCount => PointRows.Count(row => row.IsControlPoint);

   public bool IsVisualMode
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
         OnPropertyChanged(nameof(IsDataMode));
      }
   }

   public bool IsDataMode
   {
      get => !IsVisualMode;
      set => IsVisualMode = !value;
   }

   public string DataModeLabel => IsGerman ? "Daten (Vektor)" : "Data (Vector)";
   public string VisualModeLabel => IsGerman ? "Visuell (Raster)" : "Visual (Raster)";

   public TransformationResult? Result
   {
      get => field;
      set
      {
         if (ReferenceEquals(field, value))
            return;

         field = value;
         OnPropertyChanged();
         RefreshResultLabels();
      }
   }

   public bool IsGerman => Loc.Language == AppLanguage.Deutsch;
   public string PointsTabLabel => IsGerman ? "Punkte" : "Points";
   public string PlotTabLabel => IsGerman ? "Grafik" : "Plot";
   public string OriginalLabel => IsGerman ? "Original X/Y" : "Original X/Y";
   public string TransformedLabel => IsGerman ? "Transformiert X/Y" : "Transformed X/Y";
   public string ReferenceLabel => IsGerman ? "Referenz X/Y" : "Reference X/Y";
   public bool HasResult => Result is not null;
   public bool HasAlignmentResult => Result?.Alignment.HasValue == true;
   public string DetailsLabel => IsGerman ? "Transformationsdetails" : "Transformation details";
   private string UnknownUnit => IsGerman ? "Einheit unbekannt" : "unit unknown";
   private string OutputUnit => Result?.OutputUnit?.Symbol ?? UnknownUnit;
   public string ResidualLabel => Loc.ResidualLabel + (HasAlignmentResult ? $" ({OutputUnit})" : "");
   public string RmseText => Result?.Rmse is { } rmse ? $"RMSE: {rmse:0.######} {OutputUnit}" : "RMSE: —";
   public string ResultSummary
   {
      get
      {
         if (Result is not { } result)
            return "";
         if (!result.Model.HasValue)
            return IsGerman ? $"{result.Points.Count} Punkte" : $"{result.Points.Count} points";

         var matched = result.Points.Count(p => p.Reference.HasValue);
         return IsGerman
                   ? $"{result.Points.Count} Punkte · {result.UsedControlPoints}/{matched} Passpunkte aktiv"
                   : $"{result.Points.Count} points · {result.UsedControlPoints}/{matched} control points used";
      }
   }
   public string ParameterText
   {
      get
      {
         if (Result is not { } r)
            return "";

         var text = $"CRS: {r.InputCrs ?? "?"} → {r.OutputCrs ?? "?"}";
         if (r.Alignment is not { } matrix)
            return text + (IsGerman ? "\nPROJ-Umprojektion: keine globale affine Matrix." : "\nPROJ reprojection: no global affine matrix.");

         var p = TransformationParameters.FromMatrix(matrix);
         text += IsGerman
                    ? $"\nVerschiebung X/Y: {p.TranslationX:0.######} / {p.TranslationY:0.######} {OutputUnit}\nDrehung: {p.RotationDegrees:0.######}°"
                    : $"\nTranslation X/Y: {p.TranslationX:0.######} / {p.TranslationY:0.######} {OutputUnit}\nRotation: {p.RotationDegrees:0.######}°";
         if (r.Model == TransformModel.Affine)
         {
            text += IsGerman
                       ? $"\nSkalierung X/Y (Y vorzeichenbehaftet): {p.ScaleX:0.######} / {p.ScaleY:0.######}\nScherkoeffizient: {p.Shear:0.######}"
                       : $"\nScale X/Y (signed Y): {p.ScaleX:0.######} / {p.ScaleY:0.######}\nShear coefficient: {p.Shear:0.######}";
         }
         else
            text += IsGerman ? $"\nMaßstab: {p.ScaleX:0.######}" : $"\nScale: {p.ScaleX:0.######}";

         if (r.RequiresReprojection)
            text += IsGerman ? "\nParameter gelten nur für die Einpassung nach PROJ." : "\nParameters describe only alignment after PROJ.";
         return text;
      }
   }
   public string MatrixText => Result?.Alignment is { } m
                                  ? $"{m.A,14:0.######} {m.B,14:0.######} {m.Tx,16:0.######}\n{m.C,14:0.######} {m.D,14:0.######} {m.Ty,16:0.######}\n{0,14} {0,14} {1,16}"
                                  : "";
   public string MatrixLabel => IsGerman ? "Affine Matrix (Anzeige gerundet)" : "Affine matrix (display rounded)";
   public string ResultNote
   {
      get
      {
         if (Result is not { } result)
            return "";

         var notes = new List<string>();
         if (result.Rmse.HasValue && result.OutputUnit is { IsAngular: true })
            notes.Add(IsGerman ? "RMSE in Grad ist keine geodätische Entfernung." : "RMSE in degrees is not a geodesic distance.");
         if (result.OutputCrsAssumed)
            notes.Add(IsGerman ? "Referenz-KBS unbekannt; Quell-KBS für Ausgabe angenommen." : "Reference CRS unknown; source CRS assumed for the output.");
         return string.Join("\n", notes);
      }
   }

   private void RefreshResultLabels()
   {
      foreach (var name in new[]
               {
                  nameof(HasResult), nameof(HasAlignmentResult), nameof(RmseText), nameof(ResidualLabel), nameof(ResultSummary), nameof(ParameterText),
                  nameof(MatrixText), nameof(ResultNote),
               })
         OnPropertyChanged(name);
   }

   public TransformModel[] Models { get; } = [TransformModel.Rigid, TransformModel.Helmert, TransformModel.Affine];

   public ObservableCollection<string> CommonCrs { get; } = ["None", "EPSG:4326", "EPSG:25832", "EPSG:25833", "EPSG:3857", "EPSG:32632"];

   public LocStrings Loc { get; } = new();

   public AppLanguage[] Languages { get; } = [AppLanguage.English, AppLanguage.Deutsch];

   private TransformationModeOption _selectedModeOption;

   public TransformationModeOption[] ModeOptions { get; }

   public MainViewModel()
   {
      ModeOptions = [new(TransformationMode.ReprojectionOnly, Loc), new(TransformationMode.AlignmentOnly, Loc), new(TransformationMode.Combined, Loc)];

      _selectedModeOption = ModeOptions[1];

      Loc.PropertyChanged += (_, _) =>
      {
         foreach (var option in ModeOptions)
            option.RefreshLabel();

         OnPropertyChanged(nameof(ModelDescription));
         OnPropertyChanged(nameof(IsGerman));
         OnPropertyChanged(nameof(DataModeLabel));
         OnPropertyChanged(nameof(VisualModeLabel));
         OnPropertyChanged(nameof(PointsTabLabel));
         OnPropertyChanged(nameof(PlotTabLabel));
         OnPropertyChanged(nameof(OriginalLabel));
         OnPropertyChanged(nameof(TransformedLabel));
         OnPropertyChanged(nameof(ReferenceLabel));
         OnPropertyChanged(nameof(DetailsLabel));
         OnPropertyChanged(nameof(MatrixLabel));
         OnPropertyChanged(nameof(StatusText));
         OnPropertyChanged(nameof(SourceFileName));
         OnPropertyChanged(nameof(SourceFileDetails));
         OnPropertyChanged(nameof(ReferenceFileName));
         OnPropertyChanged(nameof(ReferenceFileDetails));
         RefreshResultLabels();
      };
   }

   public TransformationModeOption? SelectedModeOption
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

   public TransformationMode SelectedMode => SelectedModeOption?.Mode ?? TransformationMode.AlignmentOnly;

   public bool RequiresReprojection => SelectedMode is TransformationMode.ReprojectionOnly
                                                    or TransformationMode.Combined;

   public bool IsReprojectionOnly => !RequiresAlignment;

   public bool RequiresAlignment => SelectedMode is TransformationMode.AlignmentOnly
                                                 or TransformationMode.Combined;

   public string ModelDescription => RequiresAlignment
                                        ? Loc.GetModelDescription(SelectedModel)
                                        : Loc.ReprojectionDescription;

   private string? _sourceName,
                   _referenceName,
                   _sourceDetectedCrs,
                   _referenceDetectedCrs;

   private int _sourceCount,
               _referenceCount;

   public string SourceFileName => _sourceName ?? Loc.NoFileLoaded;
   public string ReferenceFileName => _referenceName ?? Loc.NoFileLoaded;
   public string SourceFileDetails => _sourceName is null ? Loc.SelectSourceHint : DatasetDetails(_sourceCount, _sourceDetectedCrs);
   public string ReferenceFileDetails => _referenceName is null
                                            ? IsGerman ? "Referenzdatensatz auswählen" : "Select the reference dataset"
                                            : DatasetDetails(_referenceCount, _referenceDetectedCrs);

   private string DatasetDetails(int count, string? crs) => IsGerman
                                                               ? $"{count} Punkte geladen | KBS: {crs ?? "unbekannt"}"
                                                               : $"{count} points loaded | CRS: {crs ?? "unknown"}";

   public void SetDatasetInfo(bool source, string name, int count, string? crs)
   {
      if (source)
      {
         _sourceName = name;
         _sourceCount = count;
         _sourceDetectedCrs = crs;
         OnPropertyChanged(nameof(SourceFileName));
         OnPropertyChanged(nameof(SourceFileDetails));
      }
      else
      {
         _referenceName = name;
         _referenceCount = count;
         _referenceDetectedCrs = crs;
         OnPropertyChanged(nameof(ReferenceFileName));
         OnPropertyChanged(nameof(ReferenceFileDetails));
      }
   }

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

   private string _statusEnglish = "Load a source dataset to begin.";
   private string _statusGerman = "Quelldatensatz laden, um zu beginnen.";
   private StatusSeverity _statusSeverity;
   public string StatusText => IsGerman ? _statusGerman : _statusEnglish;
   public IBrush StatusBrush => Brush.Parse(_statusSeverity switch
   {
      StatusSeverity.Success => "#528d57",
      StatusSeverity.Warning => "#FFD700",
      StatusSeverity.Error => "#E06666",
      _ => "#cccccc",
   });

   public void SetStatus(string english, string german, StatusSeverity severity = StatusSeverity.Info)
   {
      _statusEnglish = english;
      _statusGerman = german;
      _statusSeverity = severity;
      OnPropertyChanged(nameof(StatusText));
      OnPropertyChanged(nameof(StatusBrush));
   }

   public event PropertyChangedEventHandler? PropertyChanged;

   private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}