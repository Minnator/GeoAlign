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
   public string SourceHeader => De ? "QUELLDATENSATZ" : "SOURCE DATASET";
   public string ReferenceHeader => De ? "REFERENZDATENSATZ" : "REFERENCE DATASET";
   public string NoFileLoaded => De ? "Keine Datei geladen" : "No file loaded";
   public string SelectSourceHint => De ? "Quelldatensatz auswählen" : "Select the source dataset";
   public string SelectRefHint => De ? "Referenzdatensatz auswählen" : "Select the reference dataset";
   public string OpenSource => De ? "Quelle öffnen..." : "Open Source...";
   public string OpenReference => De ? "Referenz öffnen..." : "Open Reference...";
   public string ModelLabel => De ? "Modell:" : "Model:";
   public string ModeLabel => De ? "Modus:" : "Mode:";
   public string SourceCrsLabel => De ? "Quell-KBS:" : "Source CRS:";
   public string TargetCrsLabel => De ? "Ziel-KBS:" : "Target CRS:";
   public string Calculate => De ? "Berechnen" : "Calculate";
   public string Export => De ? "Exportieren..." : "Export...";
   public string Help => De ? "Hilfe" : "Help";
   public string UseLabel => De ? "Aktiv" : "Use";
   public string PointIdLabel => De ? "Punkt-ID" : "Point ID";
   public string SourceXLabel => De ? "Quelle X" : "Source X";
   public string SourceYLabel => De ? "Quelle Y" : "Source Y";
   public string TargetXLabel => De ? "Ziel X" : "Target X";
   public string TargetYLabel => De ? "Ziel Y" : "Target Y";
   public string ResidualLabel => De ? "Restklaffung" : "Residual";
   public string ClearReferenceTip => De ? "Referenzdatensatz entfernen" : "Clear reference dataset";
   public string ColUse => UseLabel;
   public string ColId => PointIdLabel;
   public string ColSourceX => SourceXLabel;
   public string ColSourceY => SourceYLabel;
   public string ColTargetX => TargetXLabel;
   public string ColTargetY => TargetYLabel;
   public string ColResidual => ResidualLabel;

   public string TipMode
      => De ? "Wählt zwischen Umprojektion, Einpassung und kombinierter Transformation." : "Select reprojection, alignment or combined transformation.";
   public string ReprojectionDescription => De
                                               ? "Koordinaten in ein anderes KBS umrechnen. Keine Passpunkte erforderlich."
                                               : "Transform coordinates into a different CRS. No control points required.";

   public string GetModeLabel(TransformationMode mode) => (mode, De) switch
   {
      (TransformationMode.ReprojectionOnly, true) => "Nur Umprojektion",
      (TransformationMode.AlignmentOnly, true) => "Nur Einpassung",
      (TransformationMode.Combined, true) => "Kombinierte Transformation",
      (TransformationMode.ReprojectionOnly, false) => "Reprojection only",
      (TransformationMode.AlignmentOnly, false) => "Alignment only",
      (TransformationMode.Combined, false) => "Combined transformation",
      _ => string.Empty,
   };

   public string TipOpenSource => De ? "Lädt den zu transformierenden Quelldatensatz." : "Load the source dataset to be transformed.";
   public string TipOpenReference => De ? "Lädt bekannte Soll-Koordinaten der Passpunkte." : "Load known reference coordinates for control points.";
   public string TipModel => De ? "Mathematisches Modell für die Einpassung." : "Mathematical alignment model.";
   public string TipSourceCrs
      => De ? "KBS der Quelle. Metadaten werden automatisch erkannt, falls möglich." : "Source CRS; detected from metadata when possible.";
   public string TipTargetCrs => De ? "KBS der Zielkoordinaten bzw. der Referenz." : "CRS of the output or reference coordinates.";
   public string TipCalculate
      => De ? "Berechnet die Transformation und aktualisiert Tabelle und Grafik." : "Calculate the transformation and refresh the table and plot.";
   public string TipExport
      => De ? "Exportiert die berechneten Punkte oder ein unterstütztes Originalformat." : "Export the calculated points or a supported original format.";
   public string TipRmse => De
                               ? "Wurzel des Mittels der quadrierten euklidischen Abweichungen aktiver Passpunkte in Ziel-Koordinateneinheiten. Grad ist keine geodätische Entfernung."
                               : "Root mean square Euclidean residual of enabled control points in target-coordinate units. Degrees are not geodesic distance.";
   public string TipResidual => De
                                   ? "Euklidische Restklaffung in Ziel-Koordinateneinheiten. Deaktivierte Passpunkte werden nicht in den RMSE einbezogen."
                                   : "Euclidean residual in target-coordinate units. Excluded control points do not contribute to RMSE.";
   public string TipUse => De ? "Passpunkte bei Bedarf abwählen und erneut berechnen." : "Disable control points if needed and recalculate.";
   public string TipUsePoint => TipUse;

   public string GetModelDescription(TransformModel model) => (model, De) switch
   {
      (TransformModel.Rigid, true) => "Rigid: Drehung und Verschiebung (mind. 2 Passpunkte).",
      (TransformModel.Helmert, true) => "Helmert: zusätzlich einheitlicher Maßstab (mind. 2 Passpunkte).",
      (TransformModel.Affine, true) => "Affine: Skalierung und Scherung (mind. 3 nicht-kollineare Passpunkte).",
      (TransformModel.Rigid, false) => "Rigid: rotation and translation (at least 2 control points).",
      (TransformModel.Helmert, false) => "Helmert: additional uniform scale (at least 2 control points).",
      (TransformModel.Affine, false) => "Affine: scale and shear (at least 3 non-collinear control points).",
      _ => string.Empty,
   };

   public string HelpTitle => De ? "GeoAlign — Kurzanleitung" : "GeoAlign — Quick Guide";
   public string HelpClose => De ? "Schließen" : "Close";
   public string HelpBody => De
                                ? """
                                  1. Modus wählen
                                  Nur Umprojektion: KBS-Wechsel ohne Passpunkte.
                                  Nur Einpassung: geometrische Transformation anhand gemeinsamer Punkt-IDs.
                                  Kombiniert: zuerst Umprojektion, danach Einpassung.

                                  2. Dateien laden
                                  Quelle: zu transformierende Punkte. Referenz: bekannte Soll-Punkte.
                                  CRS-Metadaten werden, falls eindeutig, automatisch erkannt.
                                  Bei CSV/TXT/XYZ muss das CRS bei Umprojektion manuell gewählt werden.
                                  Bei reiner Einpassung wird ein gemeinsames Koordinatenbezugssystem vorausgesetzt.

                                  3. Modell auswählen
                                  Rigid: Drehung und Verschiebung (mind. 2 Passpunkte).
                                  Helmert: zusätzlich einheitlicher Maßstab (mind. 2 Passpunkte).
                                  Affine: Skalierung und Scherung (mind. 3 nicht-kollineare Passpunkte).

                                  4. Berechnen und prüfen
                                  Die Punkttabelle zeigt Original, Ergebnis, Referenz und Restklaffung.
                                  Die Grafik erlaubt Mausrad-Zoom, Ziehen und Zurücksetzen.
                                  Fehlerpfeile können zur Sichtbarkeit vergrößert werden.
                                  Auffällige Passpunkte werden nur markiert, nicht automatisch ausgeschlossen.
                                  RMSE gilt für aktive Passpunkte in Ziel-Koordinateneinheiten.
                                  Die Transformationsdetails zeigen Parameter und Matrix der Einpassung.
                                  Nach geänderten Einstellungen erneut berechnen.

                                  5. Exportieren
                                  CSV enthält berechnete Punktkoordinaten, keine vollständigen Geometrieattribute.
                                  Originalformate werden bei unterstützten Geometrien und CRS angeboten.
                                  GeoJSON, GPX und KML erfordern geografische WGS84-Koordinaten.
                                  Shapefile/GeoPackage benötigen einen neuen Zieldateinamen.
                                  Bei nicht unterstützten GeoPackage-Erweiterungen ist CSV eine Alternative.
                                  """
                                : """
                                  1. Select the mode
                                  Reprojection only: change CRS without control points.
                                  Alignment only: geometric alignment using matching point IDs.
                                  Combined: reprojection followed by alignment.

                                  2. Load datasets
                                  Source: points to transform. Reference: known target points.
                                  CRS metadata is detected automatically when unambiguous.
                                  CSV/TXT/XYZ require manual CRS selection for reprojection.
                                  Alignment only assumes a common coordinate reference system.

                                  3. Select the model
                                  Rigid: rotation and translation (at least 2 control points).
                                  Helmert: additionally uniform scale (at least 2 control points).
                                  Affine: scale and shear (at least 3 non-collinear control points).

                                  4. Calculate and inspect
                                  The point table shows original, result, reference and residual.
                                  Scroll to zoom, drag to pan, or reset the plot.
                                  Residual vectors can be magnified for visibility.
                                  Flagged control points are not automatically excluded.
                                  RMSE uses enabled control points and target-coordinate units.
                                  Transformation details show alignment parameters and matrix.
                                  Recalculate after changing settings.

                                  5. Export
                                  CSV contains calculated point coordinates, not complete geometry attributes.
                                  Original formats are offered for supported geometry and CRS combinations.
                                  GeoJSON, GPX and KML require geographic WGS84 coordinates.
                                  Shapefile/GeoPackage exports require a new output filename.
                                  For unsupported GeoPackage extensions, CSV is an alternative.
                                  """;
   public event PropertyChangedEventHandler? PropertyChanged;
}