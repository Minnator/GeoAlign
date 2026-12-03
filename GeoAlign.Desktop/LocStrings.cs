#region

using System.ComponentModel;
using GeoAlign.Core;

#endregion

namespace GeoAlign.Desktop;

public enum AppLanguage
{
   English,
   Deutsch,
}

public sealed class LocStrings : INotifyPropertyChanged
{
   public AppLanguage Language
   {
      get => field;
      set
      {
         if (field == value)
            return;

         field = value;
         PropertyChanged?.Invoke(this, new(string.Empty));
      }
   } = AppLanguage.English;

   private bool De => Language == AppLanguage.Deutsch;

   public string WindowTitle => De ? "GeoAlign — Koordinatenanpassung & Umprojektion" : "GeoAlign — Coordinate Alignment & Reprojection";
   public string SourceHeader =>
    De ? "QUELLDATENSATZ" : "SOURCE DATASET";
   public string ReferenceHeader => De ? "REFERENZDATENSATZ (PASS- / FIXPUNKTE)" : "REFERENCE DATASET (CONTROL POINTS)";
   public string NoFileLoaded => De ? "Keine Datei geladen" : "No file loaded";
   public string SelectSourceHint =>
    De ? "Quelldatensatz auswählen" : "Select the source dataset";
   public string SelectRefHint => De ? "Referenz-CSV mit bekannten Fixpunkten auswählen" : "Select the trusted control-point CSV";
   public string OpenSource => De ? "Quelle öffnen..." : "Open Source...";
   public string OpenReference => De ? "Referenz öffnen..." : "Open Reference...";
   public string ModelLabel => De ? "Modell:" : "Model:";

public string ModeLabel =>
    De ? "Modus:" : "Mode:";

public string TipMode =>
    De
        ? "Wählt zwischen Umprojektion, geometrischer Einpassung und kombinierter Transformation."
        : "Select reprojection, geometric alignment or combined transformation.";

public string ReprojectionDescription =>
    De
        ? "Transformiert Koordinaten zwischen zwei Koordinatenbezugssystemen. Keine Fixpunkte erforderlich."
        : "Transforms coordinates between two coordinate reference systems. No control points required.";

public string GetModeLabel(TransformationMode mode) =>
    (mode, De) switch
    {
        (TransformationMode.ReprojectionOnly, true)
            => "Nur Umprojektion",

        (TransformationMode.AlignmentOnly, true)
            => "Nur Einpassung",

        (TransformationMode.Combined, true)
            => "Kombinierte Transformation",

        (TransformationMode.ReprojectionOnly, false)
            => "Reprojection only",

        (TransformationMode.AlignmentOnly, false)
            => "Alignment only",

        (TransformationMode.Combined, false)
            => "Combined transformation",

        _ => string.Empty
    };

   public string SourceCrsLabel => De ? "Quell-KBS:" : "Source CRS:";
   public string TargetCrsLabel => De ? "Ziel-KBS:" : "Target CRS:";
   public string Calculate => De ? "Berechnen" : "Calculate";
   public string Export => De ? "Exportieren..." : "Export...";
   public string Help => De ? "Hilfe" : "Help";

   public string ColUse => De ? "Aktiv" : "Use";
   public string ColId => De ? "Punkt-ID" : "Point ID";
   public string ColSourceX => De ? "Quelle X" : "Source X";
   public string ColSourceY => De ? "Quelle Y" : "Source Y";
   public string ColTargetX => De ? "Ziel X" : "Target X";
   public string ColTargetY => De ? "Ziel Y" : "Target Y";
   public string ColResidual => De ? "Restklaffung" : "Residual";

   public string TipOpenSource => De
                                     ? "Lädt den zu transformierenden Quelldatensatz."
                                     : "Load the source dataset to be transformed.";
   public string TipOpenReference => De
                                        ? "Lädt die Referenz-CSV-Datei (ID,X,Y) mit den bekannten Soll-Koordinaten der Fixpunkte."
                                        : "Load the trusted reference CSV file (ID,X,Y) with known fix point coordinates.";
   public string TipModel => De
                                  ? "Wählt das mathematische Transformationsmodell für die Einpassung."
                                  : "Select the mathematical transformation model used to fit the fix points.";
   public string TipSourceCrs => De
                                     ? "Koordinatenbezugssystem des Quelldatensatzes."
                                     : "Coordinate reference system of the source dataset.";
   public string TipTargetCrs => De
                                     ? "Gewünschtes Ziel-Koordinatenbezugssystem."
                                     : "Desired target coordinate reference system.";
   public string TipCalculate => De
                                     ? "Berechnet oder validiert die Transformation entsprechend dem gewählten Modus."
                                     : "Calculate or validate the transformation according to the selected mode.";
   public string TipExport => De
                                 ? "Wendet die berechnete Transformation auf alle Punkte der Quelldatei an und speichert das Ergebnis als CSV."
                                 : "Apply the solved transformation to every point in the source dataset and save as CSV.";
   public string TipRmse => De
                               ? "Mittlerer quadratischer Fehler (RMSE) über alle aktiven Fixpunkte. Kleinere Werte bedeuten eine bessere Passung."
                               : "Root Mean Square Error across all checked fix points. Lower values indicate a tighter fit.";
   public string TipUse => De
                              ? "Ausreißer mit hoher Restklaffung abwählen und erneut auf 'Berechnen' klicken."
                              : "Uncheck outlier points with high residuals and click Calculate again.";

