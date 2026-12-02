#region

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

public sealed class FixPointRow : INotifyPropertyChanged
{
   public required string Id { get; init; }
   public double SourceX { get; init; }
   public double SourceY { get; init; }
   public double TargetX { get; init; }
   public double TargetY { get; init; }

   public bool IsEnabled
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         OnPropertyChanged();
      }
   } = true;

   public double Residual
   {
      get => field;
      set
      {
         if (Math.Abs(field - value) < 0.0001f)
            return;

         field = value;
         OnPropertyChanged();
      }
   }

   public event PropertyChangedEventHandler? PropertyChanged;

   private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class MainViewModel : INotifyPropertyChanged
{
   public ObservableCollection<FixPointRow> FixPoints { get; } = [];

   public TransformModel[] Models { get; } = [TransformModel.Rigid, TransformModel.Helmert, TransformModel.Affine];

   public string[] CommonCrs { get; } = ["None", "EPSG:4326", "EPSG:25832", "EPSG:25833", "EPSG:3857", "EPSG:32632"];
   
   public LocStrings Loc { get; } = new();
   public AppLanguage[] Languages { get; } = [AppLanguage.English, AppLanguage.Deutsch];

   public MainViewModel()
   {
      Loc.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ModelDescription));
   }

   public string ModelDescription => Loc.GetModelDescription(SelectedModel);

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
   } = "Select the misaligned CSV dataset";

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
   } = "Select the trusted control-point CSV";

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
   } = "Load source and reference CSV datasets to begin.";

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