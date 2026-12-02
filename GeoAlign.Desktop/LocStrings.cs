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
   public string SourceHeader => De ? "QUELLDATENSATZ (VERSCHOBEN)" : "SOURCE DATASET (MISALIGNED)";
   public string ReferenceHeader => De ? "REFERENZDATENSATZ (PASS- / FIXPUNKTE)" : "REFERENCE DATASET (CONTROL POINTS)";
   public string NoFileLoaded => De ? "Keine Datei geladen" : "No file loaded";
   public string SelectSourceHint => De ? "Verschobene CSV-Datei auswählen" : "Select the misaligned CSV dataset";
   public string SelectRefHint => De ? "Referenz-CSV mit bekannten Fixpunkten auswählen" : "Select the trusted control-point CSV";
   public string OpenSource => De ? "Quelle öffnen..." : "Open Source...";
   public string OpenReference => De ? "Referenz öffnen..." : "Open Reference...";
   public string ModelLabel => De ? "Modell:" : "Model:";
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
                                     ? "Lädt die verschobene CSV-Datei (ID,X,Y) mit Fixpunkten und allen anzupassenden Messpunkten."
                                     : "Load the misaligned CSV file (ID,X,Y) containing fix points and survey points to be adjusted.";
   public string TipOpenReference => De
                                        ? "Lädt die Referenz-CSV-Datei (ID,X,Y) mit den bekannten Soll-Koordinaten der Fixpunkte."
                                        : "Load the trusted reference CSV file (ID,X,Y) with known fix point coordinates.";
   public string TipModel => De
                                ? "Wählt das mathematische Transformationsmodell für die Einpassung."
                                : "Select the mathematical transformation model used to fit the fix points.";
   public string TipSourceCrs => De
                                    ? "Koordinatenbezugssystem der Quelldatei. Auf 'None' belassen, falls keine Umprojektion nötig ist."
                                    : "Coordinate Reference System of the source file. Leave as 'None' if no reprojection is needed.";
   public string TipTargetCrs => De
                                    ? "Koordinatenbezugssystem der Referenzdatei. Quellpunkte werden vor der Einpassung hierhin projiziert."
                                    : "Coordinate Reference System of the reference file. Source points are reprojected here before alignment.";
   public string TipCalculate => De
                                    ? "Berechnet die Transformation aus allen aktivierten Fixpunkten und zeigt die Restklaffungen an."
                                    : "Solve the transformation using all checked fix points and compute per-point residuals.";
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
                                  1. Dateiformat (CSV)
                                  Beide Dateien müssen kommagetrennt sein: ID,X,Y (Kopfzeile optional). Punkte mit identischer ID in beiden Dateien werden automatisch als Fixpunkte gepaart.

                                  2. Datensätze laden
                                  • Quelle öffnen: Die verschobene Datei mit allen Mess- und Fixpunkten.
                                  • Referenz öffnen: Die Datei mit den bekannten Soll-Koordinaten.

                                  3. Umprojektion (optional)
                                  Liegen Quelle und Referenz in unterschiedlichen Koordinatensystemen (z. B. WGS84 EPSG:4326 und UTM EPSG:25832), wählen Sie Quell-KBS und Ziel-KBS aus. Andernfalls auf 'None' belassen.

                                  4. Modell wählen & Ausreißer prüfen
                                  • Rigid: Verschiebung + Drehung (ab 2 Fixpunkten).
                                  • Helmert: Verschiebung + Drehung + einheitlicher Maßstab (ab 2 Fixpunkten).
                                  • Affine: Verschiebung + Drehung + getrennte X/Y-Skalierung + Scherung (ab 3 Fixpunkten).
                                  Klicken Sie auf 'Berechnen'. Zeigt ein Punkt eine auffällig hohe Restklaffung, entfernen Sie den Haken und berechnen Sie erneut.

                                  5. Exportieren
                                  Speichert alle Punkte der Quelldatei im eingepassten Koordinatensystem als neue CSV-Datei.
                                  """
                                : """
                                  1. File Format (CSV)
                                  Both files must be comma-separated: ID,X,Y (header row optional). Points sharing the same ID in both files are automatically paired as fix points.

                                  2. Load Datasets
                                  • Open Source: The misaligned file containing both fix points and survey points.
                                  • Open Reference: The file containing trusted control-point coordinates.

                                  3. Reprojection (Optional)
                                  If the datasets use different Coordinate Reference Systems (e.g., WGS84 EPSG:4326 and UTM EPSG:25832), select Source CRS and Target CRS. Otherwise leave both as 'None'.

                                  4. Choose Model & Filter Outliers
                                  • Rigid: Translation + rotation only (min. 2 fix points).
                                  • Helmert: Translation + rotation + uniform scale (min. 2 fix points).
                                  • Affine: Translation + rotation + independent X/Y scale + shear (min. 3 fix points).
                                  Click 'Calculate'. If a point shows an abnormally high residual, uncheck it and recalculate.

                                  5. Export
                                  Applies the solved transformation to every point in the source dataset and writes a new aligned CSV file.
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