   public string HelpTitle => De ? "GeoAlign — Kurzanleitung" : "GeoAlign — Quick Guide";
   public string HelpClose => De ? "Schließen" : "Close";
   public string HelpBody => De
    ? """
      1. Transformationsmodus wählen

      Nur Umprojektion:
      Transformiert Koordinaten zwischen zwei
      Koordinatenbezugssystemen. Keine Fixpunkte erforderlich.

      Nur Einpassung:
      Geometrische Transformation anhand bekannter Fixpunkte.
      Keine Umprojektion.

      Kombinierte Transformation:
      Zuerst Umprojektion, anschließend geometrische Einpassung.

      2. Datensätze laden

      Quelldatensatz: Alle zu transformierenden Punkte.
      Referenzdatensatz: Bekannte Soll-Koordinaten.
      Nur bei geometrischer Einpassung erforderlich.

      3. Einstellungen wählen

      Bei Umprojektion Quell-KBS und Ziel-KBS auswählen.

      Bei Einpassung ein Transformationsmodell auswählen:
      - Rigid: Verschiebung und Drehung (mind. 2 Fixpunkte).
      - Helmert: Zusätzlich einheitlicher Maßstab
        (mind. 2 Fixpunkte).
      - Affine: Skalierung und Scherung
        (mind. 3 nicht-kollineare Fixpunkte).

      4. Berechnen

      Transformation berechnen und gegebenenfalls RMSE
      sowie Restklaffungen überprüfen.
      Auffällige Fixpunkte können abgewählt werden.

      Nach Änderungen an den Einstellungen muss erneut
      berechnet werden.

      5. Exportieren

      Speichert den transformierten Datensatz.
      Bei bestimmten KBS-Wechseln ist derzeit nur CSV
      als Ausgabeformat verfügbar.
      """
    : """
      1. Select transformation mode

      Reprojection only:
      Transforms coordinates between coordinate reference
      systems. No control points required.

      Alignment only:
      Geometric transformation using known control points.
      No reprojection.

      Combined transformation:
      Reprojection followed by geometric alignment.

      2. Load datasets

      Source dataset: All points to be transformed.
      Reference dataset: Known target coordinates.
      Required for geometric alignment only.

      3. Configure transformation

      For reprojection, select source and target CRS.

      For alignment, select a transformation model:
      - Rigid: Translation and rotation (min. 2 points).
      - Helmert: Additional uniform scale (min. 2 points).
      - Affine: Scaling and shear
        (min. 3 non-collinear points).

      4. Calculate

      Calculate the transformation and inspect RMSE and
      residuals where applicable.
      Suspicious control points can be disabled.

      Recalculate after changing transformation settings.

      5. Export

      Save the transformed dataset.
      For certain CRS changes, CSV is currently the
      only supported output format.
      """;
   
   public string UseLabel => De ? "Aktiv" : "Use";
   public string PointIdLabel => De ? "Punkt-ID" : "Point ID";
   public string SourceXLabel => De ? "Quelle X" : "Source X";
   public string SourceYLabel => De ? "Quelle Y" : "Source Y";
   public string TargetXLabel => De ? "Ziel X" : "Target X";
   public string TargetYLabel => De ? "Ziel Y" : "Target Y";
   public string ResidualLabel => De ? "Restklaffung" : "Residual";

   public string TipUsePoint => De
                                   ? "Ausreißer mit hoher Restklaffung abwählen und erneut auf 'Berechnen' klicken."
                                   : "Uncheck outlier points with high residuals and click Calculate again.";

   public string TipResidual => De
                                   ? "Euklidischer Abstandsfehler zwischen transformiertem Quellpunkt und Zielpunkt."
                                   : "Euclidean distance error between the transformed source point and the target point.";

   public string GetModelDescription(TransformModel model) => (model, De) switch
   {
      (TransformModel.Rigid, true) => "Rigid (2D): Verschiebung und Drehung. Erhält exakte Längen und Winkel (mind. 2 Fixpunkte).",
      (TransformModel.Helmert, true) => "Helmert (Ähnlichkeit): Verschiebung, Drehung und einheitlicher Maßstab. Erhält Formen (mind. 2 Fixpunkte).",
      (TransformModel.Affine, true) => "Affine (2D): Verschiebung, Drehung, getrennte X/Y-Skalierung und Scherung (mind. 3 nicht-kollineare Fixpunkte).",
      (TransformModel.Rigid, false) => "Rigid (2D): Shifts and rotates only. Preserves exact distances and angles (min. 2 fix points).",
      (TransformModel.Helmert, false) => "Helmert (Similarity): Shifts, rotates, and applies uniform scale. Preserves shapes (min. 2 fix points).",
      (TransformModel.Affine, false) => "Affine (2D): Shifts, rotates, scales X/Y independently, and corrects shear (min. 3 non-collinear fix points).",
      _ => string.Empty,
   };

   public event PropertyChangedEventHandler? PropertyChanged;
}